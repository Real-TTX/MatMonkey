using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatMonkey.Web.Pages.Ai;

[Authorize(Roles = "Admin")]
public sealed class IndexModel(IServiceProvider services) : PageModel
{
    public ResultsPage<AiProfile> Profiles { get; private set; } = null!;
    public bool Empty { get; private set; }
    public bool Relay { get; private set; }

    public async Task OnGetAsync(string? q, string? filter, string? sort, int p, CancellationToken ct)
    {
        var all = await AiProfiles.AllAsync(services, User, ct);
        Empty = all.Count == 0;
        Relay = Empty && await AiProfiles.HasRelayAsync(services, User, ct);
        IEnumerable<AiProfile> profiles = all;
        if (!string.IsNullOrWhiteSpace(q))
            profiles = profiles.Where(v => $"{v.Name} {v.Model} {v.Provider}".Contains(q.Trim(), StringComparison.OrdinalIgnoreCase));
        profiles = filter switch
        {
            "active" => profiles.Where(v => v.Active),
            "inactive" => profiles.Where(v => !v.Active),
            _ => profiles
        };
        Profiles = ResultsPage<AiProfile>.Slice(sort switch
        {
            "provider" => profiles.OrderBy(v => v.Provider),
            "new" => profiles.OrderByDescending(v => v.Id),
            _ => profiles
        }, p);
    }
}
