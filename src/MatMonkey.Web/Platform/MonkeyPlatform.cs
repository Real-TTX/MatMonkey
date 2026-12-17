using System.Net;
using MatPlatform;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace MatMonkey.Web.Platform;

public static class MonkeyPlatform
{
    public static void AddMonkeyPlatform(this IHostApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var settings = builder.AddMatPlatform<PlatformStatus>(Describe, options =>
        {
            options.DataDirectory = config["DataPath"] ?? "App_Data";
            options.ConnectionsAccess = http => Task.FromResult(Accounts.IsAdmin(http.User));
            options.UiLanguage = _ => "de";
        });
        var services = builder.Services;
        services.AddSingleton<MatAiBinding>();
        services.Replace(ServiceDescriptor.Singleton(sp => sp.GetRequiredService<MatAiBinding>()
            .Resolve(sp.GetRequiredService<MatBindingStore>())));
        var mail = MatSmtpSettings.From(config);
        var tls = config[MatSmtpSettings.TlsVariable]?.Trim();
        if (mail.IsConfigured && !string.IsNullOrEmpty(tls) && !mail.TlsName.Equals(tls, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("MATSMTP_TLS muss none, starttls oder tls sein.");
        services.AddSingleton(mail);
        services.AddSingleton<LoginGuard>();
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 250_000);
        services.AddSingleton<IPasswordHasher<string>, PasswordHasher<string>>();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            foreach (var address in (config["TrustedProxies"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                options.KnownProxies.Add(IPAddress.Parse(address));
        });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "MatMonkey.Session";
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.HttpOnly = true;
                options.LoginPath = "/Account/Login";
                options.AccessDeniedPath = "/Account/Denied";
                options.SlidingExpiration = false;
                options.ExpireTimeSpan = Sessions.Lifetime;
                options.Events.OnValidatePrincipal = Sessions.ValidateAsync;
            })
            .AddMatIdentitySignIn<IdentityAdapter>(settings, options =>
            {
                options.AccessDeniedPath = "/Account/Denied";
                options.TrustForwardedProto = false; // UseForwardedHeaders validates the proxy.
                options.Scopes.Remove("offline_access");
            });
    }

    public static async Task InitializeMonkeyPlatformAsync(this WebApplication app)
    {
        var db = app.Services.GetRequiredService<NpgsqlDataSource>();
        await AccountStore.InitializeAsync(db);

        app.MapMatPlatform();
        app.MapGet("/health", async (NpgsqlDataSource source, CancellationToken ct) =>
            await PlatformStatus.ReadyAsync(source, ct) ? Results.Ok() : Results.StatusCode(503))
            .AllowAnonymous().RequireRateLimiting(MatPlatformEndpoints.AnonymousRateLimit);
        app.MapGet("/login", (HttpContext http) => Results.LocalRedirect("/Account/Login" + http.Request.QueryString))
            .AllowAnonymous();
    }

    public static void Describe(MatPlatformBuilder app)
    {
        app.App("matmonkey", "MatMonkey", app.T("Browserskripte verwalten und mit KI erstellen",
                "Manage browser scripts and build them with AI"), AppVersion.Current, "/logo.svg", "#bd4619")
            .Role("admin", app.T("Administration", "Administrator"))
            .Role("member", app.T("Mitglied", "Member"))
            .Consumes(MatCapabilities.IdentityOidc, optional: true)
            .Consumes(MatCapabilities.MailSmtp, optional: true, parameters: new Dictionary<string, string> { ["sender"] = "matmonkey" })
            .Consumes(MatCapabilities.AiOpenAi, optional: true, label: app.T("KI über MatAi", "AI through MatAi"))
            .Launcher("matmonkey", "MatMonkey", "/logo.svg", "/")
            .QuickAction("matmonkey", app.T("Skript erstellen", "Create script"), "plus", "/Scripts/Edit")
            .Tile("identity", "MatIdentity", "bool", "key")
            .Tile("smtp", "MatSMTP", "bool", "mail")
            .LinkAction("scripts", app.T("Skripte öffnen", "Open scripts"), "code", "/")
            .LinkAction("devices", app.T("Geräte verwalten", "Manage devices"), "plug", "/Devices")
            .Page("overview", app.T("Übersicht", "Overview"), "code", MatSection.Tiles("identity", "smtp"),
                MatSection.Actions("scripts", "devices"));
    }
}

internal sealed class PlatformStatus(NpgsqlDataSource db, MatPlatformSettings identity, MatSmtpSettings mail)
    : IMatPlatformState, IMatPlatformHealth
{
    public Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        if (call.Http.Items[MatApiAccess.CallerKey] is not string)
            throw new UnauthorizedAccessException();

        IReadOnlyDictionary<string, MatStateValue> state = new Dictionary<string, MatStateValue>
        {
            ["identity"] = new(identity.IdentityEnabled),
            ["smtp"] = new(mail.IsConfigured)
        };
        return Task.FromResult(state);
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
        => [new MatHealthCheck("database", await ReadyAsync(db, ct) ? "ok" : "down")];

    internal static async Task<bool> ReadyAsync(NpgsqlDataSource db, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(900));
        try
        {
            await using var command = db.CreateCommand("SELECT 1");
            return await command.ExecuteScalarAsync(deadline.Token) is 1;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
