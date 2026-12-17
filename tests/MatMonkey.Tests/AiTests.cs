using System.Security.Claims;
using System.Text.Json.Nodes;
using MatMonkey.Web.Ai;
using Microsoft.Extensions.Configuration;

namespace MatMonkey.Tests;

public sealed class AiTests
{
    [Fact]
    public void NoAnonymousAccessOrMemberAdministration()
    {
        Assert.Throws<UnauthorizedAccessException>(() => AiStore.RequireUser(new ClaimsPrincipal()));
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "17")], "test"));
        Assert.Equal(17, AiStore.RequireUser(user));
        Assert.Throws<UnauthorizedAccessException>(() => AiStore.RequireUser(user, admin: true));
    }

    [Fact]
    public void PromptOrderAndConsentAreEnforcedInCode()
    {
        var config = new ConfigurationManager { ["Ai:OperatorInstruction"] = "RULE", ["Ai:Actions:text"] = "ACTION" };
        var prompt = AiPrompt.Build(config, "SITE", "text", "Frage", "Geheim", false);
        Assert.StartsWith("RULE\n\nACTION\n\nSITE\n\n", prompt.FullText);
        Assert.DoesNotContain("Geheim", prompt.FullText);
        var allowed = AiPrompt.Build(config, "", "text", "Frage", "Geheim", true);
        Assert.Contains("Geheim", allowed.Request);
        Assert.Contains(AiService.DefaultInstruction, allowed.System);
        Assert.Throws<AiException>(() => AiPrompt.Build(config, "", "exec", "Frage", null, false));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("script")]
    public void JsonModeIsExplicitInUserInputEvenWithoutContext(string action)
    {
        var prompt = AiPrompt.Build(new ConfigurationManager(), null, action, "Kurze Antwort", null, false);
        var input = JsonNode.Parse(prompt.Request)!;
        Assert.Equal("JSON", input["responseFormat"]?.GetValue<string>());
        Assert.Equal("Kurze Antwort", input["instruction"]?.GetValue<string>());
        Assert.EndsWith(prompt.Request, prompt.FullText);
    }

    [Theory]
    [InlineData("""{"text":"<script>x()</script>"}""")]
    [InlineData("""{"text":"<svg onload='x()'/>"}""")]
    [InlineData("""{"text":"javascript:alert(42)"}""")]
    [InlineData("""{"text":"Verweis auf https://example.org"}""")]
    [InlineData("""{"text":"Ja","script":"evil()"}""")]
    [InlineData("""{"text":" "}""")]
    public void RefusesActiveOrUnexpectedOutput(string answer) =>
        Assert.Throws<AiException>(() => AiService.Parse(answer, "text", 7));

    [Theory]
    [InlineData("body")]
    [InlineData("main .title")]
    [InlineData("#top > div.title.large")]
    [InlineData(".header>span")]
    public void AllowedSelectorsRemainData(string selector)
    {
        var result = AiService.Parse($$"""{"effect":"hide","text":"Ausblenden","selector":"{{selector}}",}""", "script", 29);
        Assert.Equal(new AiResult("Ausblenden", "hide", selector, 29), result);
    }

    [Theory]
    [InlineData("button:has(input)")]
    [InlineData("a[href]")]
    [InlineData(".title,body")]
    [InlineData("div');alert('x")]
    [InlineData("*")]
    public void RefusesUnsupportedSelectors(string selector) => Assert.Throws<AiException>(() =>
        AiService.Parse($$"""{"effect":"hide","text":"Ausblenden","selector":"{{selector}}"}""", "script", 7));

    [Fact]
    public void ModelListNeedsAnExplicitPrice()
    {
        var models = AiTransport.ParseModels("""
            {"data":[{"id":"basic:free"},{"id":"priced","pricing":{"prompt":"0","completion":"0.00"}},
                {"id":"unknown","pricing":{"prompt":"0"}},{"id":"extra","pricing":{"prompt":"0","completion":"0","request":"1"}}]}
            """);
        Assert.Equal(4, models.Count);
        Assert.Equal("priced", Assert.Single(models, m => m.Free).Id);
    }

    [Fact]
    public void UnsupportedArgumentsOnlyChangeOnce()
    {
        var payload = new JsonObject { ["max_tokens"] = 16000, ["temperature"] = 0.1, ["response_format"] = "test" };
        Assert.NotNull(AiTransport.Adjust(payload, "replace max_tokens"));
        Assert.Equal(16000, (int)payload["max_completion_tokens"]!);
        Assert.Null(AiTransport.Adjust(payload, "replace max_tokens"));
        Assert.NotNull(AiTransport.Adjust(payload, "no temperature"));
        Assert.NotNull(AiTransport.Adjust(payload, "no json mode"));
        Assert.NotNull(AiTransport.Adjust(payload, "no max_completion_tokens"));
        Assert.Empty(payload);
    }

    [Fact]
    public void ChatGptRequiresACompletedStream()
    {
        var answer = AiTransport.ReadStream("""
            data: {"type":"response.output_text.delta","delta":"a"}

            data: {"type":"response.output_text.delta","delta":"b"}
            data: {"type":"response.completed","response":{"usage":{"total_tokens":32}}}
            data: [DONE]
            """);
        Assert.Equal(new AiReply("ab", 32), answer);
        Assert.Throws<AiException>(() => AiTransport.ReadStream("""data: {"type":"response.output_text.delta","delta":"a"}"""));
    }

    [Theory]
    [InlineData("file:///data")]
    [InlineData("https://test:password@example.org")]
    [InlineData("https://example.org?token=example")]
    [InlineData("data:text/html,test")]
    public void NoSecretsInUrls(string uri) => Assert.Throws<AiException>(() => AiProfiles.CheckAddress(uri));
}
