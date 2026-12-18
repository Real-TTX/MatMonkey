using System.Security.Claims;
using MatMonkey.Web.Business;
using Npgsql;

namespace MatMonkey.Tests;

public sealed class LibraryTests
{
    private static ClaimsPrincipal Member(long id) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "test"));

    [Theory]
    [InlineData("file:///C:/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://*.example.com")]
    [InlineData("https://user@example.com")]
    [InlineData("https://example.com/a/../")]
    [InlineData("https://example.com?token=secret")]
    [InlineData("https://example.com#fragment")]
    [InlineData("https://example.com\\evil")]
    [InlineData("https://")]
    public void OnlyExactWebOrigins(string input) =>
        Assert.Throws<ArgumentException>(() => Scripts.ValidateOrigin(input));

    [Theory]
    [InlineData("HTTPS://EXAMPLE.COM:443/", "https://example.com")]
    [InlineData("http://[::1]:8097", "http://[::1]:8097")]
    [InlineData("https://bücher.example", "https://xn--bcher-kva.example")]
    public void WebOriginsCanonicalized(string input, string expected) =>
        Assert.Equal(expected, Scripts.ValidateOrigin(input));

    [Theory]
    [InlineData("https://*.example", "/", "Name", "Auftrag")]
    [InlineData("https://example.org", "ohne-slash", "Name", "Auftrag")]
    [InlineData("https://example.org", "/?private", "Name", "Auftrag")]
    [InlineData("https://example.org", "/", "<script>", "Auftrag")]
    [InlineData("https://example.org", "/", "Name", " ")]
    public async Task InvalidToolDescriptionsStopBeforeProviderAccess(string origin, string path, string name, string instruction)
    {
        var input = new ToolDescription { Origin = origin, Path = path, Name = name, Instruction = instruction };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ToolBuilder.CreateAsync(null!, new(), input, default));
        await Assert.ThrowsAsync<ArgumentException>(() => ToolBuilder.CreateAsync(null!, Member(1), input, default));
    }

    [Fact]
    public void TemplatesArePrivateCopiesWithoutAutomaticActivation()
    {
        Assert.Throws<UnauthorizedAccessException>(() => Store.Copy(new(), "summary"));
        foreach (var template in Store.List(Member(1), null, null, null))
        {
            var script = Store.Copy(Member(1), template.Key)!;
            Assert.False(script.AllowContext);
            Assert.False(script.Enabled);
            Assert.Equal(template.Key == "kleinanzeigen-template-manager" ? "load" : "manual", script.Trigger);
            if (template.Key == "kleinanzeigen-template-manager")
            {
                Assert.Equal("js", script.Kind);
                Assert.Contains("// @grant MatMonkey.ai", script.Code);
                Assert.Contains("MatMonkey.ai(", script.Code);
            }
            if (template.Key is "kleinanzeigen" or "kleinanzeigen-template-manager")
                Assert.Equal("https://www.kleinanzeigen.de", script.Origin);
            else
            {
                Assert.Throws<ArgumentException>(() => Scripts.Validate(script));
                script.Origin = "https://example.org";
            }
            Scripts.Validate(script);
        }
    }

    private sealed class DatabaseFactAttribute : FactAttribute
    {
        public DatabaseFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE")))
                Skip = "Set MATMONKEY_TEST_DATABASE to run PostgreSQL tests.";
        }
    }

    [DatabaseFact]
    public async Task IsolationPairingAndConcurrentEdits()
    {
        var connectionString = Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE");
        var schema = "library_" + Guid.NewGuid().ToString("N");
        await using var control = NpgsqlDataSource.Create(connectionString!);
        await ExecuteAsync(control, $"CREATE SCHEMA {schema}");
        try
        {
            var options = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
            await using var db = NpgsqlDataSource.Create(options.ConnectionString);
            await ExecuteAsync(db, """
                CREATE TABLE "Users" ("Id" bigint PRIMARY KEY);
                INSERT INTO "Users" VALUES (1), (2);
                """);
            await Library.InitializeAsync(db);
            // An existing 0.1.8 database still has the two-kind check.
            await ExecuteAsync(db, """
                ALTER TABLE "Scripts" DROP CONSTRAINT "ScriptsKind",
                    ADD CONSTRAINT "Scripts_Kind_check" CHECK ("Kind" IN ('js', 'ai'));
                """);
            await Library.InitializeAsync(db);
            await Library.InitializeAsync(db);
            var user = Member(1);
            var other = Member(2);
            var ct = CancellationToken.None;
            var manager = Store.Copy(user, "kleinanzeigen")!;
            manager.Origin = "https://www.kleinanzeigen.de";
            manager.Id = await Scripts.SaveAsync(db, user, manager, ct);
            Assert.Equal("tool", (await Scripts.GetAsync(db, user, manager.Id, ct))!.Kind);
            manager.Trigger = "load";
            await Assert.ThrowsAsync<ArgumentException>(() => Scripts.SaveAsync(db, user, manager, ct));
            await Scripts.DeleteAsync(db, user, manager.Id, 1, ct);

            var code = await Devices.StartAsync(db, user, ct);
            var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Devices.PairAsync(db, code, $"Browser {i}", ct)));
            var token = Assert.Single(tokens, t => t != null);
            var device = await Devices.AuthenticateAsync(db, "Bearer " + token, ct);
            Assert.False(device.IsInRole("Admin"));
            var item = Store.Copy(user, "focus")!;
            item.Origin = "https://example.org";
            item.Id = await Scripts.SaveAsync(db, user, item, ct);
            Assert.Empty(await Scripts.SyncAsync(db, device, ct));
            Assert.Null(await Scripts.GetAsync(db, other, item.Id, ct));
            var saved = (await Scripts.GetAsync(db, user, item.Id, ct))!;
            saved.Enabled = true;
            await Scripts.SaveAsync(db, user, saved, ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Scripts.SaveAsync(db, user, saved, ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Scripts.DeleteAsync(db, other, saved.Id, 2, ct));
            Assert.Single(await Scripts.SyncAsync(db, device, ct));
            Assert.Empty(await Scripts.SyncAsync(db, other, ct));
            await Scripts.DeleteAsync(db, user, saved.Id, 2, ct);
            Assert.Empty(await Scripts.SyncAsync(db, device, ct));

            long deviceId = Assert.Single((await Devices.ListAsync(db, user, null, null, null, 1, ct)).Items).Id;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Devices.RevokeAsync(db, other, deviceId, ct));
            await Devices.RevokeAsync(db, user, deviceId, ct);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Devices.AuthenticateAsync(db, "Bearer " + token, ct));
        }
        finally
        {
            await ExecuteAsync(control, $"DROP SCHEMA {schema} CASCADE");
        }
    }

    private static async Task ExecuteAsync(NpgsqlDataSource db, string sql)
    {
        await using var command = db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
