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
    [BindProperty]
    public ToolDescription Input { get; set; } = new();
    public string? Preview { get; private set; }

    public async Task<IActionResult> OnGetAsync(long? source, CancellationToken ct)
    {
        if (source is long id)
        {
            var description = await ToolBuilder.FromActionAsync(db, User, id, ct);
            if (description == null) return NotFound();
            Input = description;
        }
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
                Preview = await ToolBuilder.PreviewAsync(HttpContext.RequestServices, User, Input, ct);
                return Page();
            }
            var id = await ToolBuilder.CreateAsync(HttpContext.RequestServices, User, Input, ct);
            TempData["Flash"] = "Die KI hat einen neuen Entwurf erstellt. Prüfe ihn vor der Aktivierung.";
            return RedirectToPage("Edit", new { id });
        }
        catch (Exception ex) when (ex is ArgumentException or AiException)
        {
            ModelState.AddModelError("", ex.Message);
            return Page();
        }
    }
}
