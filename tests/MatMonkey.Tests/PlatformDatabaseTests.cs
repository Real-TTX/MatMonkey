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
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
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
            async Task<(IActionResult Result, string Name, bool SignedIn)> Setup(string name, string password)
            {
                await using var scope = app.Services.CreateAsyncScope();
                var context = Http(scope);
                var setup = new SetupModel { Name = name, PageContext = new PageContext { HttpContext = context } };
                var result = await setup.OnPostAsync(password);
                return (result, name, context.Response.Headers.SetCookie.ToString().Contains("MatMonkey.Session="));
            }

            var invalid = await Setup("invalid", "short");
            Assert.IsType<PageResult>(invalid.Result);
            Assert.False(invalid.SignedIn);
            var results = await Task.WhenAll(Setup("first", Guid.NewGuid().ToString()),
                Setup("second", Guid.NewGuid().ToString()));
            var winner = Assert.Single(results, item => item.Result is LocalRedirectResult);
            Assert.True(winner.SignedIn);
            Assert.False(Assert.Single(results, item => item.Result is PageResult).SignedIn);

            await using var check = db.CreateCommand("""SELECT "Name", "IsAdmin" FROM "Users" """);
            await using (var users = await check.ExecuteReaderAsync())
            {
                Assert.True(await users.ReadAsync());
                Assert.Equal(winner.Name, users.GetString(0));
                Assert.True(users.GetBoolean(1));
                Assert.False(await users.ReadAsync());
            }
            Assert.False((await Setup("late", Guid.NewGuid().ToString())).SignedIn);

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
            var match = person with { Subject = "unlinked", PreferredUserName = winner.Name };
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
}
