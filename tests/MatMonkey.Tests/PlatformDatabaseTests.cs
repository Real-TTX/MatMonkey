using System.Security.Claims;
using MatMonkey.Web.Business;
using MatMonkey.Web.Pages.Account;
using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatMonkey.Tests;

public sealed class PlatformDatabaseTests
{
    private sealed class DatabaseFactAttribute : FactAttribute
    {
        public DatabaseFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE")))
                Skip = "Set MATMONKEY_TEST_DATABASE to run PostgreSQL tests.";
        }
    }

    [DatabaseFact]
    public async Task SetupIsAtomicAndIdentitySessionsCanBeRevoked()
    {
        var connectionString = Environment.GetEnvironmentVariable("MATMONKEY_TEST_DATABASE");
        var schema = "platform_" + Guid.NewGuid().ToString("N");
        await using var control = NpgsqlDataSource.Create(connectionString!);
        await ExecuteAsync(control, $"CREATE SCHEMA {schema}");
        try
        {
            var options = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
            await using var db = NpgsqlDataSource.Create(options.ConnectionString);
            var log = new SetupLog();
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders().AddProvider(log);
            builder.Configuration["DataPath"] = "";
            builder.Configuration["MATIDENTITY_AUTHORITY"] = "https://id.example.invalid";
            builder.Configuration["MATIDENTITY_CLIENT_SECRET"] = Guid.NewGuid().ToString();
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRazorPages();
            builder.Services.AddSingleton(db);
            builder.AddMonkeyPlatform();
            await using var app = builder.Build();
            await app.InitializeMonkeyPlatformAsync();
            await Library.InitializeAsync(db);
            Assert.NotEmpty(log.Code);

            var password = Guid.NewGuid().ToString();
            async Task<IActionResult> Setup()
            {
                await using var scope = app.Services.CreateAsyncScope();
                var setup = new SetupModel { Name = "admin", PageContext = new PageContext { HttpContext = Http(scope) } };
                return await setup.OnPostAsync(log.Code, password);
            }
            var results = await Task.WhenAll(Setup(), Setup());
            Assert.Single(results.OfType<LocalRedirectResult>());
            Assert.Single(results.OfType<PageResult>());

            await using var signIn = app.Services.CreateAsyncScope();
            var http = Http(signIn);
            var person = new MatIdentityPerson("new-member", null, "Test", "test", "member", "id-token", new ClaimsPrincipal())
                { SessionId = "test-session" };
            Assert.Equal("/", await MatIdentitySignIn.CompleteSignInAsync(http, person, "//example.invalid"));
            var cookie = http.Response.Headers.SetCookie.Single(value => value!.StartsWith("MatMonkey.Session="))!.Split(';')[0];
            Assert.DoesNotContain("id-token", cookie);

            async Task<AuthenticateResult> Authenticate()
            {
                await using var scope = app.Services.CreateAsyncScope();
                var next = Http(scope);
                next.Request.Headers.Cookie = cookie;
                return await next.AuthenticateAsync();
            }
            var loggedIn = await Authenticate();
            Assert.True(loggedIn.Succeeded);
            Assert.True(loggedIn.Principal!.IsInRole("Member"));
            Assert.False(loggedIn.Principal.IsInRole("Admin"));

            var sessions = signIn.ServiceProvider.GetRequiredService<IMatIdentitySessions>();
            await sessions.EndSessionsAsync(null, "unrelated-session", CancellationToken.None);
            Assert.True((await Authenticate()).Succeeded);
            await sessions.EndSessionsAsync(null, "test-session", CancellationToken.None);
            Assert.False((await Authenticate()).Succeeded);

            // A matching user name alone must never grant the local administrator's session.
            await using var collision = app.Services.CreateAsyncScope();
            var attempt = Http(collision);
            var match = person with { Subject = "unlinked", PreferredUserName = "admin" };
            Assert.Contains("link=1", await MatIdentitySignIn.CompleteSignInAsync(attempt, match));
            Assert.DoesNotContain("MatMonkey.Session=", attempt.Response.Headers.SetCookie.ToString());
        }
        finally
        {
            await ExecuteAsync(control, $"DROP SCHEMA {schema} CASCADE");
        }
    }

    private static DefaultHttpContext Http(AsyncServiceScope scope) => new() { RequestServices = scope.ServiceProvider };

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class SetupLog : ILoggerProvider, ILogger
    {
        public string Code { get; private set; } = "";
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            const string prefix = "MatMonkey setup code: ";
            var message = formatter(state, exception);
            if (message.StartsWith(prefix, StringComparison.Ordinal))
                Code = message[prefix.Length..];
        }
    }
}
