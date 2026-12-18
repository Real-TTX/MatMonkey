using System.Text.Json;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Business;
using Microsoft.Extensions.Configuration;

namespace MatMonkey.Tests;

public sealed class ScriptEditTests
{
    internal const string Answer = """{"text":"Button umbenannt","changes":[{"old":"btn.title = 'Vorher';","new":"btn.title = 'Nachher';"}]}""";
    internal static readonly string Original = "// " + new string('x', 50000) +
        "\r\nconst btn = document.createElement('button');\r\nbtn.title = 'Vorher';\r\ndocument.body.append(btn);";

    [Fact]
    public void EditsLongSourceAndPreservesOriginalFormatting()
    {
        var result = AiService.Parse(Answer, "userscript-edit", 1, original: Original)!;
        Assert.Equal(Original.Replace("Vorher", "Nachher"), result.Patch!.Code);
        Assert.Equal(3, Assert.Single(result.Patch.Changes).Line);
        var reordered = JsonNode.Parse("""[{"old":"two\nthree","new":"2\n3"},{"old":"one","new":"two"}]""");
        var patch = ScriptPatch.Parse("one\ntwo\r\nthree\r\nfour", reordered);
        Assert.Equal("two\n2\r\n3\r\nfour", patch.Code);
        Assert.Equal([1, 2], patch.Changes.Select(c => c.Line));
        Assert.Equal("one", patch.Changes[0].Old);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"old":"a","new":"x"}]""")]
    [InlineData("""[{"old":"aa","new":"x"}]""")]
    [InlineData("""[{"old":"abc","new":"d"},{"old":"bcd","new":"x"}]""")]
    [InlineData("""[{"old":"abc","new":"d"},{"old":"missing","new":"x"}]""")]
    [InlineData("""[{"old":"abc","new":"d"},{"old":"abc","new":"e"}]""")]
    [InlineData("""[{"old":"abc","new":"abc"}]""")]
    [InlineData("""[{"old":"abc","new":"\u0000"}]""")]
    [InlineData("""[{"old":"","new":"abc"}]""")]
    [InlineData("""[{"old":"abc","new":"d","other":true}]""")]
    [InlineData("""[{"old":"abc","new":null}]""")]
    public void RejectsWholeSetOnAnyInvalidReplacement(string json) =>
        Assert.Throws<AiException>(() => ScriptPatch.Parse("aaabcd", JsonNode.Parse(json)));

    [Fact]
    public void EnforcesSizeAndGrantRequirementsBeforeShowingDraft()
    {
        var tooLong = JsonSerializer.SerializeToNode(new[] { new { old = "a", @new = new string('b', 100001) } });
        Assert.Throws<AiException>(() => ScriptPatch.Parse("a", tooLong));
        var many = JsonSerializer.SerializeToNode(Enumerable.Range(1, 33).Select(i => new { old = $"[{i}]", @new = "--" }));
        Assert.Throws<AiException>(() => ScriptPatch.Parse(string.Concat(Enumerable.Range(1, 33).Select(i => $"[{i}]")), many));
        const string storage = "await MatMonkey.storage.set({title: 'Test'});";
        var changes = JsonSerializer.SerializeToNode(new[] { new { old = "action();", @new = storage } });
        Assert.Throws<AiException>(() => ScriptPatch.Parse("action();", changes));
        var grant = "// @grant MatMonkey.storage\n";
        Assert.Equal(grant + storage, ScriptPatch.Parse(grant + "action();", changes).Code);
        Assert.Matches(UserScriptPrompt.StorageGrant(), "\t// @grant MatMonkey.storage\r\n");
        Assert.DoesNotMatch(UserScriptPrompt.StorageGrant(), "x(); // @grant MatMonkey.storage");
    }

    [Fact]
    public void SourceTransmissionRequiresSpecificActionAndConsent()
    {
        var edit = UserScriptInput.Edit(new Script { Code = Original, Origin = "https://example.net", Path = "/private" });
        var config = new ConfigurationManager();
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-edit", "Ändern", null, false, script: edit));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript", "Ändern", null, true, script: edit));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-edit", "Ändern", null, true));
        var prompt = AiPrompt.Build(config, "", "userscript-edit", "Ändern", "Auswahl", true, script: edit);
        var body = JsonNode.Parse(prompt.Request)!;
        Assert.Equal(ScriptPatch.Normalize(Original), body["code"]!.ToString());
        Assert.Equal("Auswahl", body["context"]!.ToString());
        Assert.DoesNotContain("/private", prompt.FullText);
        Assert.Contains("changes", prompt.System);
        Assert.Contains("MatMonkey.storage.get()", prompt.System);
        Assert.Contains("MatMonkey.storage.set(null)", prompt.System);
    }
}
