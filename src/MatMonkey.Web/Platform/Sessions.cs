using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using NpgsqlTypes;

namespace MatMonkey.Web.Platform;

internal static class Sessions
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private const string TokenClaim = "matmonkey:session";
    private const string ProtectionPurpose = "MatMonkey.IdentityLogout.v1";

    internal static async Task StartAsync(HttpContext http, Account user, bool sso = false,
        string? identitySessionId = null, string? idToken = null)
    {
        var token = Guid.NewGuid();
        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        var expires = DateTimeOffset.UtcNow.Add(Lifetime);
        var protectedToken = idToken is null ? null : Protector(http).Protect(idToken);
        await using var command = db.CreateCommand("""
            DELETE FROM "UserSessions" WHERE "Expires" <= now();
            INSERT INTO "UserSessions" ("UserId", "Token", "SingleSignOn", "IdentitySessionId", "IdentityToken", "Expires", "CreateUserId", "UpdateUserId")
            VALUES (@userId, @token, @sso, @sid, @identityToken, @expires, @userId, @userId)
            """);
        command.Parameters.AddWithValue("userId", user.Id);
        command.Parameters.AddWithValue("token", token);
        command.Parameters.AddWithValue("sso", sso);
        command.Parameters.AddWithValue("sid", NpgsqlDbType.Text, (object?)identitySessionId ?? DBNull.Value);
        command.Parameters.AddWithValue("identityToken", NpgsqlDbType.Text, (object?)protectedToken ?? DBNull.Value);
        command.Parameters.AddWithValue("expires", expires);
        await command.ExecuteNonQueryAsync(http.RequestAborted);

        var claims = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Role, user.Admin ? "Admin" : "Member"),
            new Claim(TokenClaim, token.ToString("N"))
        ], Scheme);
        await http.SignInAsync(Scheme, new ClaimsPrincipal(claims), new AuthenticationProperties { ExpiresUtc = expires });
    }

    internal static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var http = context.HttpContext;
        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        if (TryRead(context.Principal, out var userId, out var token))
        {
            var identity = http.RequestServices.GetRequiredService<MatPlatformSettings>();
            await using var check = db.CreateCommand("""
                SELECT 1 FROM "UserSessions" s JOIN "Users" u ON u."Id" = s."UserId"
                WHERE s."UserId" = @userId AND s."Token" = @token AND s."Expires" > now()
                AND (NOT s."SingleSignOn" OR u."Authority" = @authority)
                AND (NOT @admin OR u."IsAdmin")
                """);
            check.Parameters.AddWithValue("userId", userId);
            check.Parameters.AddWithValue("token", token);
            check.Parameters.AddWithValue("admin", context.Principal!.IsInRole("Admin"));
            check.Parameters.AddWithValue("authority", NpgsqlDbType.Text, (object?)identity.Authority ?? DBNull.Value);
            if (await check.ExecuteScalarAsync(http.RequestAborted) is 1)
                return;
        }
        context.RejectPrincipal();
        await http.SignOutAsync(Scheme);
    }

    internal static async Task<string?> EndAsync(HttpContext http)
    {
        if (!TryRead(http.User, out var userId, out var token))
            throw new UnauthorizedAccessException();

        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        await using var delete = db.CreateCommand("""
            DELETE FROM "UserSessions" WHERE "Token" = @token AND "UserId" = @userId RETURNING "IdentityToken"
            """);
        delete.Parameters.AddWithValue("token", token);
        delete.Parameters.AddWithValue("userId", userId);
        var logoutToken = await delete.ExecuteScalarAsync(http.RequestAborted);
        MatIdentityPendingLink.Clear(http);
        await http.SignOutAsync(Scheme);
        try
        {
            return logoutToken is string value ? Protector(http).Unprotect(value) : null;
        }
        catch (CryptographicException)
        {
            // A missing data protection key must not stop a local sign-out.
            return null;
        }
    }

    internal static async Task EndAtIdentityAsync(NpgsqlDataSource db, string? authority,
        string? subject, string? sessionId, CancellationToken ct)
    {
        // Called only after MatPlatform validates the signed back-channel logout token.
        if (string.IsNullOrWhiteSpace(authority) || subject is null && sessionId is null)
            throw new UnauthorizedAccessException();

        await using var command = db.CreateCommand("""
            DELETE FROM "UserSessions" s USING "Users" u
            WHERE s."UserId" = u."Id" AND u."Authority" = @authority
              AND (@subject IS NULL OR u."Subject" = @subject)
              AND (@sid IS NULL OR (s."SingleSignOn" AND s."IdentitySessionId" = @sid));
            DELETE FROM "Devices" d USING "Users" u
            WHERE @sid IS NULL AND u."Authority" = @authority AND u."Subject" = @subject AND d."OwnerId" = u."Id"
            """);
        command.Parameters.AddWithValue("authority", authority);
        command.Parameters.AddWithValue("subject", NpgsqlDbType.Text, (object?)subject ?? DBNull.Value);
        command.Parameters.AddWithValue("sid", NpgsqlDbType.Text, (object?)sessionId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static IDataProtector Protector(HttpContext http) =>
        http.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(ProtectionPurpose);

    private static bool TryRead(ClaimsPrincipal? user, out long userId, out Guid token)
    {
        token = Guid.Empty;
        userId = 0;
        return user?.Identity?.IsAuthenticated == true &&
            long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId) &&
            Guid.TryParseExact(user.FindFirstValue(TokenClaim), "N", out token);
    }
}
