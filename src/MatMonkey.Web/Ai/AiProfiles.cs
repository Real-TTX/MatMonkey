using System.Security.Claims;
using MatPlatform;
using Npgsql;

namespace MatMonkey.Web.Ai;

public sealed record AiProfile(long Id, Guid Token, string Name, string Provider, string Address, string Model, bool Active);
public sealed record AiTemplate(string Address, string Model);
public sealed record AiModel(string Id, bool Free = false);

internal sealed class AiTarget(AiProfile profile, string? key)
{
    internal AiProfile Profile { get; } = profile;
    internal string? Key { get; } = key;
}

internal static class AiProfiles
{
    internal static readonly IReadOnlyDictionary<string, AiTemplate> Templates = new Dictionary<string, AiTemplate>
    {
        ["Mistral"] = new("https://api.mistral.ai/v1", "mistral-small-latest"),
        ["OpenAI"] = new("https://api.openai.com/v1", "gpt-4.1-mini"),
        ["DeepSeek"] = new("https://api.deepseek.com/v1", "deepseek-chat"),
        ["OpenRouter"] = new("https://openrouter.ai/api/v1", ""),
        ["ChatGPT"] = new("https://chatgpt.com/backend-api/codex", "gpt-5.2"),
        ["Eigener Server"] = new("http://host.docker.internal:11434/v1", "")
    };

    internal static string CheckAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Length > 500 ||
            !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            address.Contains('\\') || address.Any(char.IsControl))
            throw new AiException("Eine HTTP- oder HTTPS-Adresse ohne Zugangsdaten, Parameter oder Fragment angeben.");
        return uri.AbsoluteUri.TrimEnd('/');
    }

    private static AiProfile Read(NpgsqlDataReader reader) =>
        new(reader.GetInt64(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
            reader.GetString(5), reader.GetBoolean(6));

    private const string Select = """
        SELECT "Id","Token","Name","Provider","Address","Model","Active" FROM "AiProfiles"
        """;

    internal static async Task<List<AiProfile>> AllAsync(IServiceProvider sp, ClaimsPrincipal user, CancellationToken ct)
    {
        AiStore.RequireUser(user, admin: true);
        await ImportAsync(sp, ct);
        await using var cmd = sp.Db().CreateCommand(Select + """ ORDER BY lower("Name")""");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var profiles = new List<AiProfile>();
        while (await reader.ReadAsync(ct)) profiles.Add(Read(reader));
        return profiles;
    }

    internal static async Task<AiProfile> GetAsync(IServiceProvider sp, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        AiStore.RequireUser(user, admin: true);
        await using var cmd = sp.Db().CreateCommand(Select + """ WHERE "Id"=@id""").With("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new AiException("Dieses Profil existiert nicht mehr.", 404);
        return Read(reader);
    }

    internal static async Task<AiTarget> ActiveAsync(IServiceProvider sp, ClaimsPrincipal user, CancellationToken ct)
    {
        AiStore.RequireUser(user);
        await ImportAsync(sp, ct);
        await using var cmd = sp.Db().CreateCommand(Select + " WHERE \"Active\"");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct)) return await TargetAsync(sp, Read(reader), ct);

        var relay = await sp.GetRequiredService<MatBindings>().GetAsync(MatCapabilities.AiOpenAi, ct);
        if (!relay.IsBound) throw new AiException("Kein KI-Profil eingerichtet. Bitte zuerst eine Verbindung anlegen.", 503);
        return new AiTarget(new AiProfile(0, Guid.Empty, "MatAi", "MatAi", CheckAddress(relay.ServerUrl),
            relay["model"] ?? "default", true), relay.Key);
    }

    internal static async Task<string?> RelayModelAsync(IServiceProvider sp, ClaimsPrincipal user, CancellationToken ct)
    {
        AiStore.RequireUser(user, admin: true);
        var binding = await sp.GetRequiredService<MatBindings>().GetAsync(MatCapabilities.AiOpenAi, ct);
        return binding.IsBound ? binding["model"] ?? "default" : null;
    }

    internal static async Task UseRelayAsync(IServiceProvider sp, ClaimsPrincipal user, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user, admin: true);
        if (await RelayModelAsync(sp, user, ct) == null) throw new AiException("Verbinde zuerst MatAi in Mattiverse.");
        await using var conn = await sp.Db().OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockAsync(conn, ct);
        await using var reset = new NpgsqlCommand("""
            UPDATE "AiProfiles" SET "Active"=false,"UpdateUserId"=@actor,"UpdateDate"=now() WHERE "Active"
            """, conn).With("actor", actor);
        await reset.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task<AiTarget> TargetAsync(IServiceProvider sp, AiProfile profile, CancellationToken ct)
    {
        if (profile.Provider == "ChatGPT") return new AiTarget(profile, null);

        var key = await sp.GetRequiredService<AiVault>().ReadAsync(profile, ct);
        if (key == null && profile.Provider != "Eigener Server")
            throw new AiException("Der API-Schlüssel fehlt. Bitte das Profil neu verbinden.", 503);
        return new AiTarget(profile, key);
    }

    internal static async Task<List<AiModel>> ModelsAsync(IServiceProvider sp, ClaimsPrincipal user, long id, string? provider,
        string? address, string? key, CancellationToken ct)
    {
        AiStore.RequireUser(user, admin: true);
        if (provider == null || !Templates.TryGetValue(provider, out var template)) throw new AiException("Unbekannter Anbieter.");
        var stored = id > 0 ? await GetAsync(sp, user, id, ct) : null;
        if (stored != null && stored.Provider != provider) throw new AiException("Das Profil hat einen anderen Anbieter.");
        if (provider == "ChatGPT")
        {
            if (stored == null) throw new AiException("Zuerst das Profil speichern und bei ChatGPT anmelden.");
            return await AiTransport.ModelsAsync(sp, new AiTarget(stored, null), ct);
        }
        address = provider == "Eigener Server" ? CheckAddress(address) : template.Address;
        if (stored?.Address == address && string.IsNullOrWhiteSpace(key))
            return await AiTransport.ModelsAsync(sp, await TargetAsync(sp, stored, ct), ct);
        if (provider != "Eigener Server" && string.IsNullOrWhiteSpace(key))
            throw new AiException("Bitte zuerst den Schlüssel eintragen.");
        if (key?.Length > 4096 || key?.Any(char.IsControl) == true) throw new AiException("Ungültiger Schlüssel.");
        var test = new AiProfile(0, Guid.Empty, "", provider, address, "", false);
        return await AiTransport.ModelsAsync(sp, new AiTarget(test, key?.Trim()), ct);
    }

    internal static async Task<long> SaveAsync(IServiceProvider sp, ClaimsPrincipal user, long id, string? name,
        string? provider, string? address, string? model, string? key, bool activate, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user, admin: true);
        if (provider is null || !Templates.TryGetValue(provider, out var template)) throw new AiException("Unbekannter Anbieter.");
        if (string.IsNullOrWhiteSpace(model) || model.Length > 160 || model.Any(char.IsControl))
            throw new AiException("Gültigen Modellnamen eingeben.");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100) throw new AiException("Profilnamen eingeben.");
        address = provider == "ChatGPT" ? template.Address : CheckAddress(address);
        if (provider != "Eigener Server" && address != template.Address)
            throw new AiException("Für eine andere Adresse bitte „Eigener Server“ wählen.");
        key = provider == "ChatGPT" || string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        if (key != null && (key.Length > 4096 || key.Any(c => c is < '!' or > '~')))
            throw new AiException("Der API-Schlüssel enthält ungültige Zeichen.");

        var vault = sp.GetRequiredService<AiVault>();
        await using var conn = await sp.Db().OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockAsync(conn, ct);
        AiProfile? old = null;
        if (id > 0)
        {
            await using var query = new NpgsqlCommand(Select + """ WHERE "Id"=@id""", conn).With("id", id);
            await using var reader = await query.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) throw new AiException("Das Profil existiert nicht mehr.");
            old = Read(reader);
            if (old.Provider != provider) throw new AiException("Für einen anderen Anbieter ein neues Profil anlegen.");
        }
        var sameEndpoint = old?.Address == address;
        if (provider is not ("ChatGPT" or "Eigener Server") && key is null && (!sameEndpoint || !vault.Exists(old!)))
            throw new AiException("Bitte den API-Schlüssel eintragen.");
        if (old != null && !sameEndpoint && key is null && vault.Exists(old))
            throw new AiException("Neue Adresse gewählt. Bitte einen neuen Schlüssel angeben oder ein separates Profil anlegen.");
        var profile = new AiProfile(id, sameEndpoint ? old!.Token : Guid.NewGuid(), name.Trim(), provider,
            address, model.Trim(), activate || old?.Active == true);

        try
        {
            var savedId = await WriteAsync(conn, actor, profile, ct);
            if (key != null) await vault.WriteAsync(profile, key);
            await tx.CommitAsync(CancellationToken.None);
            if (old != null && !sameEndpoint) await vault.DeleteAsync(old);
            return savedId;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new AiException("Diesen Profilnamen gibt es bereits.");
        }
    }

    private static async Task LockAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""LOCK TABLE "AiProfiles" IN SHARE ROW EXCLUSIVE MODE""", conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> WriteAsync(NpgsqlConnection conn, long actor, AiProfile profile, CancellationToken ct)
    {
        if (profile.Active)
        {
            await using var reset = new NpgsqlCommand("""
                UPDATE "AiProfiles" SET "Active"=false,"UpdateUserId"=@actor,"UpdateDate"=now() WHERE "Active"
                """, conn).With("actor", actor);
            await reset.ExecuteNonQueryAsync(ct);
        }
        var sql = profile.Id == 0 ? """
            INSERT INTO "AiProfiles" ("Token","Name","Provider","Address","Model","Active","CreateUserId","UpdateUserId")
            VALUES (@token,@name,@provider,@address,@model,@active OR NOT EXISTS(SELECT 1 FROM "AiProfiles"),@actor,@actor)
            RETURNING "Id"
            """ : """
            UPDATE "AiProfiles" SET "Token"=@token,"Name"=@name,"Provider"=@provider,"Address"=@address,"Model"=@model,
                "Active"=@active,"UpdateDate"=now(),"UpdateUserId"=@actor WHERE "Id"=@id RETURNING "Id"
            """;
        await using var write = new NpgsqlCommand(sql, conn).With("id", profile.Id).With("actor", actor)
            .With("token", profile.Token).With("name", profile.Name).With("provider", profile.Provider)
            .With("address", profile.Address).With("model", profile.Model).With("active", profile.Active);
        return (long)(await write.ExecuteScalarAsync(ct) ?? throw new AiException("Dieses Profil existiert nicht mehr."));
    }

    internal static async Task DeleteAsync(IServiceProvider sp, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user, admin: true);
        await using var conn = await sp.Db().OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockAsync(conn, ct);
        await using var remove = new NpgsqlCommand("""
            DELETE FROM "AiProfiles" WHERE "Id"=@id RETURNING "Id","Token","Name","Provider","Address","Model","Active"
            """, conn).With("id", id);
        AiProfile old;
        await using (var reader = await remove.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) throw new AiException("Dieses Profil existiert nicht mehr.");
            old = Read(reader);
        }
        if (old.Active)
        {
            await using var next = new NpgsqlCommand("""
                UPDATE "AiProfiles" SET "Active"=true,"UpdateUserId"=@actor,"UpdateDate"=now()
                WHERE "Id"=(SELECT min("Id") FROM "AiProfiles")
                """, conn).With("actor", actor);
            await next.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        await sp.GetRequiredService<AiVault>().DeleteAsync(old);
    }

    // One-time migration of an existing single-key configuration. The system actor is zero.
    private static async Task ImportAsync(IServiceProvider sp, CancellationToken ct)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var key = config["Ai:ApiKey"];
        if (string.IsNullOrWhiteSpace(key)) return;
        await using var conn = await sp.Db().OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockAsync(conn, ct);
        await using var mark = new NpgsqlCommand("""
            INSERT INTO "AiSettings" ("Id","Imported","CreateUserId","UpdateUserId") VALUES (1,true,0,0)
            ON CONFLICT ("Id") DO UPDATE SET "Imported"=true,"UpdateUserId"=0,"UpdateDate"=now()
                WHERE NOT "AiSettings"."Imported"
            """, conn);
        if (await mark.ExecuteNonQueryAsync(ct) == 0) return;
        await using var count = new NpgsqlCommand("""SELECT EXISTS(SELECT 1 FROM "AiProfiles")""", conn);
        if (await count.ExecuteScalarAsync(ct) is false)
        {
            var address = CheckAddress(config["Ai:BaseUrl"] ?? Templates["OpenAI"].Address);
            var profile = new AiProfile(0, Guid.NewGuid(), "Import", "Eigener Server", address,
                config["Ai:Model"] ?? Templates["OpenAI"].Model, true);
            await WriteAsync(conn, 0, profile, ct);
            await sp.GetRequiredService<AiVault>().WriteAsync(profile, key.Trim());
        }
        await tx.CommitAsync(CancellationToken.None);
    }
}
