using MatMonkey.Web.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Ai;

[Authorize(Roles = "Admin")]
[RequestSizeLimit(32768)]
public sealed class EditModel(IServiceProvider services) : PageModel
{
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public string? Provider { get; set; } = "Mistral";
    [BindProperty] public string? Address { get; set; } = AiProfiles.Templates["Mistral"].Address;
    [BindProperty] public string? ModelName { get; set; } = AiProfiles.Templates["Mistral"].Model;
    [BindProperty] public bool Activate { get; set; }
    public AiProfile? Current { get; private set; }
    public bool HasCredentials { get; private set; }
    public string? Error { get; private set; }

    private async Task LoadAsync(long id, CancellationToken ct)
    {
        AiStore.RequireUser(User, admin: true);
        if (id == 0) return;
        Current = await AiProfiles.GetAsync(services, User, id, ct);
        HasCredentials = services.GetRequiredService<AiVault>().Exists(Current);
    }

    public async Task<IActionResult> OnGetAsync(long id, CancellationToken ct)
    {
        try { await LoadAsync(id, ct); }
        catch (AiException) { return NotFound(); }
        if (Current != null)
        {
            Name = Current.Name;
            Provider = Current.Provider;
            Address = Current.Address;
            ModelName = Current.Model;
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(long id, string? key, CancellationToken ct)
    {
        try
        {
            var saved = await AiProfiles.SaveAsync(services, User, id, Name, Provider, Address, ModelName, key, Activate, ct);
            TempData["Flash"] = "Profil gespeichert.";
            if (Provider == "ChatGPT" && id == 0) return RedirectToPage("Edit", new { id = saved });
            return RedirectToPage("Index");
        }
        catch (AiException ex)
        {
            if (ex.StatusCode == 404) return NotFound();
            await LoadAsync(id, ct);
            Error = ex.Message;
            return Page();
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync(long id, CancellationToken ct)
    {
        try { await AiProfiles.DeleteAsync(services, User, id, ct); }
        catch (AiException) { return NotFound(); }
        TempData["Flash"] = "Profil und Zugangsdaten entfernt.";
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostModelsAsync(long id, string? key, CancellationToken ct)
    {
        try { return new JsonResult(await AiProfiles.ModelsAsync(services, User, id, Provider, Address, key, ct)); }
        catch (AiException ex) { return new JsonResult(new { error = ex.Message }) { StatusCode = ex.StatusCode }; }
    }

    public async Task<IActionResult> OnPostConnectAsync(long id, bool start, CancellationToken ct)
    {
        try
        {
            var code = await ChatGptAccount.SignInAsync(services, User, id, start, ct);
            return new JsonResult(new { code, connected = code == null });
        }
        catch (AiException ex) { return new JsonResult(new { error = ex.Message }) { StatusCode = ex.StatusCode }; }
    }

    public async Task<IActionResult> OnPostDisconnectAsync(long id, CancellationToken ct)
    {
        await ChatGptAccount.DisconnectAsync(services, User, id, ct);
        TempData["Flash"] = "ChatGPT-Anmeldung entfernt.";
        return RedirectToPage("Edit", new { id });
    }
}
