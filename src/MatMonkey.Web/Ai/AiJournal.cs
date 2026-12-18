using System.Security.Claims;
using System.Security.Cryptography;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace MatMonkey.Web.Ai;

public sealed record AiActivity(long Id, string Action, string Profile, string Model, string Status, long Tokens,
    string[] Steps, DateTime Created, string? Result, bool CanUndo, bool CanReview);

internal static class AiJournal
{
    internal static async Task<long> StartAsync(IServiceProvider sp, long actor, string action, AiProfile profile,
        bool context, CancellationToken ct)
    {
        await using var cmd = sp.Db().CreateCommand("""
            INSERT INTO "AiRuns" ("Action","Profile","Model","Status","Steps","CreateUserId","UpdateUserId")
            VALUES (@action,@profile,@model,'Läuft',ARRAY[@step],@actor,@actor) RETURNING "Id"
            """).With("action", action).With("profile", profile.Name).With("model", profile.Model).With("actor", actor)
            .With("step", action == "userscript-ai" ? "KI-Aufruf eines freigegebenen Skripts." :
                action == "userscript-edit" ? (context ? "Quelltext und Seiteninhalt freigegeben." : "Quelltext freigegeben.") :
                context ? "Auftrag mit freigegebenem Seiteninhalt." : "Auftrag ohne Seiteninhalt.");
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // One lock per account. Parallel requests must see previous reservations before they can spend anything.
    internal static async Task ReserveAsync(IServiceProvider sp, long actor, long run, int amount, CancellationToken ct)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        await using var conn = await sp.Db().OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@id)", conn).With("id", -actor);
        await gate.ExecuteNonQueryAsync(ct);
        await using var cost = new NpgsqlCommand("""
            SELECT COALESCE(SUM("Tokens"+"Reserved") FILTER(WHERE "CreateDate" >= date_trunc('day',now(),'UTC')),0)::bigint,
                COALESCE(SUM("Tokens"+"Reserved"),0)::bigint FROM "AiRuns"
            WHERE "CreateUserId"=@actor AND "CreateDate" >= date_trunc('month',now(),'UTC')
            """, conn).With("actor", actor);
        await using (var reader = await cost.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            if (reader.GetInt64(0) + amount > config.GetValue("Ai:DailyTokens", 100_000L))
                throw new AiException("Das Tagesbudget reicht für diese Anfrage nicht aus.", 429);
            if (reader.GetInt64(1) + amount > config.GetValue("Ai:MonthlyTokens", 1_000_000L))
                throw new AiException("Das Monatsbudget reicht für diese Anfrage nicht aus.", 429);
        }
        await using var reserve = new NpgsqlCommand("""
            UPDATE "AiRuns" SET "Reserved"=@amount,"UpdateDate"=now(),
                "Steps"=array_append("Steps",'Budget geprüft. Anfrage an Anbieter.')
            WHERE "CreateUserId"=@actor AND "Id"=@id AND "Status"='Läuft'
            """, conn).With("actor", actor).With("id", run).With("amount", amount);
        if (await reserve.ExecuteNonQueryAsync(ct) != 1) throw new AiException("Der Lauf ist bereits beendet.");
        await tx.CommitAsync(ct);
    }

    internal static async Task RecordAsync(IServiceProvider sp, long actor, long run, string step, int? used = null)
    {
        await using var cmd = sp.Db().CreateCommand("""
            UPDATE "AiRuns" SET "Tokens"="Tokens"+@used,"Reserved"=CASE WHEN @settled THEN 0 ELSE "Reserved" END,
                "UpdateDate"=now(),"Steps"=array_append("Steps",@step)
            WHERE "CreateUserId"=@actor AND "Id"=@id AND "Status"='Läuft'
            """).With("actor", actor).With("id", run).With("step", step).With("settled", used.HasValue).With("used", used ?? 0);
        await cmd.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private static IDataProtector ResultProtector(IServiceProvider sp, long actor, long run) =>
        sp.GetRequiredService<IDataProtectionProvider>().CreateProtector("MatMonkey.AiResult.v1", $"{actor}/{run}");

    internal static async Task FinishAsync(IServiceProvider sp, long actor, long run, string status, string step, string? result)
    {
        var protectedResult = result == null ? "" : ResultProtector(sp, actor, run).Protect(result);
        await using var cmd = sp.Db().CreateCommand("""
            UPDATE "AiRuns" SET "Status"=@status,"Reserved"=0,"Steps"=array_append("Steps",@step),
                "Result"=NULLIF(@result,''),"UpdateDate"=now() WHERE "Id"=@id AND "CreateUserId"=@actor AND "Status"='Läuft'
            """).With("id", run).With("actor", actor).With("step", step).With("status", status).With("result", protectedResult);
        await cmd.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private const string LatestDraft = """
        SELECT r."Id" FROM "AiRuns" r JOIN "Scripts" s ON s."RunId"=r."Id" AND s."OwnerId"=r."CreateUserId"
        WHERE r."CreateUserId"=@actor AND r."Status"='Fertig' AND r."Action" IN ('script', 'create', 'userscript')
              AND s."Revision"=1 AND NOT s."Enabled"
        ORDER BY r."Id" DESC LIMIT 1
        """;

    internal static async Task<(List<AiActivity> Items, int Pages, int Current)> ListAsync(IServiceProvider sp, ClaimsPrincipal user,
        string? q, string? filter, string? sort, int p, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user);
        const int size = 20;
        const string where = """
             FROM "AiRuns" WHERE "CreateUserId"=@actor AND (@filter='' OR "Status"=@filter OR "Action"=@filter)
             AND strpos(lower("Profile" || ' ' || "Model" || ' ' || "Status"),lower(@q))>0
            """;
        NpgsqlCommand Query(string sql) => sp.Db().CreateCommand(sql).With("actor", actor).With("q", q?.Trim() ?? "")
            .With("filter", filter ?? "");

        await using var count = Query("SELECT count(*)::int " + where);
        var pages = Math.Max(1, ((int)(await count.ExecuteScalarAsync(ct))! + size - 1) / size);
        p = Math.Clamp(p, 1, pages);
        var order = sort switch
        {
            "old" => "\"Id\" ASC",
            "tokens" => "\"Tokens\" DESC,\"Id\" DESC",
            _ => "\"Id\" DESC"
        };
        await using var cmd = Query($"""
            SELECT "Id","Action","Profile","Model","Status","Tokens","Steps","CreateDate","Result","Id"=({LatestDraft}),
                EXISTS (SELECT FROM "ScriptChanges" p JOIN "Scripts" s ON s."Id"=p."ScriptId"
                        WHERE p."Id"="AiRuns"."Id" AND s."OwnerId"=@actor AND p."Revision"=s."Revision")
            {where} ORDER BY {order} LIMIT @size OFFSET @skip
            """).With("size", size).With("skip", (p - 1) * size);
        var items = new List<AiActivity>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetInt64(0);
            string? result = null;
            if (!reader.IsDBNull(8))
            {
                try { result = ResultProtector(sp, actor, id).Unprotect(reader.GetString(8)); }
                catch (CryptographicException) { result = "Ergebnis nicht mehr lesbar."; }
            }
            items.Add(new AiActivity(id, reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.GetInt64(5), reader.GetFieldValue<string[]>(6), reader.GetDateTime(7), result,
                !reader.IsDBNull(9) && reader.GetBoolean(9), reader.GetBoolean(10)));
        }
        return (items, pages, p);
    }

    internal static async Task UndoAsync(IServiceProvider sp, ClaimsPrincipal user, long run, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user);
        await using var check = sp.Db().CreateCommand(LatestDraft).With("actor", actor);
        if (await check.ExecuteScalarAsync(ct) is not long latest || latest != run ||
            !await Scripts.UndoAsync(sp.Db(), user, run, ct))
            throw new AiException("Nur der neueste unveränderte Entwurf kann zurückgenommen werden.");
        await using var update = sp.Db().CreateCommand("""
            UPDATE "AiRuns" SET "Status"='Rückgängig',"Steps"=array_append("Steps",'Entwurf entfernt.'),"UpdateDate"=now()
            WHERE "CreateUserId"=@actor AND "Id"=@id
            """).With("actor", actor).With("id", run);
        await update.ExecuteNonQueryAsync(CancellationToken.None);
    }
}
