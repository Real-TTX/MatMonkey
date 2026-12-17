using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatMonkey.Web;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using MatPlatform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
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
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AiProfiles.UseRelayAsync(sp, user, ct));
            await AiProfiles.UseRelayAsync(sp, admin, ct);
            var retained = Assert.Single(await AiProfiles.AllAsync(sp, admin, ct));
            Assert.Equal(imported.Id, retained.Id);
            Assert.False(retained.Active);
            Assert.Equal("mock-relay-key", (await AiProfiles.ActiveAsync(sp, user, ct)).Key);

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
            app.Configuration["Ai:MonthlyTokens"] = "1000000";
            await CheckBrowserToolsAsync(sp, db, admin, user, api, ct);
            await CheckWebToolsAsync(sp, db, admin, user, api, ct);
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

    private static async Task CheckBrowserToolsAsync(IServiceProvider sp, NpgsqlDataSource db, ClaimsPrincipal admin,
        ClaimsPrincipal user, FakeProvider api, CancellationToken ct)
    {
        const string origin = "https://example.org";
        const string answer = """{"text":"Inserat","tool":""" + ToolTests.Listing + "}";
        var http = new DefaultHttpContext { RequestServices = sp, User = user };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("monkey.example.org");
        async Task<JsonNode> Call(ExtensionApi.ActionRequest input, bool preview = false)
        {
            var output = await ExtensionApi.DispatchAsync(input, http, preview);
            var response = Assert.IsAssignableFrom<IValueHttpResult>(output);
            return JsonSerializer.SerializeToNode(response.Value, JsonSerializerOptions.Web)!;
        }

        var once = new ExtensionApi.ActionRequest("once", "Fülle das Inserat aus.", origin, "privat", false, null);
        api.Answers.Enqueue(answer);
        var one = await Call(once);
        Assert.Equal("Inserat", one["tool"]!["name"]!.ToString());
        Assert.Null(one["editUrl"]);
        Assert.Empty((await Scripts.ListAsync(db, user, null, null, null, 1, ct)).Items);
        var create = once with { Action = "create" };
        api.Answers.Enqueue(answer);
        var created = await Call(create);
        var draft = Assert.Single((await Scripts.ListAsync(db, user, null, "tool", null, 1, ct)).Items);
        Assert.False(draft.Enabled);
        Assert.Equal($"https://monkey.example.org/Scripts/Edit?id={draft.Id}", created["editUrl"]!.ToString());
        var entry = Assert.Single((await AiJournal.ListAsync(sp, user, null, "create", null, 1, ct)).Items);
        Assert.True(entry.CanUndo);
        await AiJournal.UndoAsync(sp, user, entry.Id, ct);
        Assert.Null(await Scripts.GetAsync(db, user, draft.Id, ct));

        var id = await Scripts.SaveAsync(db, user, new Script
        {
            Origin = origin, Kind = "tool", Code = ToolTests.Listing, Enabled = true, Name = "Inserat"
        }, ct);
        var assist = new ExtensionApi.ActionRequest("assist", "Farbe?", origin, "privat", true, id, 1,
            new() { ["title"] = "Gitarre" }, [ToolTests.Photo]);
        var count = api.Calls;
        http.User = admin;
        Assert.NotNull((await Call(assist))["error"]);
        http.User = user;
        Assert.NotNull((await Call(assist with { Origin = "https://other.invalid" }))["error"]);
        Assert.NotNull((await Call(assist with { Revision = 2 }))["error"]);
        Assert.NotNull((await Call(assist with { Revision = null }))["error"]);
        await Assert.ThrowsAsync<AiException>(() => Call(assist with { Consent = false }));
        var preview = (await Call(assist, true))["prompt"]!.ToString();
        Assert.Contains("Gitarre", preview);
        Assert.DoesNotContain("privat", preview);
        Assert.DoesNotContain(ToolTests.Photo, preview);
        Assert.Equal(count, api.Calls);
        api.Answers.Enqueue("""{"text":"Schätzung","values":{"price":120}}""");
        var proposal = await Call(assist);
        Assert.Equal("120", proposal["values"]!["price"]!.ToString());
        Assert.Equal(count + 1, api.Calls);
        Assert.Contains("image_url", api.LastPrompt);
        var log = Assert.Single((await AiJournal.ListAsync(sp, user, null, "assist", null, 1, ct)).Items);
        Assert.DoesNotContain(ToolTests.Photo, JsonSerializer.Serialize(log));
    }

    private static async Task CheckWebToolsAsync(IServiceProvider sp, NpgsqlDataSource db, ClaimsPrincipal admin,
        ClaimsPrincipal user, FakeProvider api, CancellationToken ct)
    {
        const string answer = """{"text":"Anzeigenentwurf","tool":""" + ToolTests.Listing + "}";
        var source = new Script
        {
            Name = "Template Manager", Kind = "ai", Code = "Erstelle einen Dialog zum Erfassen von Anzeigen.",
            Origin = "https://markt.example:8443", Path = "/neu/", Trigger = "load", Enabled = true, AllowContext = true
        };
        var id = await Scripts.SaveAsync(db, user, source, ct);
        Assert.Null(await ToolBuilder.FromActionAsync(db, admin, id, ct));
        var input = await ToolBuilder.FromActionAsync(db, user, id, ct);
        Assert.NotNull(input);
        Assert.Equal(source.Code, input.Instruction);

        var calls = api.Calls;
        var preview = await ToolBuilder.PreviewAsync(sp, user, input, ct);
        Assert.Contains(source.Code, preview);
        Assert.DoesNotContain(source.Origin, preview);
        Assert.DoesNotContain(source.Path, preview);
        Assert.DoesNotContain(source.Name, preview);
        Assert.Equal(calls, api.Calls);
        api.Answers.Enqueue(answer);
        var draftId = await ToolBuilder.CreateAsync(sp, user, input, ct);
        Assert.Equal(preview, api.LastPrompt);
        Assert.Equal(calls + 1, api.Calls);
        Assert.NotEqual(id, draftId);
        Assert.Null(await ToolBuilder.FromActionAsync(db, user, draftId, ct));
        var draft = await Scripts.GetAsync(db, user, draftId, ct);
        Assert.NotNull(draft);
        Assert.Equal("tool", draft.Kind);
        Assert.Equal("manual", draft.Trigger);
        Assert.False(draft.Enabled);
        Assert.False(draft.AllowContext);
        Assert.Equal(source.Origin, draft.Origin);
        Assert.Equal(source.Path, draft.Path);
        Assert.Equal(source.Name, draft.Name);
        Assert.Equal(draft.Name, ToolPlan.Parse(draft.Code).Name);
        Assert.DoesNotContain(await Scripts.SyncAsync(db, user, ct), item => item.Id == draftId);
        var entry = Assert.Single((await AiJournal.ListAsync(sp, user, null, "create", null, 1, ct)).Items, item => item.CanUndo);
        await AiJournal.UndoAsync(sp, user, entry.Id, ct);
        Assert.Null(await Scripts.GetAsync(db, user, draftId, ct));
        Assert.True(await Scripts.GetAsync(db, user, id, ct) is { Revision: 1, Enabled: true, Kind: "ai" });

        var fresh = new ToolDescription { Origin = "https://other.example", Instruction = "Erstelle einen Entwurf." };
        api.Answers.Enqueue(answer);
        var freshId = await ToolBuilder.CreateAsync(sp, user, fresh, ct);
        Assert.True(await Scripts.GetAsync(db, user, freshId, ct) is { Name: "Inserat", Path: "/", Enabled: false });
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
        public Queue<string> Answers { get; } = new();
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
                    LastPrompt = doc!["messages"]![0]!["content"] + "\n\n" + doc["messages"]![1]!["content"];
                    if (!Answers.TryDequeue(out var content))
                    {
                        Assert.Equal(16000, (int)doc!["max_completion_tokens"]!);
                        content = """{"effect":"hide","selector":".sidebar","text":"Hide sidebar"}""";
                    }
                    var message = new { content };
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
