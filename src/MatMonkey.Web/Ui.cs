using System.Reflection;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;

namespace MatMonkey.Web;

public static class AppVersion
{
    public static string Current { get; } = typeof(AppVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
}

public sealed record Toolbar(string SearchPlaceholder, Dictionary<string, string> Filters,
    Dictionary<string, string> Sorts, string Prefix = "");
public sealed record Pagination(int Current, int TotalPages, string Prefix = "");

public static class Ui
{
    public static HtmlString Sprite { get; } = new(File.ReadAllText("wwwroot/matui/matui-icons.svg"));

    public static HtmlString Icon(string name) =>
        new($"<svg class=\"mat-icon\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-{HtmlEncoder.Default.Encode(name)}\"></use></svg>");

    public static string WithQuery(HttpRequest request, string key, string? value, string? reset = null)
    {
        var query = QueryString.Create(request.Query.Where(p => p.Key != key && p.Key != reset));
        if (value != null)
            query = query.Add(key, value);
        return request.Path + query.ToString();
    }
}
