using System.Security.Claims;
using MatMonkey.Web.Ai;
using Npgsql;

namespace MatMonkey.Web.Business;

public sealed class ToolDescription
{
    public string? Name { get; set; }
    public string? Origin { get; set; }
    public string? Path { get; set; } = "/";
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

    // Validate the scope before incurring any cost. Only the description goes to the model.
    private static void Validate(ClaimsPrincipal user, ToolDescription input)
    {
        Library.Owner(user);
        input.Origin = Scripts.ValidateOrigin(input.Origin);
        Scripts.ValidatePath(input.Path);
        input.Name = input.Name?.Trim();
        if (!string.IsNullOrEmpty(input.Name) && !ToolPlan.ValidName(input.Name))
            throw new ArgumentException("Verwende für den Button höchstens 80 Zeichen Klartext.");
        if (string.IsNullOrWhiteSpace(input.Instruction) || input.Instruction.Length > 6000)
            throw new ArgumentException("Beschreibe deine Erweiterung in 1 bis 6.000 Zeichen.");
    }

    internal static Task<string> PreviewAsync(IServiceProvider services, ClaimsPrincipal user, ToolDescription input,
        CancellationToken ct)
    {
        Validate(user, input);
        return AiService.PreviewAsync(services, user, "create", input.Instruction!, null, false, ct);
    }

    internal static async Task<long> CreateAsync(IServiceProvider services, ClaimsPrincipal user, ToolDescription input,
        CancellationToken ct)
    {
        Validate(user, input);
        var result = await AiService.RunAsync(services, user, "create", input.Instruction!, null, false, ct);
        var plan = result.Tool!;
        if (!string.IsNullOrEmpty(input.Name)) plan = plan with { Name = input.Name };
        return await Scripts.ToolDraftAsync(services.GetRequiredService<NpgsqlDataSource>(), user,
            input.Origin!, input.Path!, plan, result.RunId, ct);
    }
}
