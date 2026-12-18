using System.Security.Claims;
using MatMonkey.Web.Ai;
using Npgsql;

namespace MatMonkey.Web.Business;

public sealed class ToolDescription
{
    public string? Name { get; set; }
    public string? Origin { get; set; }
    public string? Path { get; set; } = "/";
    public string? Trigger { get; set; } = "load";
    public string? Instruction { get; set; }
}

internal static class ToolBuilder
{
    internal static async Task<ToolDescription?> FromActionAsync(NpgsqlDataSource db, ClaimsPrincipal user, long id,
        CancellationToken ct)
    {
        var source = await Scripts.GetAsync(db, user, id, ct);
        if (source is not { Kind: "ai" }) return null;
        return new ToolDescription
        {
            Name = source.Name, Origin = source.Origin, Path = source.Path, Instruction = source.Code
        };
    }

    // Validate the scope before incurring any cost. Never send the user's path or name.
    private static void Validate(ClaimsPrincipal user, ToolDescription input, bool userScript)
    {
        Library.Owner(user);
        input.Origin = Scripts.ValidateOrigin(input.Origin);
        if (userScript && string.IsNullOrWhiteSpace(input.Path)) input.Path = "/";
        Scripts.ValidatePath(input.Path);
        input.Name = input.Name?.Trim();
        if (userScript && input.Trigger is not ("manual" or "load"))
            throw new ArgumentException("Wähle einen gültigen Auslöser.");
        if (userScript && input.Name != null && (input.Name.Length > 100 || input.Name.Any(char.IsControl)))
            throw new ArgumentException("Verwende für den Skriptnamen höchstens 100 Zeichen.");
        if (!userScript && !string.IsNullOrEmpty(input.Name) && !ToolPlan.ValidName(input.Name))
            throw new ArgumentException("Verwende für den Button höchstens 80 Zeichen Klartext.");
        if (string.IsNullOrWhiteSpace(input.Instruction) || input.Instruction.Length > 6000)
            throw new ArgumentException("Beschreibe deine Erweiterung in 1 bis 6.000 Zeichen.");
    }

    internal static async Task<string> PreviewAsync(IServiceProvider services, ClaimsPrincipal user, ToolDescription input,
        CancellationToken ct, bool userScript = false)
    {
        Validate(user, input, userScript);
        var prompt = await AiService.PrepareAsync(services, user, userScript ? "userscript" : "create",
            input.Instruction!, null, false, ct, script: userScript ? UserScriptInput.Create(input.Origin!, input.Trigger!) : null);
        return prompt.FullText;
    }

    internal static async Task<long> CreateAsync(IServiceProvider services, ClaimsPrincipal user, ToolDescription input,
        CancellationToken ct, bool userScript = false)
    {
        Validate(user, input, userScript);
        if (userScript)
        {
            var script = await AiService.RunAsync(services, user, "userscript", input.Instruction!, null, false, ct,
                null, UserScriptInput.Create(input.Origin!, input.Trigger!));
            return await Scripts.UserScriptDraftAsync(services.GetRequiredService<NpgsqlDataSource>(), user,
                input.Origin!, script, ct, input.Path!, input.Trigger!, input.Name);
        }
        var result = await AiService.RunAsync(services, user, "create", input.Instruction!, null, false, ct);
        var plan = result.Tool!;
        if (!string.IsNullOrEmpty(input.Name)) plan = plan with { Name = input.Name };
        return await Scripts.ToolDraftAsync(services.GetRequiredService<NpgsqlDataSource>(), user,
            input.Origin!, input.Path!, plan, result.RunId, ct);
    }
}
