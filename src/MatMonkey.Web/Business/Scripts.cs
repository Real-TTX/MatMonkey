using System.Security.Claims;
using System.Text.Json;
using MatMonkey.Web.Ai;
using Npgsql;

namespace MatMonkey.Web.Business;

public sealed class Script
{
    public long Id { get; set; }
    public long Revision { get; set; }
    public string Name { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Path { get; set; } = "/";
    public string Kind { get; set; } = "js";
    public string Trigger { get; set; } = "manual";
    public string Code { get; set; } = "";
    public bool Enabled { get; set; }
    public bool AllowContext { get; set; }
}

public static class Scripts
{
    public static string ValidateOrigin(string? input)
    {
        var origin = input?.Trim().TrimEnd('/');
        if (origin is not { Length: > 0 and <= 300 } || origin.Any(char.IsWhiteSpace) ||
            !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.HostNameType == UriHostNameType.Basic ||
            origin[(origin.IndexOf(':') + 1)..] is not ['/', '/', ..] ||
            origin[(origin.IndexOf(':') + 3)..].IndexOfAny(['/', '?', '#', '@', '\\', '%', '*']) != -1)
        {
            throw new ArgumentException("Gib eine vollständige Website ohne Pfad an, zum Beispiel https://example.org.");
        }
        var result = new UriBuilder(uri) { Host = uri.IdnHost }.Uri.GetLeftPart(UriPartial.Authority);
        if (result.Length > 300)
            throw new ArgumentException("Die Adresse ist zu lang.");
        return result;
    }

    internal static void ValidatePath(string? path)
    {
        if (path is not { Length: > 0 and <= 500 } || path[0] != '/' ||
            path.Any(c => char.IsControl(c) || c is '?' or '#' or '\\' or '*'))
            throw new ArgumentException("Der Pfad muss mit / beginnen. Verwende keine Platzhalter, Parameter oder Anker.");
    }

    public static void Validate(Script script)
    {
        script.Name = script.Name?.Trim() ?? "";
        if (script.Name.Length is 0 or > 100 || script.Name.Any(char.IsControl))
            throw new ArgumentException("Der Name braucht 1 bis 100 Zeichen.");
        script.Origin = ValidateOrigin(script.Origin);
        ValidatePath(script.Path);
        if (script.Kind is not ("js" or "ai" or "tool") || script.Trigger is not ("manual" or "load"))
            throw new ArgumentException("Wähle einen gültigen Typ und Auslöser.");
        if (script.Kind == "tool")
        {
            if (script.Trigger != "manual")
                throw new ArgumentException("Erweiterungen mit Vorschau werden im Browser manuell gestartet.");
            if (string.IsNullOrWhiteSpace(script.Code) || script.Code.Length > 40000)
                throw new ArgumentException("Die Erweiterung braucht 1 bis 40.000 Zeichen.");
            try { ToolPlan.Parse(script.Code); }
            catch (AiException ex) { throw new ArgumentException(ex.Message, ex); }
            script.AllowContext = false;
            return;
        }
        if (string.IsNullOrWhiteSpace(script.Code) || script.Code.Contains('\0') ||
            script.Code.Length > (script.Kind == "js" ? 100000 : 2000))
            throw new ArgumentException(script.Kind == "ai"
                ? "Die KI-Anweisung braucht 1 bis 2.000 Zeichen." : "Der Quelltext braucht 1 bis 100.000 Zeichen.");
        script.AllowContext &= script.Kind == "ai";
    }

    private static async Task<List<Script>> ReadAsync(NpgsqlDataSource db, ClaimsPrincipal user,
        bool enabledOnly, long? id, bool includeCode, CancellationToken ct)
    {
        var owner = Library.Owner(user);
        await using var cmd = db.CreateCommand("""
            SELECT "Id","Name","Origin","Path","Kind","Trigger","Enabled","AllowContext",
                   "Revision", CASE WHEN $4 THEN "Code" ELSE '' END
              FROM "Scripts" WHERE "OwnerId"=$1 AND (NOT $2 OR "Enabled") AND ($3::bigint IS NULL OR "Id"=$3)
             ORDER BY "UpdateDate" DESC, "Id" DESC
            """);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(enabledOnly);
        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Bigint, (object?)id ?? DBNull.Value);
        cmd.Parameters.AddWithValue(includeCode);
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        var scripts = new List<Script>();
        while (await rows.ReadAsync(ct))
        {
            scripts.Add(new()
            {
                Id = rows.GetInt64(0), Name = rows.GetString(1), Origin = rows.GetString(2),
                Path = rows.GetString(3), Kind = rows.GetString(4), Trigger = rows.GetString(5),
                Enabled = rows.GetBoolean(6), AllowContext = rows.GetBoolean(7),
                Revision = rows.GetInt64(8), Code = rows.GetString(9)
            });
        }
        return scripts;
    }

    public static async Task<ResultsPage<Script>> ListAsync(NpgsqlDataSource db, ClaimsPrincipal user, string? q,
        string? filter, string? sort, int p, CancellationToken ct)
    {
        IEnumerable<Script> all = await ReadAsync(db, user, false, null, false, ct);
        if (!string.IsNullOrWhiteSpace(q))
            all = all.Where(s => (s.Name + " " + s.Origin + s.Path).Contains(q.Trim(), StringComparison.OrdinalIgnoreCase));
        all = filter switch
        {
            "enabled" => all.Where(s => s.Enabled),
            "disabled" => all.Where(s => !s.Enabled),
            "ai" or "js" or "tool" => all.Where(s => s.Kind == filter),
            "load" or "manual" => all.Where(s => s.Trigger == filter),
            _ => all
        };
        return ResultsPage<Script>.Slice(sort switch
        {
            "name" => all.OrderBy(s => s.Name),
            "site" => all.OrderBy(s => s.Origin),
            _ => all
        }, p);
    }

    public static Task<List<Script>> SyncAsync(NpgsqlDataSource db, ClaimsPrincipal user, CancellationToken ct) =>
        ReadAsync(db, user, true, null, true, ct);

    public static async Task<Script?> GetAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id, CancellationToken ct) =>
        (await ReadAsync(db, user, false, id, true, ct)).SingleOrDefault();

    public static Task<long> SaveAsync(NpgsqlDataSource db, ClaimsPrincipal user, Script item, CancellationToken ct) =>
        WriteAsync(db, user, item, null, ct);

    internal static Task<long> AcceptAsync(NpgsqlDataSource db, ClaimsPrincipal user, Script script, long proposal,
        CancellationToken ct) => WriteAsync(db, user, script, null, ct, proposal);

    private static async Task<long> WriteAsync(NpgsqlDataSource db, ClaimsPrincipal user, Script item,
        long? runId, CancellationToken ct, long? proposal = null)
    {
        var owner = Library.Owner(user);
        Validate(item);
        await using var cmd = db.CreateCommand(item.Id == 0 ? """
            INSERT INTO "Scripts" ("OwnerId","Name","Origin","Path","Kind","Trigger","Enabled","AllowContext",
                                   "Code","CreateUserId","UpdateUserId","RunId")
            VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$1,$1,$10) RETURNING "Id"
            """ : """
            WITH original AS MATERIALIZED (
                SELECT "Id","Revision" FROM "Scripts"
                WHERE "OwnerId"=$1 AND "Id"=$10 AND "Revision"=$11 FOR UPDATE
            ), saved AS (
                UPDATE "Scripts" SET "Name"=$2, "Origin"=$3, "Path"=$4, "Kind"=$5, "Trigger"=$6, "Enabled"=$7,
                    "AllowContext"=$8, "Code"=$9, "UpdateUserId"=$1, "UpdateDate"=now(), "Revision"="Scripts"."Revision"+1
                FROM original WHERE "Scripts"."Id"=original."Id" AND "Scripts"."Revision"=original."Revision"
                    AND ($12::bigint IS NULL OR EXISTS (
                        SELECT FROM "ScriptChanges" WHERE "ScriptId"=original."Id" AND "Revision"=original."Revision"
                            AND "Id"=$12 FOR UPDATE
                    ))
                RETURNING "Scripts"."Id"
            ), expired AS (
                DELETE FROM "ScriptChanges" WHERE "ScriptId" IN (SELECT "Id" FROM saved) AND "Revision" <= $11
            )
            SELECT "Id" FROM saved
            """);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(item.Name);
        cmd.Parameters.AddWithValue(item.Origin);
        cmd.Parameters.AddWithValue(item.Path);
        cmd.Parameters.AddWithValue(item.Kind);
        cmd.Parameters.AddWithValue(item.Trigger);
        cmd.Parameters.AddWithValue(item.Enabled);
        cmd.Parameters.AddWithValue(item.AllowContext);
        cmd.Parameters.AddWithValue(item.Code);
        if (item.Id == 0)
            cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Bigint, (object?)runId ?? DBNull.Value);
        else
        {
            cmd.Parameters.AddWithValue(item.Id);
            cmd.Parameters.AddWithValue(item.Revision);
            cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Bigint, (object?)proposal ?? DBNull.Value);
        }
        return await cmd.ExecuteScalarAsync(ct) as long? ?? throw Conflict();
    }

    public static async Task DeleteAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id, long revision, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            DELETE FROM "Scripts" WHERE "OwnerId"=$1 AND "Id"=$2 AND "Revision"=$3
            """);
        cmd.Parameters.AddWithValue(Library.Owner(user));
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(revision);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw Conflict();
    }

    private static InvalidOperationException Conflict() =>
        new("Das Skript wurde inzwischen geändert oder gelöscht. Lade es erneut, bevor du fortfährst.");

    internal static Task<long> UserScriptDraftAsync(NpgsqlDataSource db, ClaimsPrincipal user, string origin, AiResult result,
        CancellationToken ct, string path = "/", string trigger = "load", string? name = null)
    {
        var draft = result.Script ?? throw new AiException("Der JavaScript-Entwurf fehlt.", 502);
        return WriteAsync(db, user, new Script
        {
            Name = string.IsNullOrEmpty(name) ? draft.Name : name, Kind = "js", Origin = origin, Path = path,
            Trigger = trigger, Enabled = false, Code = draft.Code
        }, result.RunId, ct);
    }

    internal static Task<long> ToolDraftAsync(NpgsqlDataSource db, ClaimsPrincipal user, string origin, string path,
        ToolPlan plan, long runId, CancellationToken ct)
    {
        Library.Owner(user);
        return WriteAsync(db, user, new Script
        {
            Name = plan.Name, Kind = "tool", Origin = origin, Path = path, Code = plan.ToJson()
        }, runId, ct);
    }

    public static Task<long> DraftAsync(NpgsqlDataSource db, ClaimsPrincipal user, string origin, string? effect,
        string? selector, long runId, CancellationToken ct)
    {
        Library.Owner(user);
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 500 || selector.Any(char.IsControl))
            throw new ArgumentException("Die KI hat keinen verwendbaren Selektor geliefert.");
        var operation = effect switch
        {
            "highlight" => "element.style.outline = '3px solid #bd4619';",
            "hide" => "element.hidden = true;",
            _ => throw new ArgumentException("Diese Seitenaktion ist nicht erlaubt.")
        };
        var site = ValidateOrigin(origin);
        return WriteAsync(db, user, new Script
        {
            Name = "KI-Entwurf · " + new Uri(site).Host[..Math.Min(75, new Uri(site).Host.Length)],
            Origin = site,
            Code = $$"""
                for (const element of document.querySelectorAll({{JsonSerializer.Serialize(selector)}})) {
                  {{operation}}
                }
                """
        }, runId, ct);
    }

    public static async Task<bool> UndoAsync(NpgsqlDataSource db, ClaimsPrincipal user, long runId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            DELETE FROM "Scripts" WHERE "OwnerId"=$1 AND "RunId"=$2 AND "Revision"=1 AND NOT "Enabled"
            """);
        command.Parameters.AddWithValue(Library.Owner(user));
        command.Parameters.AddWithValue(runId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
