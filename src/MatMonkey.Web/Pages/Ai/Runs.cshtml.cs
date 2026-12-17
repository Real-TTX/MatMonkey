using MatMonkey.Web.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Ai;

[Authorize]
public sealed class RunsModel(IServiceProvider services) : PageModel
{
    public List<AiActivity> Items { get; private set; } = [];
    public int Current { get; private set; }
    public int Pages { get; private set; }
    public bool Filtered { get; private set; }

    public async Task OnGetAsync(string? q, string? filter, string? sort, int p, CancellationToken ct)
    {
        Filtered = !string.IsNullOrWhiteSpace(q) || !string.IsNullOrWhiteSpace(filter);
        (Items, Pages, Current) = await AiJournal.ListAsync(services, User, q, filter, sort, p, ct);
    }

    public async Task<IActionResult> OnPostUndoAsync(long id, CancellationToken ct)
    {
        try
        {
            await AiJournal.UndoAsync(services, User, id, ct);
            TempData["Flash"] = "Entwurf entfernt.";
        }
        catch (AiException ex) { TempData["UndoError"] = ex.Message; }
        return RedirectToPage();
    }
}
