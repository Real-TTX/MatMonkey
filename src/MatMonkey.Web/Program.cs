using MatMonkey.Web;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using MatMonkey.Web.Platform;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var directory = Directory.CreateDirectory(builder.Configuration["DataPath"] ?? "App_Data");
builder.Services.AddDataProtection().SetApplicationName("MatMonkey")
    .PersistKeysToFileSystem(directory.CreateSubdirectory("keys"));
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(
    builder.Configuration.GetConnectionString("Database") ??
    "Host=/var/run/postgresql;Username=matmonkey;Database=matmonkey"));
builder.Services.AddHttpClient();
builder.Services.AddRazorPages(options => options.Conventions.AuthorizeFolder("/"));
builder.AddMonkeyPlatform();
builder.Services.AddMonkeyAi();
builder.Services.AddDeviceLimits();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 2 * 1024 * 1024);
var app = builder.Build();
if (args.Contains("bind-matai", StringComparer.Ordinal))
{
    try
    {
        await app.Services.GetRequiredService<MatAiBinding>().InstallAsync(await Console.In.ReadToEndAsync());
        Console.WriteLine("MatAi-Verbindung verschlüsselt gespeichert.");
    }
    catch (Exception)
    {
        Console.Error.WriteLine("MatAi-Verbindung konnte nicht gespeichert werden. Prüfe die Mattiverse-Werte und den Tresor.");
        Environment.ExitCode = 1;
    }
    return;
}
app.UseForwardedHeaders();
app.UseExceptionHandler(error => error.Run(async http =>
{
    http.Response.StatusCode = 500;
    if (http.Request.Path.StartsWithSegments("/api"))
        await http.Response.WriteAsJsonAsync(new { error = "Der Server konnte den Auftrag nicht abschließen." });
    else
        await http.Response.WriteAsync("MatMonkey konnte diese Seite nicht laden. Bitte versuche es erneut.");
}));
app.Use(async (http, next) =>
{
    http.Response.Headers.XContentTypeOptions = "nosniff";
    http.Response.Headers["Referrer-Policy"] = "no-referrer";
    http.Response.Headers.ContentSecurityPolicy = "default-src 'self'; base-uri 'none'; object-src 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-cache, no-store";
    http.Response.Headers.Pragma = "no-cache";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();

await app.InitializeMonkeyPlatformAsync();
await Library.InitializeAsync(app.Services.GetRequiredService<NpgsqlDataSource>());
await app.InitializeMonkeyAiAsync();
app.MapDeviceEndpoints();
// Published deployments serve the ZIP statically. Local dotnet run uses the build output.
var localArchive = Path.Combine(AppContext.BaseDirectory, "MatMonkey.zip");
if (File.Exists(localArchive))
    app.MapGet("/MatMonkey.zip", () => Results.File(localArchive, "application/zip", "MatMonkey.zip"));
app.MapRazorPages();
await app.RunAsync();
