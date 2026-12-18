using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Npgsql;

namespace MatMonkey.Web.Pages.Scripts;

public sealed class ReviewModel(NpgsqlDataSource db) : PageModel
{
    [BindProperty] public bool Confirmed { get; set; }
    public long Id { get; private set; }
    public Script Original { get; private set; } = null!;
    public string Code { get; private set; } = "";
    public ScriptChange[] Changes { get; private set; } = [];
    public bool AddsAi => UserScriptPrompt.Grant().IsMatch(Code) && !UserScriptPrompt.Grant().IsMatch(Original.Code);
    public bool AddsStorage => UserScriptPrompt.StorageGrant().IsMatch(Code) && !UserScriptPrompt.StorageGrant().IsMatch(Original.Code);

    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        var proposal = await ScriptEdits.GetAsync(db, User, id, ct);
        if (proposal == null) return Unavailable();
        Id = id;
        Original = proposal.Source;
        Code = proposal.Patch.Code;
        Changes = proposal.Patch.Changes;
        return Page();
    }

    public async Task<IActionResult> OnPostApplyAsync(long id, CancellationToken ct)
    {
        if (!Confirmed || !ModelState.IsValid)
        {
            ModelState.AddModelError("", "Prüfe die Änderungen und bestätige die Übernahme.");
            return await OnGetAsync(id, ct);
        }
        try
        {
            var scriptId = await ScriptEdits.ApplyAsync(db, User, id, Confirmed, ct);
            TempData["Flash"] = "Änderungen übernommen. Synchronisiere MatMonkey im Browser und prüfe die Freigaben der neuen Version.";
            return RedirectToPage("Edit", new { id = scriptId });
        }
        catch (InvalidOperationException) { return Unavailable(); }
    }

    public async Task<IActionResult> OnPostDiscardAsync(long id, CancellationToken ct)
    {
        try
        {
            await ScriptEdits.DiscardAsync(db, User, id, ct);
            TempData["Flash"] = "Änderungsvorschlag verworfen. Dein Skript bleibt unverändert.";
            return RedirectToPage("/Index");
        }
        catch (AiException) { return Unavailable(); }
    }

    private IActionResult Unavailable()
    {
        TempData["Flash"] = "Dieser Vorschlag ist nicht mehr verfügbar. Das Skript hat sich geändert oder der Vorschlag wurde bereits bearbeitet.";
        return RedirectToPage("/Index");
    }
}
