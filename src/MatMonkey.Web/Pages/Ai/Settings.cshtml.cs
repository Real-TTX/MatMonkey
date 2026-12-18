using MatMonkey.Web.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Ai;

[Authorize(Roles = "Admin")]
public sealed class SettingsModel(IServiceProvider services) : PageModel
{
    [BindProperty] public string? Instruction { get; set; }
    [BindProperty] public string? Example { get; set; } = "Fasse den Artikel kurz zusammen.";
    [BindProperty] public string ActionType { get; set; } = "text";
    public string? Error { get; private set; }
    public string? Preview { get; private set; }

    public async Task OnGetAsync(CancellationToken ct) =>
        Instruction = await AiStore.InstructionAsync(services, User, ct);

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await AiStore.SetInstructionAsync(services, User, Instruction, ct);
            TempData["Flash"] = "Grundanweisung gespeichert.";
            return RedirectToPage();
        }
        catch (AiException ex) { Error = ex.Message; return Page(); }
    }

    public IActionResult OnPostPreview()
    {
        AiStore.RequireUser(User, admin: true);
        try
        {
            Preview = AiPrompt.Build(services.GetRequiredService<IConfiguration>(), Instruction, ActionType, Example ?? "",
                null, false, script: ActionType == "userscript" ? UserScriptInput.Create("https://example.org") : null).FullText;
        }
        catch (AiException ex) { Error = ex.Message; }
        return Page();
    }
}
