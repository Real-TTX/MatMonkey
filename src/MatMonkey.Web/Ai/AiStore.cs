using System.Security.Claims;
using Npgsql;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MatMonkey.Tests")]

namespace MatMonkey.Web.Ai;

public sealed class AiException(string message, int statusCode = 400) : InvalidOperationException(message)
{
    public int StatusCode { get; } = statusCode;
}

public static class AiSetup
{
    internal const string Client = "MatMonkey.Ai";

    public static IServiceCollection AddMonkeyAi(this IServiceCollection services)
    {
        services.AddHttpClient(Client, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(280);
            client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MatMonkey/1.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }).RemoveAllLoggers();

        return services.AddSingleton<AiVault>();
    }

    public static async Task InitializeMonkeyAiAsync(this WebApplication app)
    {
        var db = app.Services.GetRequiredService<NpgsqlDataSource>();
        await using var schema = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS "AiProfiles" (
                "Id" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                "Token" uuid UNIQUE NOT NULL,
                "Name" text NOT NULL,
                "Provider" text NOT NULL,
                "Address" text NOT NULL,
                "Model" text NOT NULL,
                "Active" boolean NOT NULL,
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "OneActiveAiProfile" ON "AiProfiles" ("Active") WHERE "Active";
            CREATE UNIQUE INDEX IF NOT EXISTS "UniqueAiProfileName" ON "AiProfiles" (lower("Name"));

            CREATE TABLE IF NOT EXISTS "AiSettings" (
                "Id" bigint PRIMARY KEY CHECK ("Id" = 1),
                "Instruction" text NOT NULL DEFAULT '',
                "Imported" boolean NOT NULL DEFAULT false,
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "AiRuns" (
                "Id" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                "Action" text NOT NULL,
                "Profile" text NOT NULL,
                "Model" text NOT NULL,
                "Status" text NOT NULL,
                "Tokens" bigint NOT NULL DEFAULT 0,
                "Reserved" bigint NOT NULL DEFAULT 0,
                "Steps" text[] NOT NULL DEFAULT '{}',
                "Result" text,
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "AiRunsByAccount" ON "AiRuns" ("CreateUserId", "CreateDate");
            UPDATE "AiRuns" SET "Status"='Abgebrochen', "Tokens"="Tokens"+"Reserved", "Reserved"=0,
                "Steps"=array_append("Steps", 'Server neu gestartet'), "UpdateDate"=now() WHERE "Status"='Läuft';
            """);
        await schema.ExecuteNonQueryAsync();
    }
}

internal static class AiStore
{
    internal static long RequireUser(ClaimsPrincipal user, bool admin = false)
    {
        if (user.Identity?.IsAuthenticated != true ||
            !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
            id <= 0 || (admin && !user.IsInRole("Admin")))
            throw new UnauthorizedAccessException();
        return id;
    }

    internal static NpgsqlDataSource Db(this IServiceProvider services) => services.GetRequiredService<NpgsqlDataSource>();

    internal static NpgsqlCommand With(this NpgsqlCommand cmd, string key, object value)
    {
        cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }

    internal static async Task<string> InstructionAsync(IServiceProvider sp, ClaimsPrincipal user, CancellationToken ct)
    {
        RequireUser(user);
        await using var query = sp.Db().CreateCommand("""SELECT "Instruction" FROM "AiSettings" WHERE "Id"=1""");
        return await query.ExecuteScalarAsync(ct) as string ?? "";
    }

    internal static async Task SetInstructionAsync(IServiceProvider sp, ClaimsPrincipal user, string? text, CancellationToken ct)
    {
        var actor = RequireUser(user, admin: true);
        if (text?.Length > 6000) throw new AiException("Die Grundanweisung darf höchstens 6.000 Zeichen enthalten.");
        await using var save = sp.Db().CreateCommand("""
            INSERT INTO "AiSettings" ("Id","Instruction","CreateUserId","UpdateUserId") VALUES (1,@text,@actor,@actor)
            ON CONFLICT ("Id") DO UPDATE SET "Instruction"=@text,"UpdateDate"=now(),"UpdateUserId"=@actor
            """).With("text", text?.Trim() ?? "").With("actor", actor);
        await save.ExecuteNonQueryAsync(ct);
    }
}
