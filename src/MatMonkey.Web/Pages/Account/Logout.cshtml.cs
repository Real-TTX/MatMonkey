using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Account;

[Authorize]
public sealed class LogoutModel : PageModel
{
    public IActionResult OnGet() => StatusCode(StatusCodes.Status405MethodNotAllowed);

    public async Task<IActionResult> OnPostAsync()
    {
        var token = await Sessions.EndAsync(HttpContext);
        return string.IsNullOrEmpty(token)
            ? RedirectToPage("/Account/Login", new { signedOut = 1 })
            : MatIdentitySignIn.SignOutAtIdentity(HttpContext, token);
    }
}
