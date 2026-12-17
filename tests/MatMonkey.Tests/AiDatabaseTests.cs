using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using MatPlatform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatMonkey.Tests;

public sealed class AiDatabaseTests
{
    private sealed class DatabaseFactAttribute : FactAttribute
    {
        public DatabaseFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE")))
                Skip = "Set MATMONKEY_TEST_DATABASE to run PostgreSQL tests.";
        }
    }

    private static ClaimsPrincipal User(long id, string role) => new(new ClaimsIdentity([
        new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)], "test"));

    [DatabaseFact]
    public async Task IsolatedRunsCredentialsAndRotatingDeviceLogin()
    {
        var connectionString = Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE");
        var schema = "ai_" + Guid.NewGuid().ToString("N");
        await using var control = NpgsqlDataSource.Create(connectionString!);
        await ExecuteAsync(control, $"CREATE SCHEMA {schema}");
        var temp = Directory.CreateTempSubdirectory("matmonkey-ai-");
        try
        {
            var options = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
            await using var db = NpgsqlDataSource.Create(options.ConnectionString);
            var api = new FakeProvider();
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration["DataPath"] = temp.FullName;
            builder.Configuration["Ai:ApiKey"] = "mock-single-key";
            builder.Configuration["MATAI_URL"] = "http://matai:2310/v1";
            builder.Configuration["MATAI_KEY"] = "mock-relay-key";
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddSingleton(db);
            builder.Services.AddSingleton(new MatPlatformOptions(_ => { }));
            builder.Services.AddSingleton<MatBindingStore>();
            builder.Services.AddSingleton<MatBindings>();
            builder.Services.AddMonkeyAi();
            builder.Services.AddHttpClient(AiSetup.Client).ConfigurePrimaryHttpMessageHandler(() => api);
            await using var app = builder.Build();
            var sp = app.Services;
            var ct = CancellationToken.None;
            var admin = User(1, "Admin");
            var user = User(2, "Member");
            await ExecuteAsync(db, """
                CREATE TABLE "Users" ("Id" bigint PRIMARY KEY);
                INSERT INTO "Users" VALUES (1),(2);
                """);
            await Library.InitializeAsync(db);
            await app.InitializeMonkeyAiAsync();

            // First read imports the old key once. Editing the endpoint must never forward that key.
            var imported = Assert.Single(await AiProfiles.AllAsync(sp, admin, ct));
            Assert.True(imported.Active);
            Assert.Equal("mock-single-key", (await AiProfiles.ActiveAsync(sp, user, ct)).Key);
            await Assert.ThrowsAsync<AiException>(() => AiProfiles.SaveAsync(sp, admin, imported.Id, "Same", "Eigener Server",
                "https://other.invalid", "new", null, true, ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AiProfiles.AllAsync(sp, user, ct));

            var id = await AiProfiles.SaveAsync(sp, admin, 0, "Test", "Mistral", AiProfiles.Templates["Mistral"].Address,
                "test-model", "mock-direct-key", true, ct);
            var all = await AiProfiles.AllAsync(sp, admin, ct);
            Assert.Equal(id, Assert.Single(all, p => p.Active).Id);
            Assert.DoesNotContain("mock-direct-key", JsonSerializer.Serialize(all));
            Assert.DoesNotContain("mock-direct-key", string.Concat(Directory.GetFiles(Path.Combine(temp.FullName, "vault")).Select(File.ReadAllText)));
            var models = await AiProfiles.ModelsAsync(sp, admin, id, "Mistral", null, null, ct);
            Assert.Equal("test-model", Assert.Single(models).Id);

            await AiStore.SetInstructionAsync(sp, admin, "Be precise", ct);
            var preview = await AiService.PreviewAsync(sp, user, "script", "Hide sidebar", "private context", false, ct);
            var plan = await AiService.RunAsync(sp, user, "script", "Hide sidebar", "private context", false, ct);
            Assert.Equal(preview, api.LastPrompt);
            Assert.DoesNotContain("private context", api.LastPrompt);
            Assert.Equal(2, api.Calls);
            await Scripts.DraftAsync(db, user, "https://example.org", plan.Effect, plan.Selector, plan.RunId, ct);
            var entry = Assert.Single((await AiJournal.ListAsync(sp, user, "test", "script", "new", 1, ct)).Items);
            Assert.True(entry.CanUndo);
            Assert.Equal(91, entry.Tokens);
            Assert.Equal("Hide sidebar", entry.Result);
            Assert.Empty((await AiJournal.ListAsync(sp, admin, null, null, null, 1, ct)).Items);
            await Assert.ThrowsAsync<AiException>(() => AiJournal.UndoAsync(sp, admin, plan.RunId, ct));
            await AiJournal.UndoAsync(sp, user, plan.RunId, ct);
            Assert.Empty((await Scripts.ListAsync(db, user, null, null, null, 1, ct)).Items);

            app.Configuration["Ai:DailyTokens"] = "1000";
            var failed = await Assert.ThrowsAsync<AiException>(() => AiService.RunAsync(sp, user, "text", "Hello", null, false, ct));
            Assert.Equal(429, failed.StatusCode);
            Assert.Equal(2, api.Calls);
            app.Configuration["Ai:DailyTokens"] = "100000";
            app.Configuration["Ai:MonthlyTokens"] = "1000";
            failed = await Assert.ThrowsAsync<AiException>(() => AiService.RunAsync(sp, user, "text", "Hello", null, false, ct));
            Assert.Equal(429, failed.StatusCode);
            Assert.Equal(2, api.Calls);
            await AiProfiles.DeleteAsync(sp, admin, id, ct);
            Assert.Equal(imported.Id, (await AiProfiles.ActiveAsync(sp, user, ct)).Profile.Id);
            await AiProfiles.DeleteAsync(sp, admin, imported.Id, ct);
            Assert.Equal("mock-relay-key", (await AiProfiles.ActiveAsync(sp, user, ct)).Key);

            var chat = await AiProfiles.SaveAsync(sp, admin, 0, "Chat", "ChatGPT", null, "test", null, true, ct);
            Assert.Equal("CODE-123", await ChatGptAccount.SignInAsync(sp, admin, chat, true, ct));
            var vault = sp.GetRequiredService<AiVault>();
            var current = await AiProfiles.GetAsync(sp, admin, chat, ct);
            var session = vault.Session(current);
            session.Pending = session.Pending! with { NextPoll = DateTimeOffset.MinValue };
            Assert.Null(await ChatGptAccount.SignInAsync(sp, admin, chat, false, ct));
            var results = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => AiProfiles.ModelsAsync(sp, admin, chat, "ChatGPT", null, null, ct)));
            Assert.All(results, result => Assert.Equal("chat-model", Assert.Single(result).Id));
            Assert.Equal(1, api.Refreshes);
            Assert.Contains("rotated-token", await vault.ReadAsync(current, ct));
            await ChatGptAccount.DisconnectAsync(sp, admin, chat, ct);
            Assert.False(vault.Exists(current));
        }
        finally
        {
            await ExecuteAsync(control, $"DROP SCHEMA {schema} CASCADE");
            temp.Delete(recursive: true);
        }
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class FakeProvider : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? LastPrompt { get; private set; }
        public int Refreshes { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var token = request.Headers.Authorization?.Parameter;
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/v1/models":
                    Assert.Equal("mock-direct-key", token);
                    return Json(new { data = new[] { new { id = "test-model" } } });
                case "/v1/chat/completions":
                    Assert.Equal("mock-direct-key", token);
                    var doc = await request.Content!.ReadFromJsonAsync<JsonObject>(cancellationToken);
                    if (++Calls == 1) return Json(new { error = "max_tokens unsupported" }, HttpStatusCode.BadRequest);
                    Assert.Equal(16000, (int)doc!["max_completion_tokens"]!);
                    LastPrompt = doc["messages"]![0]!["content"] + "\n\n" + doc["messages"]![1]!["content"];
                    var message = new { content = """{"effect":"hide","selector":".sidebar","text":"Hide sidebar"}""" };
                    return Json(new { choices = new[] { new { message } }, usage = new { total_tokens = 91 } });
                case "/api/accounts/deviceauth/usercode":
                    return Json(new { device_auth_id = "private", user_code = "CODE-123", interval = 3 });
                case "/api/accounts/deviceauth/token":
                    return Json(new { authorization_code = "mock-code", code_verifier = "verifier" });
                case "/oauth/token":
                    var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    if (body.Contains("grant_type=authorization_code"))
                        return Json(new { access_token = "one", refresh_token = "initial-token", expires_in = 1 });
                    Assert.Contains("refresh_token=initial-token", body);
                    Refreshes++;
                    return Json(new { access_token = "two", refresh_token = "rotated-token", expires_in = 3600 });
                case "/backend-api/codex/models":
                    Assert.Equal("two", token);
                    return Json(new { models = new[] { new { slug = "chat-model" } } });
                default:
                    throw new InvalidOperationException("Unexpected fake provider request.");
            }
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code) { Content = JsonContent.Create(value) };
    }
}
