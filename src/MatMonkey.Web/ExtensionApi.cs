using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

namespace MatMonkey.Web;

internal static class ExtensionApi
{
    internal sealed record PairRequest(string? Code, string? Name);
    internal sealed record ActionRequest(string? Action, string? Instruction, string? Origin, string? Context,
        bool Consent, long? ScriptId, long? Revision = null, Dictionary<string, string>? Values = null, string[]? Images = null,
        string? Format = null);

    public static void AddDeviceLimits(this IServiceCollection services)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        services.AddRateLimiter(options =>
        {
            foreach (var (name, limit) in new[] { ("pair", 12), ("sync", 300), ("ai", 30) })
            {
                options.AddPolicy("device-" + name, http =>
                {
                    var input = $"{DateTime.UtcNow:yyyyMMdd}/{http.Connection.RemoteIpAddress}";
                    var key = Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(input)));
                    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1)
                    });
                });
            }
        });
    }

    public static void MapDeviceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/extension").AllowAnonymous();
        api.MapPost("/pair", async (PairRequest request, NpgsqlDataSource db, CancellationToken ct) =>
        {
            var token = await Devices.PairAsync(db, request.Code, request.Name, ct);
            return token is null ? Error(401, "Code ungültig oder abgelaufen. Fordere einen neuen Code an.") : Results.Ok(new { token });
        }).RequireRateLimiting("device-pair");

        var paired = api.MapGroup("").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            try
            {
                http.User = await Devices.AuthenticateAsync(http.RequestServices.GetRequiredService<NpgsqlDataSource>(),
                    http.Request.Headers.Authorization.ToString(), http.RequestAborted);
                return await next(context);
            }
            catch (UnauthorizedAccessException)
            {
                return Error(401, "Der Browser ist nicht mehr verbunden.");
            }
            catch (AiException ex) { return Error(ex.StatusCode, ex.Message); }
            catch (ArgumentException ex) { return Error(400, ex.Message); }
        });
        paired.MapGet("/scripts", async (NpgsqlDataSource db, HttpContext http, CancellationToken ct) =>
        {
            // Older clients reject the entire list when they encounter an unknown script kind.
            var tools = http.Request.Headers["X-MatMonkey-Tools"] == "1";
            var scripts = await Scripts.SyncAsync(db, http.User, ct);
            return Results.Ok(scripts.Where(s => tools || s.Kind != "tool").Select(s =>
                new { s.Id, s.Revision, s.Name, s.Origin, s.Path, s.Trigger, s.Kind, s.Code, s.AllowContext }));
        }).RequireRateLimiting("device-sync");

        paired.MapPost("/disconnect", async (HttpContext http, NpgsqlDataSource db, CancellationToken ct) =>
        {
            await Devices.RevokeAsync(db, http.User, long.Parse(http.User.FindFirstValue("DeviceId")!), ct);
            return Results.Ok(new { disconnected = true });
        }).RequireRateLimiting("device-sync");
        paired.MapPost("/preview", (ActionRequest input, HttpContext http) => DispatchAsync(input, http, true))
            .RequireRateLimiting("device-ai");
        paired.MapPost("/run", (ActionRequest input, HttpContext http) => DispatchAsync(input, http, false))
            .RequireRateLimiting("device-ai");
    }

    private static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);

    internal static async Task<IResult> DispatchAsync(ActionRequest input, HttpContext http, bool preview)
    {
        var ct = http.RequestAborted;
        var db = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
        var origin = Scripts.ValidateOrigin(input.Origin);
        var instruction = input.Instruction ?? "";
        var action = input.Action;
        bool consent = input.Consent;
        ToolInput? tool = null;
        UserScriptInput? userScript = null;
        if (action == "assist" && input.ScriptId == null)
            return Error(400, "Wähle eine gespeicherte Erweiterung für die KI-Vorschläge.");
        if (action is not ("assist" or "userscript-ai") && (input.Values?.Count > 0 || input.Images?.Length > 0))
            return Error(400, "Diese Aktion unterstützt keine Feldwerte oder Bilder.");
        if (action == "userscript-edit")
        {
            if (!consent || input.ScriptId is not long editId)
                return Error(403, "Gib den gespeicherten Quelltext für die Bearbeitung frei.");
            var source = await Scripts.GetAsync(db, http.User, editId, ct);
            if (source is not { Enabled: true, Kind: "js" } || source.Origin != origin)
                return Error(403, "Dieses Skript ist für die Website nicht freigegeben.");
            if (source.Revision != input.Revision)
                return Error(409, "Das Skript hat sich geändert. Bitte synchronisiere deine Skripte.");
            userScript = UserScriptInput.Edit(source);
        }
        else if (action == "userscript-ai")
        {
            if (!consent || input.ScriptId is not long scriptId)
                return Error(403, "Die Freigabe für diese KI-Anfrage fehlt.");
            if (!string.IsNullOrEmpty(input.Context) || input.Values != null || input.Format is not ("text" or "json"))
                return Error(400, "Sende nur den Auftrag, ausgewählte Bilder und das Antwortformat text oder json.");
            var script = await Scripts.GetAsync(db, http.User, scriptId, ct);
            if (script is not { Enabled: true, Kind: "js" } || script.Origin != origin ||
                !UserScriptPrompt.Grant().IsMatch(script.Code))
                return Error(403, "Das Skript hat auf dieser Website keine KI-Freigabe.");
            if (input.Revision != script.Revision)
                return Error(409, "Das Skript hat sich geändert. Bitte synchronisiere deine Skripte.");
            userScript = UserScriptInput.Call(input.Format, input.Images);
        }
        else if (action == "userscript")
        {
            if (input.ScriptId != null || input.Revision != null)
                return Error(400, "Ein neuer Skriptentwurf kann keine bestehende Aktion ausführen.");
            userScript = UserScriptInput.Create(origin);
        }
        else if (input.ScriptId is long id)
        {
            var script = await Scripts.GetAsync(db, http.User, id, ct);
            if (script is not { Enabled: true } || script.Origin != origin || script.Kind != (action == "assist" ? "tool" : "ai"))
                return Error(403, "Diese Aktion ist für die Website nicht freigegeben.");
            if ((input.Revision.HasValue || action == "assist") && input.Revision != script.Revision)
                return Error(409, "Die Aktion hat sich geändert. Bitte synchronisiere deine Skripte.");
            if (action == "assist")
            {
                tool = ToolInput.Prepare(ToolPlan.Parse(script.Code), input.Values, input.Images, consent);
            }
            else
            {
                instruction = script.Code;
                consent &= script.AllowContext;
                action = "text";
            }
        }
        var maxLength = action switch { "userscript-ai" => 12000, "userscript" or "userscript-edit" or "create" or "once" => 6000, _ => 2000 };
        if (instruction.Length > maxLength || (action != "assist" && string.IsNullOrWhiteSpace(instruction)) ||
            input.Context?.Length > 12000 || action is not ("script" or "text" or "create" or "once" or "assist" or "userscript" or "userscript-ai" or "userscript-edit"))
            return Error(400, "Prüfe die Aktion, die Anweisung und die Länge der Auswahl.");
        var context = consent && tool == null && action != "userscript-ai" ? input.Context : null;
        if (preview)
        {
            var prepared = await AiService.PrepareAsync(http.RequestServices, http.User, action, instruction, context, consent, ct, tool, userScript);
            return Results.Ok(new { prompt = prepared.FullText });
        }

        async Task<object> ExecuteAsync()
        {
            if (action == "userscript-edit")
            {
                var edit = await ScriptEdits.RequestAsync(http.RequestServices, http.User, userScript!, instruction, context, consent, ct);
                return new { edit.Text, editUrl = $"{http.Request.Scheme}://{http.Request.Host}/Scripts/Review?id={edit.RunId}" };
            }
            var result = await AiService.RunAsync(http.RequestServices, http.User, action, instruction, context, consent, ct, tool, userScript);
            if (action is "text" or "userscript-ai") return new { result.Text };
            if (action == "once") return new { result.Text, result.Tool };
            if (action == "assist") return new { result.Text, result.Values };
            var draft = action switch
            {
                "userscript" => await Scripts.UserScriptDraftAsync(db, http.User, origin, result, ct),
                "create" => await Scripts.ToolDraftAsync(db, http.User, origin, "/", result.Tool!, result.RunId, ct),
                _ => await Scripts.DraftAsync(db, http.User, origin, result.Effect, result.Selector, result.RunId, ct)
            };
            var editUrl = $"{http.Request.Scheme}://{http.Request.Host}/Scripts/Edit?id={draft}";
            if (action == "create") return new { result.Text, result.Tool, editUrl };
            return new { result.Text, editUrl };
        }

        if (!http.Request.Headers.Accept.Contains("application/x-ndjson"))
            return Results.Ok(await ExecuteAsync());

        // The MV3 worker needs response headers promptly, even if a reasoning model takes minutes.
        http.Response.ContentType = "application/x-ndjson";
        http.Response.Headers["X-Accel-Buffering"] = "no";
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(12));
        var run = ExecuteAsync();
        object response;
        try
        {
            while (!run.IsCompleted)
            {
                await http.Response.WriteAsync("\n", ct);
                await http.Response.Body.FlushAsync(ct);
                await Task.WhenAny(run, timer.WaitForNextTickAsync(ct).AsTask());
            }
            response = await run;
        }
        catch (AiException ex) { response = new { error = ex.Message }; }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            response = new { error = "Die Aktion konnte nicht abgeschlossen werden." };
        }
        await http.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(response, System.Text.Json.JsonSerializerOptions.Web) + "\n", ct);
        return Results.Empty;
    }
}
