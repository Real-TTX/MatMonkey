using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

namespace MatMonkey.Web.Pages.Scripts;

[EnableRateLimiting("device-ai")]
public sealed class EditScriptModel(NpgsqlDataSource db) : PageModel
{
    [BindProperty] public long SourceId { get; set; }
    [BindProperty] public long Revision { get; set; }
    [BindProperty] public string? Instruction { get; set; }
    [BindProperty] public bool Consent { get; set; }
    public Script Original { get; private set; } = null!;
    public string? Preview { get; private set; }

    public async Task<IActionResult> OnGetAsync(long source, CancellationToken ct)
    {
        if (await Business.Scripts.GetAsync(db, User, source, ct) is not { Kind: "js" } script) return NotFound();
        Original = script;
        SourceId = script.Id;
        Revision = script.Revision;
        return Page();
    }

    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => SubmitAsync(true, ct);
    public Task<IActionResult> OnPostCreateAsync(CancellationToken ct) => SubmitAsync(false, ct);

    private async Task<IActionResult> SubmitAsync(bool preview, CancellationToken ct)
    {
        if (await Business.Scripts.GetAsync(db, User, SourceId, ct) is not { Kind: "js" } script) return NotFound();
        Original = script;
        if (script.Revision != Revision)
        {
            TempData["Flash"] = "Die gespeicherte Version hat sich geändert. Prüfe den aktuellen Quelltext und starte die KI-Bearbeitung erneut.";
            return RedirectToPage("Edit", new { id = SourceId });
        }
        if (!ModelState.IsValid) return Page();
        try
        {
            var input = UserScriptInput.Edit(script);
            if (preview)
            {
                Preview = (await AiService.PrepareAsync(HttpContext.RequestServices, User, "userscript-edit",
                    Instruction ?? "", null, Consent, ct, script: input)).FullText;
                return Page();
            }
            var result = await ScriptEdits.RequestAsync(HttpContext.RequestServices, User, input,
                Instruction ?? "", null, Consent, ct);
            return RedirectToPage("Review", new { id = result.RunId });
        }
        catch (AiException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return Page();
        }
    }
}
