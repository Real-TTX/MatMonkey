using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace MatMonkey.Web.Business;

public sealed record Device(long Id, string Name, bool Paired, DateTime Seen, DateTime Expires);

public static class Devices
{
    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    public static async Task<string> StartAsync(NpgsqlDataSource db, ClaimsPrincipal user, CancellationToken ct)
    {
        var owner = Library.Owner(user);
        string code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));
        await using var cleanup = db.CreateCommand("""DELETE FROM "Devices" WHERE "OwnerId"=$1 AND NOT "Paired" """);
        cleanup.Parameters.AddWithValue(owner);
        await cleanup.ExecuteNonQueryAsync(ct);
        await using var cmd = db.CreateCommand("""
            INSERT INTO "Devices" ("Name","OwnerId","TokenHash","UpdateUserId","CreateUserId")
            VALUES ('Kopplung läuft', $1,$2,$1,$1)
            """);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(Hash(code));
        await cmd.ExecuteNonQueryAsync(ct);
        return code;
    }

    // One atomic UPDATE consumes the short-lived challenge and replaces its digest with the device's.
    public static async Task<string?> PairAsync(NpgsqlDataSource db, string? code, string? name, CancellationToken ct)
    {
        if (code?.Trim().Length != 24 || string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl))
            return null;
        string token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await using var cmd = db.CreateCommand("""
            UPDATE "Devices" SET "TokenHash"=$2, "Paired"=true, "Name"=$3, "Expires"=now()+interval '90 days',
                "UpdateDate"=now(), "UpdateUserId"="OwnerId"
            WHERE "TokenHash"=$1 AND NOT "Paired" AND "Expires">now()
            """);
        cmd.Parameters.AddWithValue(Hash(code.Trim()));
        cmd.Parameters.AddWithValue(Hash(token));
        cmd.Parameters.AddWithValue(name.Trim());
        return await cmd.ExecuteNonQueryAsync(ct) == 1 ? token : null;
    }

    public static async Task<ClaimsPrincipal> AuthenticateAsync(NpgsqlDataSource db, string authorization, CancellationToken ct)
    {
        if (authorization.Length != 50 || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException();
        await using var cmd = db.CreateCommand("""
            UPDATE "Devices" SET "UpdateDate"=now(), "UpdateUserId"="OwnerId"
            WHERE "Paired" AND "TokenHash"=$1 AND "Expires">now()
            RETURNING "OwnerId", "Id"
            """);
        cmd.Parameters.AddWithValue(Hash(authorization[7..]));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct))
            throw new UnauthorizedAccessException();
        return new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, row.GetInt64(0).ToString()),
            new Claim("DeviceId", row.GetInt64(1).ToString())], "MatMonkey.Device"));
    }

    public static async Task<ResultsPage<Device>> ListAsync(NpgsqlDataSource db, ClaimsPrincipal user,
        string? q, string? filter, string? sort, int page, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT "Id","Name","Paired","UpdateDate","Expires" FROM "Devices"
            WHERE "OwnerId"=$1 AND ("Paired" OR "Expires">now()) ORDER BY "UpdateDate" DESC
            """);
        cmd.Parameters.AddWithValue(Library.Owner(user));
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        List<Device> devices = [];
        while (await rows.ReadAsync(ct))
        {
            Device device = new(rows.GetInt64(0), rows.GetString(1), rows.GetBoolean(2), rows.GetDateTime(3), rows.GetDateTime(4));
            if (!string.IsNullOrWhiteSpace(q) && !device.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;
            if (filter == "active" && (!device.Paired || device.Expires <= DateTime.UtcNow) ||
                filter == "expired" && device.Expires > DateTime.UtcNow)
                continue;
            devices.Add(device);
        }
        return ResultsPage<Device>.Slice(sort == "name" ? devices.OrderBy(d => d.Name) : devices, page);
    }

    public static async Task RevokeAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        if (user.FindFirstValue("DeviceId") is string device && device != id.ToString())
            throw new UnauthorizedAccessException();
        await using var cmd = db.CreateCommand("""DELETE FROM "Devices" WHERE "OwnerId"=$1 AND "Id"=$2""");
        cmd.Parameters.AddWithValue(Library.Owner(user));
        cmd.Parameters.AddWithValue(id);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            throw new UnauthorizedAccessException();
    }
}
