using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

namespace MatMonkey.Web.Pages.Scripts;

[EnableRateLimiting("device-ai")]
public class CreateToolModel(NpgsqlDataSource db) : PageModel
{
    public virtual bool IsScript => false;
    [BindProperty]
    public ToolDescription Input { get; set; } = new();
    public string? Preview { get; private set; }

    public async Task<IActionResult> OnGetAsync(long? source, string? origin, CancellationToken ct)
    {
        if (source is long id)
        {
            var description = await ToolBuilder.FromActionAsync(db, User, id, ct);
            if (description == null) return NotFound();
            Input = description;
        }
        else if (IsScript) Input.Origin = origin;
        return Page();
    }

    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => SubmitAsync(true, ct);
    public Task<IActionResult> OnPostCreateAsync(CancellationToken ct) => SubmitAsync(false, ct);

    private async Task<IActionResult> SubmitAsync(bool preview, CancellationToken ct)
    {
        if (!ModelState.IsValid) return Page();
        try
        {
            if (preview)
            {
                Preview = await ToolBuilder.PreviewAsync(HttpContext.RequestServices, User, Input, ct, IsScript);
                return Page();
            }
            var id = await ToolBuilder.CreateAsync(HttpContext.RequestServices, User, Input, ct, IsScript);
            TempData["Flash"] = IsScript
                ? "Der Entwurf ist inaktiv. Prüfe Quelltext und Ausführung, bevor du das Skript aktivierst und speicherst."
                : "Die KI hat einen neuen Entwurf erstellt. Prüfe ihn vor der Aktivierung.";
            return RedirectToPage("Edit", new { id });
        }
        catch (Exception ex) when (ex is ArgumentException or AiException)
        {
            ModelState.AddModelError("", ex.Message);
            return Page();
        }
    }
}
