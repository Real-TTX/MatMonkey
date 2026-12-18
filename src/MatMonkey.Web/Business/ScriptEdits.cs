using System.Security.Claims;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using Npgsql;

namespace MatMonkey.Web.Business;

internal sealed record ScriptReview(Script Source, ScriptPatch Patch);

internal static class ScriptEdits
{
    internal static async Task<AiResult> RequestAsync(IServiceProvider services, ClaimsPrincipal user,
        UserScriptInput input, string instruction, string? context, bool consent, CancellationToken ct)
    {
        if (input.Source is not { Kind: "js" } source || !consent)
            throw new AiException("Gib den gespeicherten JavaScript-Quelltext für die Bearbeitung frei.", 403);
        var owner = Library.Owner(user);
        var db = services.GetRequiredService<NpgsqlDataSource>();
        // Check the saved source before sending it, and again below after the potentially long model call.
        var saved = await Scripts.GetAsync(db, user, source.Id, ct);
        if (saved is not { Kind: "js" } || saved.Revision != source.Revision || saved.Code != source.Code ||
            saved.Origin != source.Origin || saved.Trigger != source.Trigger) throw Conflict();
        var result = await AiService.RunAsync(services, user, "userscript-edit", instruction, context, consent,
            ct, null, input);
        // A run has at most one proposal. Keep its validated changes separate from executable scripts.
        await using var cmd = db.CreateCommand("""
            INSERT INTO "ScriptChanges" ("Id","ScriptId","Revision","Patch","CreateUserId","UpdateUserId")
            SELECT $1,"Id","Revision",$2,$3,$3 FROM "Scripts"
            WHERE "OwnerId"=$3 AND "Id"=$4 AND "Revision"=$5 AND "Code"=$6 AND "Kind"='js'
            FOR UPDATE
            """);
        cmd.Parameters.AddWithValue(result.RunId);
        cmd.Parameters.AddWithValue(result.Patch!.Json);
        cmd.Parameters.AddWithValue(owner);
        cmd.Parameters.AddWithValue(source.Id);
        cmd.Parameters.AddWithValue(source.Revision);
        cmd.Parameters.AddWithValue(source.Code);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw Conflict();
        return result;
    }

    internal static async Task<ScriptReview?> GetAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p."ScriptId",p."Revision",p."Patch" FROM "ScriptChanges" p
            JOIN "Scripts" s ON s."Id"=p."ScriptId" AND s."Revision"=p."Revision"
            WHERE p."Id"=$1 AND s."OwnerId"=$2 AND s."Kind"='js'
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(Library.Owner(user));
        long scriptId, revision;
        string changes;
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return null;
            scriptId = row.GetInt64(0);
            revision = row.GetInt64(1);
            changes = row.GetString(2);
        }
        var original = await Scripts.GetAsync(db, user, scriptId, ct);
        if (original == null || original.Revision != revision) return null;
        return new ScriptReview(original, ScriptPatch.Parse(original.Code, JsonNode.Parse(changes)));
    }

    internal static async Task<long> ApplyAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id,
        bool confirmed, CancellationToken ct)
    {
        if (!confirmed) throw new AiException("Prüfe die Änderungen und bestätige die Übernahme.");
        var review = await GetAsync(db, user, id, ct) ?? throw Conflict();
        // Neither the updated code nor the activation state comes from the posted form.
        review.Source.Code = review.Patch.Code;
        return await Scripts.AcceptAsync(db, user, review.Source, id, ct);
    }

    internal static async Task DiscardAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            DELETE FROM "ScriptChanges" p USING "Scripts" s
            WHERE p."Id"=$1 AND p."ScriptId"=s."Id" AND s."OwnerId"=$2
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(Library.Owner(user));
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw Conflict();
    }

    private static AiException Conflict() =>
        new("Das Skript hat sich geändert oder der Vorschlag ist nicht mehr verfügbar. Erstelle einen neuen Vorschlag.", 409);
}
