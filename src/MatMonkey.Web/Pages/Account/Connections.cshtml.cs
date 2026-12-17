using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Account;

[Authorize(Roles = "Admin")]
public sealed class ConnectionsModel(MatSmtpSettings smtp) : PageModel
{
    [BindProperty] public string Recipient { get; set; } = "";
    public string Error { get; private set; } = "";
    public bool MailTab { get; private set; }
    public string? Server => smtp.Host;
    public int Port => smtp.Port;
    public string? From => smtp.FromAddress;
    public string Encryption => smtp.TlsName switch { "tls" => "TLS", "starttls" => "STARTTLS", _ => "Keine" };

    public void OnGet(string? tab) => MailTab = tab == "mail";

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Recipient ??= "";
        var error = await PlatformMail.SendTestAsync(User, smtp, Recipient, ct);
        if (error is not null)
        {
            Error = error;
            MailTab = true;
            return Page();
        }

        TempData["Flash"] = "MatSMTP hat die Testnachricht angenommen.";
        return RedirectToPage(new { tab = "mail" });
    }
}
