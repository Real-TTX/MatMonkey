using System.Text;
using System.Text.Json.Nodes;

namespace MatMonkey.Web.Ai;

public sealed record ScriptChange(int Line, string Old, string New);

internal sealed record ScriptPatch(string Code, ScriptChange[] Changes, string Json)
{
    internal static string Normalize(string code) => code.Replace("\r\n", "\n", StringComparison.Ordinal);

    // Locate all edits in the original before building anything. Never search already edited text.
    internal static ScriptPatch Parse(string original, JsonNode? changes)
    {
        if (changes is not JsonArray { Count: >= 1 and <= 32 } items)
            throw Invalid("Die KI muss 1 bis 32 Änderungen liefern.");
        var source = Normalize(original);
        var positions = new List<(int Start, int End, string New)>();
        var length = source.Length;
        foreach (var item in items)
        {
            if (item is not JsonObject { Count: 2 } pair ||
                pair["old"] is not JsonValue oldValue || !oldValue.TryGetValue<string>(out var before) ||
                pair["new"] is not JsonValue newValue || !newValue.TryGetValue<string>(out var after) ||
                string.IsNullOrWhiteSpace(before) || after.Contains('\0'))
                throw Invalid("Eine Ersetzung ist unvollständig.");
            before = Normalize(before);
            after = Normalize(after);
            if (before == after) throw Invalid("Eine Ersetzung enthält keine Änderung.");
            var start = source.IndexOf(before, StringComparison.Ordinal);
            if (start < 0 || source.IndexOf(before, start + 1, StringComparison.Ordinal) >= 0)
                throw Invalid("Eine Originalstelle fehlt oder kommt mehrfach vor.");
            positions.Add((start, start + before.Length, after));
            length += after.Length - before.Length;
        }
        if (length is < 1 or > 100000) throw Invalid("Das geänderte Skript braucht 1 bis 100.000 Zeichen.");

        // Preserve the exact bytes outside the edited spans, even for mixed CRLF and LF files.
        var offsets = new int[source.Length + 1];
        for (int i = 0, raw = 0; i < source.Length; i++, raw++)
        {
            offsets[i] = raw;
            if (original[raw] == '\r' && source[i] == '\n') raw++;
        }
        offsets[source.Length] = original.Length;
        var crlf = original.Contains("\r\n", StringComparison.Ordinal);
        var result = new StringBuilder(length);
        var review = new List<ScriptChange>();
        var cursor = 0;
        foreach (var (start, end, replacement) in positions.OrderBy(position => position.Start))
        {
            if (start < cursor) throw Invalid("Zwei Änderungen überschneiden sich.");
            var insert = crlf ? replacement.Replace("\n", "\r\n", StringComparison.Ordinal) : replacement;
            result.Append(original.AsSpan(offsets[cursor]..offsets[start])).Append(insert);
            review.Add(new ScriptChange(1 + source.AsSpan(0, start).Count('\n'), original[offsets[start]..offsets[end]], insert));
            cursor = end;
        }
        result.Append(original.AsSpan(offsets[cursor]..));
        var code = result.ToString();
        if (code.Length > 100000 || string.IsNullOrWhiteSpace(code) || Normalize(code) == source)
            throw Invalid("Das Ergebnis ist leer, unverändert oder zu lang.");
        UserScriptPrompt.ValidateGrants(code);
        return new ScriptPatch(code, review.ToArray(), items.ToJsonString(AiPrompt.PromptJson));
    }

    private static AiException Invalid(string reason) =>
        new(reason + " Es wurde nichts übernommen. Beschreibe die gewünschte Änderung genauer.", 502);
}
