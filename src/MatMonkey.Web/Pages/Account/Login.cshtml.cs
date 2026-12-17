using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Account;

[AllowAnonymous]
[RequestSizeLimit(16384)]
public sealed class LoginModel(MatPlatformSettings settings) : PageModel
{
    [BindProperty] public string Name { get; set; } = "";
    [BindProperty] public bool Linking { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string Error { get; private set; } = "";
    public string? IdentityName { get; private set; }
    public bool IdentityEnabled => settings.IdentityEnabled;
    private string Target => Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/";

    public async Task<IActionResult> OnGetAsync(string? local, string? signedOut, string? ssoError, string? link)
    {
        if (User.Identity?.IsAuthenticated == true)
            return LocalRedirect(Target);
        if (await Accounts.NeedsSetupAsync(HttpContext))
            return RedirectToPage("/Account/Setup");
        if (IdentityEnabled && local is not ("1" or "true") && signedOut is null && ssoError is null && link is null)
            return Challenge(new AuthenticationProperties { RedirectUri = Target }, MatIdentitySignIn.Scheme);

        if (ssoError is not null)
            Error = "Die Anmeldung über MatIdentity ist fehlgeschlagen. Du kannst dich lokal anmelden.";
        if (link == "1")
            CheckLink();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? password)
    {
        Name ??= "";
        var error = await Accounts.LoginAsync(HttpContext, Name, password ?? "", Linking);
        if (error is null)
            return LocalRedirect(Target);

        Error = error;
        if (Linking)
            CheckLink();
        return Page();
    }

    public IActionResult OnPostCancel()
    {
        MatIdentityPendingLink.Clear(HttpContext);
        return RedirectToPage("/Account/Login", new { local = 1 });
    }

    private void CheckLink()
    {
        var pending = MatIdentityPendingLink.Peek(HttpContext);
        Linking = pending is not null && IdentityEnabled;
        IdentityName = pending?.PreferredUserName ?? pending?.Email ?? pending?.Name;
        if (!Linking)
            Error = "Die Verknüpfung ist abgelaufen. Melde dich erneut über MatIdentity an.";
    }
}
