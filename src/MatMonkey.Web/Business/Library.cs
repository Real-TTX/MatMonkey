using System.Security.Claims;
using Npgsql;

namespace MatMonkey.Web.Business;

public static class Library
{
    internal static long Owner(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated == true &&
            long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out long owner) && owner > 0)
        {
            return owner;
        }
        throw new UnauthorizedAccessException();
    }

    public static async Task InitializeAsync(NpgsqlDataSource db)
    {
        await using var command = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS "Scripts" (
                "Id" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                "OwnerId" bigint NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
                "Name" varchar(100) NOT NULL,
                "Origin" varchar(300) NOT NULL,
                "Path" varchar(500) NOT NULL,
                "Kind" varchar(10) NOT NULL CONSTRAINT "ScriptsKind" CHECK ("Kind" IN ('js', 'ai', 'tool')),
                "Trigger" varchar(10) NOT NULL CHECK ("Trigger" IN ('manual', 'load')),
                "Enabled" boolean NOT NULL,
                "AllowContext" boolean NOT NULL,
                "Code" text NOT NULL,
                "Revision" bigint NOT NULL DEFAULT 1,
                "RunId" bigint UNIQUE,
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );
            DO $upgrade$
            BEGIN
                IF EXISTS (SELECT FROM pg_constraint WHERE conrelid='"Scripts"'::regclass
                           AND conname='Scripts_Kind_check') THEN
                    ALTER TABLE "Scripts" DROP CONSTRAINT "Scripts_Kind_check",
                        ADD CONSTRAINT "ScriptsKind" CHECK ("Kind" IN ('js','ai','tool'));
                END IF;
            END $upgrade$;
            CREATE INDEX IF NOT EXISTS "ScriptsByOwner" ON "Scripts" ("OwnerId","Enabled");
            CREATE TABLE IF NOT EXISTS "ScriptChanges" (
                "Id" bigint PRIMARY KEY,
                "ScriptId" bigint NOT NULL REFERENCES "Scripts"("Id") ON DELETE CASCADE,
                "Revision" bigint NOT NULL,
                "Patch" text NOT NULL,
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "ChangesByScript" ON "ScriptChanges" ("ScriptId");
            CREATE TABLE IF NOT EXISTS "Devices" (
                "Id" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                "OwnerId" bigint NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
                "TokenHash" bytea NOT NULL UNIQUE,
                "Name" varchar(80) NOT NULL,
                "Paired" boolean NOT NULL DEFAULT false,
                "Expires" timestamptz NOT NULL DEFAULT (now() + interval '5 minutes'),
                "CreateDate" timestamptz NOT NULL DEFAULT now(),
                "CreateUserId" bigint NOT NULL,
                "UpdateDate" timestamptz NOT NULL DEFAULT now(),
                "UpdateUserId" bigint NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "DevicesByOwner" ON "Devices" ("OwnerId");
            """);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed record ResultsPage<T>(IReadOnlyList<T> Items, int Current, int TotalPages)
{
    public static ResultsPage<T> Slice(IEnumerable<T> source, int p, int size = 15)
    {
        var items = source.ToList();
        var pages = Math.Max(1, (items.Count + size - 1) / size);
        var page = Math.Clamp(p, 1, pages);
        return new(items.Skip((page - 1) * size).Take(size).ToArray(), page, pages);
    }
}
