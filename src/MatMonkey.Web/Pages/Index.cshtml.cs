using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Npgsql;

namespace MatMonkey.Web.Pages;

public class IndexModel(NpgsqlDataSource db) : PageModel
{
    public ResultsPage<Script> ScriptsPage { get; private set; } = null!;
    public bool Searching { get; private set; }

    public async Task OnGetAsync(string? q, string? filter, string? sort, int p, CancellationToken ct)
    {
        Searching = !string.IsNullOrWhiteSpace(q) || !string.IsNullOrEmpty(filter);
        ScriptsPage = await Business.Scripts.ListAsync(db, User, q, filter, sort, p, ct);
    }
}
