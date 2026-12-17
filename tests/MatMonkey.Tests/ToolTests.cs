using System.Text.Json;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using Microsoft.Extensions.Configuration;

namespace MatMonkey.Tests;

public sealed class ToolTests
{
    internal const string Listing = """
        {"name":"Inserat","instruction":"Erkenne Artikel und schlage einen Preis vor.",
        "fields":[{"key":"title","label":"Titel","type":"text"},{"key":"price","label":"Preis","type":"number"}],
        "suffix":"Eigener Zusatz","suffixField":"title",
        "steps":[{"effect":"fill","target":"#pstad-title","field":"title"},
        {"effect":"fill","target":"Preis (€)","field":"price"},{"effect":"highlight","target":"main .preview"}]}
        """;
    internal const string Photo = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD/2Q==";

    [Theory]
    [InlineData("once")]
    [InlineData("create")]
    public void PlansAreDataWithExplicitFormatAndContextConsent(string action)
    {
        var prompt = AiPrompt.Build(new ConfigurationManager(), null, action, "Inserat erstellen", "Geheim", false);
        Assert.DoesNotContain("Geheim", prompt.FullText);
        Assert.Contains("JSON", prompt.Request);
        Assert.Contains("suffixField", prompt.System);
        var result = AiService.Parse("""{"text":"Inserat","tool":""" + Listing + "}", action, 1)!;
        var tool = ToolPlan.Parse(result.Tool!.ToJson());
        Assert.Equal("Inserat", tool.Name);
        Assert.Equal("title", tool.SuffixField);
        Assert.Equal(2, tool.Fields.Length);
        Assert.Equal(3, tool.Steps.Length);
        Assert.Equal("", tool.Steps[0].Value);
        Assert.Equal("", tool.Fields[0].Value);
    }

    [Theory]
    [InlineData("""{"name":"Test","steps":[]}""")]
    [InlineData("""{"name":"Test","script":"fetch()","steps":[{"effect":"focus","target":"Ort"}]}""")]
    [InlineData("""{"name":"Test","name":"Änderung","steps":[{"effect":"focus","target":"Ort"}]}""")]
    [InlineData("""{"name":"Test","fields":[null]}""")]
    [InlineData("""{"name":"Test","fields":[{"key":"constructor","label":"Titel","type":"text"}]}""")]
    [InlineData("""{"name":"Test","fields":[{"key":"a","label":"A","type":"text"},{"key":"a","label":"B","type":"text"}]}""")]
    [InlineData("""{"name":"Test","fields":[{"key":"a","label":"Zahl","type":"number","value":"1e8"}]}""")]
    [InlineData("""{"name":"Test","fields":[{"key":"a","label":"Zahl","type":"number"}],"suffixField":"a","suffix":"X"}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"click","target":"Veröffentlichen"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"fill","target":"Ort","value":"<img src=x>"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"fill","target":"Ort","value":"https://example.org"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"fill","target":"Ort","field":"missing"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"fill","target":"Ort"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"hide","target":"input[type=password]"}]}""")]
    [InlineData("""{"name":"Test","steps":[{"effect":"scroll","target":"main","value":"X"}]}""")]
    [InlineData("""{"name":"Test","suffix":"X","steps":[{"effect":"focus","target":"Ort"}]}""")]
    public void RejectsUnsupportedOrAmbiguousPlans(string code) =>
        Assert.Throws<AiException>(() => ToolPlan.Parse(code));

    [Fact]
    public void LimitsApplyToPlansAndAttachments()
    {
        var fields = Enumerable.Range(1, 17).Select(i => new { key = "a" + i, label = "A", type = "text" });
        var steps = Enumerable.Repeat(new { effect = "focus", target = "Ort" }, 25);
        Assert.Throws<AiException>(() => ToolPlan.Parse(JsonSerializer.Serialize(new { name = "X", fields })));
        Assert.Throws<AiException>(() => ToolPlan.Parse(JsonSerializer.Serialize(new { name = "X", steps })));
        var plan = ToolPlan.Parse(Listing);
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, new() { ["title"] = "Daten" }, [Photo], false));
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, new() { ["other"] = "X" }, null, true));
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, null, [Photo, Photo, Photo, Photo], true));
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, null, ["https://example.org/image.jpg"], true));
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, null, ["data:image/jpeg;base64,abc123"], true));
        Assert.Throws<AiException>(() => ToolInput.Prepare(plan, null, [Photo + new string('A', 530000)], true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhotosAreTypedInputPartsAndTextFallbackDoesNotClaimVision(bool account)
    {
        var data = ToolInput.Prepare(ToolPlan.Parse(Listing), new() { ["title"] = "Gitarre" }, [Photo, Photo], true);
        var prompt = AiPrompt.Build(new ConfigurationManager(), null, "assist", "Farbe?", "Seiteninhalt privat", true, data);
        Assert.DoesNotContain("Seiteninhalt privat", prompt.Request);
        Assert.DoesNotContain("Eigener Zusatz", prompt.FullText);
        Assert.DoesNotContain(Photo, prompt.FullText);
        Assert.Contains("Gitarre", prompt.Request);
        var parts = AiTransport.UserContent(prompt, account).AsArray();
        Assert.Equal(3, parts.Count);
        Assert.Equal(prompt.Request, parts[0]!["text"]!.ToString());
        Assert.Equal(account ? "input_image" : "image_url", parts[1]!["type"]!.ToString());
        Assert.Equal(Photo, account ? parts[2]!["image_url"]!.ToString() : parts[2]!["image_url"]!["url"]!.ToString());
        var payload = new JsonObject { [account ? "input" : "messages"] = new JsonArray(new JsonObject { ["content"] = parts }) };
        Assert.False(AiTransport.RemoveUnsupportedImages(payload, "invalid max_tokens"));
        Assert.True(AiTransport.RemoveUnsupportedImages(payload, "unsupported image input"));
        Assert.DoesNotContain("image/jpeg", payload.ToJsonString());
        Assert.Contains("imageWarning", payload.ToJsonString());
        Assert.False(AiTransport.RemoveUnsupportedImages(payload, "unsupported image input"));
    }

    [Fact]
    public void ImagesAloneAreValidButCannotFallBackToAnEmptyTextRequest()
    {
        var data = ToolInput.Prepare(ToolPlan.Parse(Listing), new() { ["title"] = "" }, [Photo, Photo], true);
        var prompt = AiPrompt.Build(new ConfigurationManager(), null, "assist", "", null, true, data);
        var parts = AiTransport.UserContent(prompt, false).AsArray();
        Assert.Equal(3, parts.Count);
        var payload = new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["content"] = parts }) };
        var error = Assert.Throws<AiException>(() => AiTransport.RemoveUnsupportedImages(payload, "unsupported image input"));
        Assert.Contains("bildfähiges Modell", error.Message);
        Assert.Equal(3, parts.Count);
    }

    [Fact]
    public void SuggestionsOnlyAddressExistingFieldsAndContainPlainText()
    {
        var plan = ToolPlan.Parse(Listing);
        var result = AiService.Parse("""{"text":"Schätzung","values":{"title":"Gitarre","price":"89,50"}}""", "assist", 7, plan)!;
        Assert.Equal("89.50", result.Values!["price"]);
        Assert.Throws<AiException>(() => AiService.Parse("""{"text":"X","values":{"other":"X"}}""", "assist", 7, plan));
        Assert.Throws<AiException>(() => AiService.Parse("""{"text":"X","values":{"title":"<script>"}}""", "assist", 7, plan));
        Assert.Throws<AiException>(() => AiService.Parse("""{"text":"X","values":{"price":"ab 100 €"}}""", "assist", 7, plan));
        Assert.Throws<AiException>(() => AiService.Parse("""{"text":"X","values":{},"steps":[]}""", "assist", 7, plan));
    }
}
