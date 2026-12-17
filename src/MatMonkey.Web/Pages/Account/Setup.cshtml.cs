using MatMonkey.Web.Platform;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Account;

[AllowAnonymous]
[RequestSizeLimit(16384)]
public sealed class SetupModel : PageModel
{
    [BindProperty] public string Name { get; set; } = "";
    public string Error { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync() =>
        await Accounts.NeedsSetupAsync(HttpContext) ? Page() : RedirectToPage("/Account/Login");

    public async Task<IActionResult> OnPostAsync(string? code, string? password)
    {
        Name ??= "";
        var error = await Accounts.SetUpAsync(HttpContext, code ?? "", Name, password ?? "");
        if (error is null)
            return LocalRedirect("/");

        Error = error;
        return Page();
    }
}
