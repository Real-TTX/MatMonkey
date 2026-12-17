using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MatMonkey.Web.Ai;

internal sealed record ToolField(string Key, string Label, string Type, string Value = "");
internal sealed record ToolStep(string Effect, string Target, string Field = "", string Value = "");

// Both generated and hand-edited tools go through the same schema. The browser
// independently enforces the supported DOM operations before applying a plan.
internal sealed partial record ToolPlan
{
    public required string Name { get; init; }
    public string Instruction { get; init; } = "";
    public ToolField[] Fields { get; init; } = [];
    public string Suffix { get; init; } = "";
    public string SuffixField { get; init; } = "";
    public ToolStep[] Steps { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = 5
    };

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_]{0,31}\z", RegexOptions.NonBacktracking)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[\p{L}\p{M}\p{N}_.#> /\-()€%&+!*?]+\z", RegexOptions.NonBacktracking)]
    private static partial Regex TargetPattern();

    [GeneratedRegex(@"^-?[0-9]+([.,][0-9]+)?\z", RegexOptions.NonBacktracking)]
    private static partial Regex NumberPattern();

    internal string ToJson() => JsonSerializer.Serialize(this, Options);

    internal static ToolPlan Parse(string code)
    {
        if (code is not { Length: > 0 and <= 40000 })
            throw new AiException("Eine Erweiterung darf höchstens 40.000 Zeichen enthalten.");
        ToolPlan plan;
        try
        {
            plan = JsonSerializer.Deserialize<ToolPlan>(code, Options) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new AiException("Die Erweiterung enthält ungültiges JSON, unbekannte oder doppelte Eigenschaften.");
        }
        plan.Validate();
        if (plan.ToJson().Length > 40000) throw new AiException("Bitte die Erweiterung kürzen.");
        return plan;
    }

    private static bool Plain(string? text, int limit) =>
        text != null && text.Length <= limit && !AiService.UnsafeText().IsMatch(text);

    private static bool Label(string? text, int limit) =>
        !string.IsNullOrWhiteSpace(text) && Plain(text, limit) && !text.Any(char.IsControl);

    private static bool ValidValue(ToolField field, string? value) =>
        Plain(value, 3000) && (field.Type != "number" || value == "" || NumberPattern().IsMatch(value!.Trim()));

    internal static bool ValidName(string name) => Label(name, 80);

    private void Validate()
    {
        if (!ValidName(Name) || !Plain(Instruction, 2000) || !Plain(Suffix, 2000) || SuffixField == null)
            throw new AiException("Name, KI-Anweisung und Zusatztext müssen gültigen Klartext enthalten.");
        if (Fields is not { Length: <= 16 } || Steps is not { Length: <= 24 } || Fields.Length + Steps.Length == 0)
            throw new AiException("Mindestens ein Feld oder ein Schritt ist nötig. Erlaubt sind bis zu 16 Felder und 24 Schritte.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            if (field == null || field.Key is null or "prototype" or "constructor" || !KeyPattern().IsMatch(field.Key) ||
                !keys.Add(field.Key) || !Label(field.Label, 80) || field.Type is not ("text" or "textarea" or "number") ||
                !ValidValue(field, field.Value))
                throw new AiException("Bitte Feldnamen, eindeutige Schlüssel, Feldtypen und Vorgabewerte prüfen.");
        }
        if ((Suffix.Length > 0 || SuffixField.Length > 0) && !Fields.Any(f => f.Key == SuffixField && f.Type != "number"))
            throw new AiException("Für den Zusatztext ein vorhandenes Textfeld wählen.");
        foreach (var step in Steps)
        {
            if (step == null || step.Effect is not ("fill" or "hide" or "highlight" or "scroll" or "focus") ||
                !Label(step.Target, 150) || !TargetPattern().IsMatch(step.Target) ||
                step.Field == null || !Plain(step.Value, 3000))
                throw new AiException("Unerlaubte Aktion, ungültiges Ziel oder unsicherer Text in der Erweiterung.");
            var valid = step.Effect == "fill"
                ? (step.Field.Length > 0 ? keys.Contains(step.Field) && step.Value == "" : !string.IsNullOrWhiteSpace(step.Value))
                : step.Field == "" && step.Value == "";
            if (!valid) throw new AiException("Nur „fill“ braucht genau ein vorhandenes Feld oder einen festen Wert.");
        }
    }

    internal IReadOnlyDictionary<string, string> ReadSuggestions(JsonObject values)
    {
        var result = new Dictionary<string, string>();
        foreach (var (key, node) in values)
        {
            var field = Fields.SingleOrDefault(f => f.Key == key);
            if (field == null || node == null || !(node.GetValueKind() == JsonValueKind.String ||
                (node.GetValueKind() == JsonValueKind.Number && field.Type == "number")) || !ValidValue(field, node.ToString()))
                throw new AiException("Die KI lieferte unbekannte Felder oder ungültige Feldwerte.", 502);
            result[key] = field.Type == "number" ? node.ToString().Trim().Replace(',', '.') : node.ToString();
        }
        return result;
    }
}
