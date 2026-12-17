using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Npgsql;

namespace MatMonkey.Web.Pages.Scripts;

public class EditModel(NpgsqlDataSource db) : PageModel
{
    [BindProperty]
    public Script Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(long? id, string? origin, string? template, CancellationToken ct)
    {
        if (id.HasValue)
        {
            var script = await Business.Scripts.GetAsync(db, User, id.Value, ct);
            if (script is null) return NotFound();
            Input = script;
        }
        else
        {
            if (template != null)
            {
                var copy = Store.Copy(User, template);
                if (copy is null) return NotFound();
                Input = copy;
            }
            if (origin != null)
            {
                try { Input.Origin = Business.Scripts.ValidateOrigin(origin); }
                catch (ArgumentException) { return BadRequest(); }
            }
        }
        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => SubmitAsync(false, ct);
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => SubmitAsync(true, ct);

    private async Task<IActionResult> SubmitAsync(bool delete, CancellationToken ct)
    {
        try
        {
            if (delete)
                await Business.Scripts.DeleteAsync(db, User, Input.Id, Input.Revision, ct);
            else
                await Business.Scripts.SaveAsync(db, User, Input, ct);
            TempData["Flash"] = delete ? "Skript gelöscht." : "Skript gespeichert.";
            return RedirectToPage("/Index");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ModelState.AddModelError("", ex.Message);
            return Page();
        }
    }
}
