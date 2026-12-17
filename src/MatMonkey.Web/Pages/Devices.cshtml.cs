using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Npgsql;

namespace MatMonkey.Web.Pages;

public class DevicesModel(NpgsqlDataSource db, IWebHostEnvironment env) : PageModel
{
    public ResultsPage<Device> DevicesPage { get; private set; } = null!;
    public string? PairingCode { get; private set; }
    public bool Packaged => env.WebRootFileProvider.GetFileInfo("MatMonkey.zip").Exists;

    public async Task OnGetAsync(string? q, string? filter, string? sort, int p, CancellationToken ct) =>
        DevicesPage = await Devices.ListAsync(db, User, q, filter, sort, p, ct);

    public async Task OnPostPairAsync(CancellationToken ct)
    {
        PairingCode = await Devices.StartAsync(db, User, ct);
        await OnGetAsync(null, null, null, 1, ct);
    }

    public async Task<IActionResult> OnPostRevokeAsync(long id, CancellationToken ct)
    {
        try { await Devices.RevokeAsync(db, User, id, ct); }
        catch (UnauthorizedAccessException) { return NotFound(); }
        TempData["Flash"] = "Zugang widerrufen.";
        return RedirectToPage();
    }
}
