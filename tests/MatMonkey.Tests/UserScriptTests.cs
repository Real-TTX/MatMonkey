using System.Text.Json;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using Microsoft.Extensions.Configuration;

namespace MatMonkey.Tests;

public sealed class UserScriptTests
{
    internal const string Source = "// @grant MatMonkey.ai\n(async () => { const b = document.createElement('button'); " +
        "b.onclick = async () => { b.textContent = await MatMonkey.ai({ prompt: 'Hallo' }); }; document.body.append(b); })();";
    internal static readonly string Draft = JsonSerializer.Serialize(new { name = "Beispiel", text = "Zeigt einen Button.", code = Source });

    [Theory]
    [InlineData("// @grant MatMonkey.ai", true)]
    [InlineData("x\r\n\t//\t@grant MatMonkey.ai \t\r\nx", true)]
    [InlineData("window.x = 1; // @grant MatMonkey.ai", false)]
    [InlineData("// @grant MatMonkey.ai.more", false)]
    [InlineData("// @grant MatMonkeyXai", false)]
    [InlineData("// @grant MatMonkey.ai // optional", false)]
    [InlineData("// @grant MatMonkey.AI", false)]
    [InlineData("// @grant\nMatMonkey.ai", false)]
    [InlineData("/* @grant MatMonkey.ai */", false)]
    public void OnlyTheStandaloneGrantEnablesAI(string code, bool valid) =>
        Assert.Equal(valid, UserScriptPrompt.Grant().IsMatch(code));

    [Fact]
    public void OnlyDraftModeAcceptsScriptOutputAndUsesApprovedContext()
    {
        var config = new ConfigurationManager { ["Ai:OperatorInstruction"] = "RULE", ["Ai:Actions:userscript"] = "ACTION" };
        var userScript = UserScriptInput.Create("https://example.net:8443");
        var preview = AiPrompt.Build(config, "SITE", "userscript", "Button", "private", false, script: userScript);
        Assert.StartsWith("RULE\n\nACTION\n\nSITE\n\n", preview.FullText);
        Assert.Contains("await MatMonkey.ai(", preview.System);
        Assert.DoesNotContain("private", preview.Request);
        Assert.Contains("https://example.net:8443", preview.Request);
        Assert.Contains("private", AiPrompt.Build(config, "", "userscript", "Button", "private", true, script: userScript).Request);
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "text", "Button", null, true, script: userScript));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-ai", "Button", null, true, script: userScript));
        var parsed = AiService.Parse(Draft, "userscript", 22)!;
        Assert.Equal(Source, parsed.Script!.Code);
        Assert.Equal("Beispiel", parsed.Script.Name);
        const string localSource = "(async () => { document.body.style.lineHeight = '1.8'; })();";
        var local = JsonSerializer.Serialize(new { name = "Lesemodus", text = "Verbessert den Text.", code = localSource });
        Assert.Equal(localSource, AiService.Parse(local, "userscript", 1)!.Script!.Code);
        Assert.Throws<AiException>(() => AiService.Parse("""{"name":"Entwurf","text":"Fehler","code":"async"}""", "userscript", 1));
        Assert.Throws<AiException>(() => AiService.Parse(Draft, "script", 1));
        Assert.Throws<AiException>(() => AiService.Parse(Draft, "text", 1));
        Assert.Throws<AiException>(() => AiService.Parse(Draft.Replace("@grant", "grant"), "userscript", 1));
        var unexpected = JsonNode.Parse(Draft)!;
        unexpected["enabled"] = true;
        Assert.Throws<AiException>(() => AiService.Parse(unexpected.ToJsonString(), "userscript", 1));
    }

    [Fact]
    public void ScriptAiInputsAreBoundedAndImagesStayOutOfPreview()
    {
        string photo = ToolTests.Photo;
        var script = UserScriptInput.Call("json", [photo, photo, photo]);
        var config = new ConfigurationManager();
        var prepared = AiPrompt.Build(config, "", "userscript-ai", new string('x', 12000), null, true, script: script);
        Assert.True(prepared.RequireImages);
        Assert.Equal(3, prepared.Images.Count);
        Assert.DoesNotContain(photo, prepared.FullText);
        Assert.Throws<AiException>(() => UserScriptInput.Call("html", []));
        Assert.Throws<AiException>(() => UserScriptInput.Call("json", [photo, photo, photo, photo]));
        Assert.Throws<AiException>(() => UserScriptInput.Call("text", ["https://example.net/img.jpg"]));
        Assert.Throws<AiException>(() => UserScriptInput.Call("json", ["data:image/jpeg;base64,abc"]));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-ai", "Test", null, true));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-ai", "Test", null, false, script: script));
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "userscript-ai", new string('x', 12001), null, true, script: script));
    }

    [Fact]
    public void PreservesNestedObjectAndTextFormatsWithoutExecutingAnything()
    {
        string Read(string data, string format) => AiService.Parse(data, "userscript-ai", 4, format: format)!.Text;
        const string data = """{"details":{"name":"Produkt","prices":[1,2],"available":true}}""";
        Assert.Equal(data, Read(data, "json"));
        Assert.Equal("Hallo", Read("""{"text":"Hallo"}""", "text"));
        Assert.Equal("""{"status":"continue"}""", Read("""{"status":"continue"}""", "json"));
        Assert.Throws<AiException>(() => Read("[1, 2]", "json"));
        Assert.Throws<AiException>(() => Read(data, "text"));
        Assert.Throws<AiException>(() => Read("""{"text":"Test","extra":true}""", "text"));
        Assert.Throws<AiException>(() => Read(JsonSerializer.Serialize(new { text = new string('x', 32001) }), "text"));
    }
}
