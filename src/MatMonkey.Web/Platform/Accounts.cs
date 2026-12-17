using System.Security.Claims;
using MatPlatform;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace MatMonkey.Web.Platform;

// The platform adapter delegates decisions about local accounts and roles to Accounts.
internal sealed class IdentityAdapter(NpgsqlDataSource db, MatPlatformSettings settings) : IMatIdentityUsers, IMatIdentitySessions
{
    public Task<MatIdentitySignInResult> SignInAsync(MatIdentityPerson person, HttpContext http, CancellationToken ct)
        => Accounts.SignInAtIdentityAsync(http, person, settings.Authority, db, ct);

    public Task EndSessionsAsync(string? subject, string? sessionId, CancellationToken ct)
        => Sessions.EndAtIdentityAsync(db, settings.Authority, subject, sessionId, ct);
}

internal static class Accounts
{
    internal const int MinimumPasswordLength = 12;
    internal const int MaximumPasswordLength = 256;
    private const string SetupKey = "matmonkey-setup";
    private const string LoginError = "Anmeldung fehlgeschlagen. Prüfe deine Zugangsdaten oder versuche es in einigen Minuten erneut.";

    internal static bool IsAdmin(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true && user.IsInRole("Admin");

    internal static Task<bool> NeedsSetupAsync(HttpContext http) =>
        AccountStore.NeedsSetupAsync(http.RequestServices.GetRequiredService<NpgsqlDataSource>(), http.RequestAborted);

    internal static async Task<string?> SetUpAsync(HttpContext http, string code, string name, string password)
    {
        if (http.User.Identity?.IsAuthenticated == true || !await NeedsSetupAsync(http))
            return "Die Einrichtung ist bereits abgeschlossen.";

        name = name.Trim();
        if (name.Length is < 1 or > 120 || name.Any(char.IsControl))
            return "Wähle einen Namen mit höchstens 120 Zeichen.";
        if (password.Length is < MinimumPasswordLength or > MaximumPasswordLength || string.IsNullOrWhiteSpace(password)
            || password.Equals(name, StringComparison.OrdinalIgnoreCase))
            return "Wähle ein Passwort mit 12 bis 256 Zeichen, das sich vom Namen unterscheidet.";

        var guard = http.RequestServices.GetRequiredService<LoginGuard>();
        if (!guard.CanTry(http, SetupKey))
            return "Zu viele Versuche. Warte einige Minuten und versuche es erneut.";
        if (!guard.Accepts(code.Trim()))
        {
            await guard.FailedAsync(http, SetupKey);
            return "Dieser Einrichtungscode ist ungültig. Verwende den Code vom letzten Start des Servers.";
        }

        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        var hasher = http.RequestServices.GetRequiredService<IPasswordHasher<string>>();
        var account = await AccountStore.CreateAdminAsync(db, name, hasher.HashPassword(name, password), http.RequestAborted);
        if (account is null)
            return "Die Einrichtung ist bereits abgeschlossen.";

        guard.CompleteSetup();
        await Sessions.StartAsync(http, account);
        return null;
    }

    internal static async Task<string?> LoginAsync(HttpContext http, string name, string password, bool link)
    {
        name = name.Trim();
        var guard = http.RequestServices.GetRequiredService<LoginGuard>();
        if (name.Length is < 1 or > 120 || password.Length is < 1 or > MaximumPasswordLength || !guard.CanTry(http, name))
            return LoginError;

        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        var local = await AccountStore.GetLocalAsync(db, http.RequestAborted);
        var hasher = http.RequestServices.GetRequiredService<IPasswordHasher<string>>();
        // Check the password even for a wrong name. There is exactly one password account.
        if (local is null || hasher.VerifyHashedPassword(name, local.PasswordHash, password) == PasswordVerificationResult.Failed
            || !name.Equals(local.User.Name, StringComparison.OrdinalIgnoreCase))
        {
            await guard.FailedAsync(http, name);
            return LoginError;
        }

        guard.Reset(http, name);
        if (link)
            return await LinkAsync(http, local, db);

        MatIdentityPendingLink.Clear(http);
        await Sessions.StartAsync(http, local.User);
        return null;
    }

    private static async Task<string?> LinkAsync(HttpContext http, LocalAccount local, NpgsqlDataSource db)
    {
        var authority = http.RequestServices.GetRequiredService<MatPlatformSettings>().Authority;
        var pending = MatIdentityPendingLink.TakeFor(http, LinkKey(authority, local.User));
        if (authority is null || local.Linked || pending is null ||
            !await AccountStore.LinkAsync(db, local.User.Id, authority, pending.Subject, http.RequestAborted))
            return "Die Verknüpfung ist abgelaufen oder nicht mehr möglich. Melde dich erneut über MatIdentity an.";

        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Accounts))
            .LogInformation("Linked local account {UserId} to MatIdentity after password verification", local.User.Id);
        var account = local.User with { Admin = pending.Role is null or "admin" };
        await Sessions.StartAsync(http, account, true, pending.SessionId, pending.IdToken);
        return null;
    }

    internal static async Task<MatIdentitySignInResult> SignInAtIdentityAsync(HttpContext http,
        MatIdentityPerson person, string? authority, NpgsqlDataSource db, CancellationToken ct)
    {
        if (authority is null || string.IsNullOrWhiteSpace(person.Subject) || person.Role is not (null or "admin" or "member"))
            return MatIdentitySignInResult.Refused("Invalid identity or unknown role.");

        var local = await AccountStore.GetLocalAsync(db, ct);
        if (local is null)
            return MatIdentitySignInResult.Refused("Local setup required.");

        var existing = await AccountStore.FindIdentityAsync(db, authority, person.Subject, ct);
        if (existing is null && (Matches(local.User, person.PreferredUserName) || Matches(local.User, person.Email)))
        {
            return local.Linked ? MatIdentitySignInResult.Refused("Account already linked.")
                : MatIdentitySignInResult.LinkRequired(LinkKey(authority, local.User));
        }

        var name = new[] { person.Name, person.PreferredUserName, person.Email }
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 120 && !value.Any(char.IsControl)) ?? "MatIdentity";
        var admin = person.Role == "admin" || person.Role is null && existing?.Id == local.User.Id;
        var account = await AccountStore.SaveIdentityAsync(db, authority, person.Subject, name, admin, ct);
        await Sessions.StartAsync(http, account with { Admin = admin }, true, person.SessionId, person.IdToken);
        return MatIdentitySignInResult.Success();
    }

    private static bool Matches(Account user, string? claim) =>
        user.Name.Equals(claim?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string LinkKey(string? authority, Account account) => $"{authority}#{account.Id}";
}
