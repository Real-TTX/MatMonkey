using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MatMonkey.Web.Ai;

internal sealed record AiReply(string Text, int? Tokens, bool ImagesOmitted = false);

internal static class AiTransport
{
    internal const int OutputBudget = 16000;

    internal static async Task<List<AiModel>> ModelsAsync(IServiceProvider sp, AiTarget target, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var account = target.Profile.Provider == "ChatGPT";
            var body = await SendAsync(sp, target, account ? "models?client_version=1.0.0" : "models", null, null, timeout.Token);
            var models = ParseModels(body);
            if (models.Count == 0) throw new AiException("Keine Modelle gemeldet. Den Modellnamen von Hand eintragen.");
            return models;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException
            or InvalidOperationException and not AiException)
        {
            throw new AiException("Modellliste nicht verfügbar. Den Modellnamen von Hand eintragen.", 502);
        }
    }

    internal static List<AiModel> ParseModels(string body)
    {
        var root = JsonNode.Parse(body);
        var models = root as JsonArray ?? root?["data"] as JsonArray ?? root?["models"] as JsonArray;
        var list = new List<AiModel>();
        if (models == null) return list;
        foreach (var model in models.OfType<JsonObject>())
        {
            var id = model["id"]?.ToString() ?? model["slug"]?.ToString();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 160 || id.Any(char.IsControl) ||
                model["visibility"]?.ToString() is string visibility && visibility != "list") continue;
            var price = model["pricing"] as JsonObject;
            var free = model["free"]?.ToJsonString() == "true" || model["is_free"]?.ToJsonString() == "true" ||
                (IsZero(price?["prompt"]) && IsZero(price?["completion"]) &&
                 (price?["request"] == null || IsZero(price["request"])));
            list.Add(new AiModel(id, free));
        }
        return list.DistinctBy(m => m.Id).OrderBy(m => m.Id).ToList();

        static bool IsZero(JsonNode? n) => decimal.TryParse(n?.ToString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && value == 0;
    }

    internal static JsonNode UserContent(AiPrompt prompt, bool account)
    {
        if (prompt.Images.Count == 0) return JsonValue.Create(prompt.Request)!;
        var parts = new JsonArray(new JsonObject
        {
            ["type"] = account ? "input_text" : "text",
            ["text"] = prompt.Request
        });
        foreach (var image in prompt.Images)
        {
            parts.Add(account
                ? new JsonObject { ["type"] = "input_image", ["image_url"] = image }
                : new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = image } });
        }
        return parts;
    }

    internal static async Task<AiReply> AskAsync(IServiceProvider sp, AiTarget target, AiPrompt prompt,
        Func<string, Task> warn, CancellationToken ct)
    {
        var account = target.Profile.Provider == "ChatGPT";
        JsonObject request = account ? new()
        {
            ["model"] = target.Profile.Model,
            ["instructions"] = prompt.System,
            ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = UserContent(prompt, account) }),
            ["stream"] = true,
            ["store"] = false
        } : new()
        {
            ["model"] = target.Profile.Model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = prompt.System },
                new JsonObject { ["role"] = "user", ["content"] = UserContent(prompt, account) }),
            ["max_tokens"] = OutputBudget,
            ["temperature"] = 0.2,
            ["response_format"] = new JsonObject { ["type"] = "json_object" }
        };

        var body = await SendAsync(sp, target, account ? "responses" : "chat/completions", request, warn, ct, prompt.RequireImages);
        var omitted = prompt.Images.Count > 0 && UserMessage(request)?["content"] is not JsonArray;
        if (account) return ReadStream(body) with { ImagesOmitted = omitted };
        var json = JsonNode.Parse(body);
        var answer = (json?["choices"] as JsonArray)?.FirstOrDefault();
        var text = answer?["message"]?["content"]?.ToString();
        var finishReason = answer?["finish_reason"]?.ToString();
        if (string.IsNullOrWhiteSpace(text) || finishReason is "length" or "content_filter")
            throw new AiException(finishReason switch
            {
                "length" => "Das Modell hat das Token-Limit ausgeschöpft. Bitte die Anfrage kürzen.",
                "content_filter" => "Der Inhaltsfilter des Anbieters hat die Antwort blockiert.",
                _ => "Der Anbieter hat keine Antwort geliefert. Bitte Modell und Token-Limit prüfen."
            }, 502);
        return new AiReply(text, Usage(json), omitted);
    }

    internal static AiReply ReadStream(string body)
    {
        var text = new StringBuilder();
        foreach (var line in body.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            if (line.EndsWith("[DONE]", StringComparison.Ordinal)) break;
            var item = JsonNode.Parse(line[5..]);
            switch (item?["type"]?.ToString())
            {
                case "response.output_text.delta":
                    text.Append(item["delta"]?.ToString());
                    break;
                case "response.completed":
                    if (text.Length == 0 && item["response"]?["output"] is JsonArray output)
                    {
                        foreach (var message in output.OfType<JsonObject>())
                            if (message["content"] is JsonArray content)
                                foreach (var part in content.OfType<JsonObject>())
                                    if (part["type"]?.ToString() == "output_text") text.Append(part["text"]?.ToString());
                    }
                    if (string.IsNullOrWhiteSpace(text.ToString())) throw new AiException("ChatGPT hat keinen Text zurückgegeben.", 502);
                    return new AiReply(text.ToString(), Usage(item["response"]));
                case "response.failed" or "response.incomplete" or "error":
                    throw new AiException("ChatGPT konnte die Antwort nicht abschließen.", 502);
            }
        }
        throw new AiException("Die Verbindung zu ChatGPT wurde vor Ende der Antwort getrennt.", 502);
    }

    private static int? Usage(JsonNode? item) =>
        int.TryParse(item?["usage"]?["total_tokens"]?.ToString(), out var tokens) && tokens > 0 ? tokens : null;

    private static async Task<string> SendAsync(IServiceProvider sp, AiTarget target, string path, JsonObject? payload,
        Func<string, Task>? warn, CancellationToken ct, bool requireImages = false)
    {
        using var client = sp.GetRequiredService<IHttpClientFactory>().CreateClient(AiSetup.Client);
        var profile = target.Profile;
        var account = profile.Provider == "ChatGPT";
        var address = account ? AiProfiles.Templates["ChatGPT"].Address : AiProfiles.CheckAddress(profile.Address);
        string? refusedToken = null;
        int transient = 0;
        while (true)
        {
            using var request = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post, $"{address}/{path}");
            if (payload != null) request.Content = JsonContent.Create(payload);
            if (account)
            {
                if (payload != null) request.Headers.Accept.ParseAdd("text/event-stream");
                await ChatGptAccount.AuthorizeAsync(client, sp.GetRequiredService<AiVault>(), profile, request, ct, refusedToken);
            }
            else if (!string.IsNullOrEmpty(target.Key))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", target.Key);
            }

            try
            {
                using var response = await client.SendAsync(request, ct);
                var status = (int)response.StatusCode;
                var body = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode)
                {
                    if (request.Headers.Authorization?.Parameter is { Length: >= 8 } secret && body.Contains(secret, StringComparison.Ordinal))
                        throw new AiException("Die Antwort enthielt Zugangsdaten und wurde verworfen.", 502);
                    return body;
                }
                if (status == 401 && account && refusedToken == null)
                {
                    refusedToken = request.Headers.Authorization?.Parameter;
                    continue;
                }

                if (status is 400 or 422 or 502 && payload != null && RemoveUnsupportedImages(payload, body))
                {
                    if (requireImages)
                        throw new AiException("Das aktive Modell hat die Bilder abgelehnt. Wähle ein bildfähiges Modell.", 502);
                    if (warn != null) await warn("Anbieter hat Bilder abgelehnt. Neuer Versuch nur mit Text.");
                    continue;
                }

                if (status is 400 or 422 && payload != null && !account && Adjust(payload, body) is { } change)
                {
                    if (warn != null) await warn(change);
                    continue;
                }

                if (status is not (408 or 429 or >= 500) || transient >= 2)
                    throw new AiException($"Anbieter hat die Anfrage abgelehnt (HTTP {status}). Zugang und Modell prüfen.", 502);
            }
            catch (HttpRequestException) when (transient < 2)
            {
                // Retry brief transport interruptions only. A rejection is never sent to another provider.
            }

            if (warn != null) await warn("Anbieter vorübergehend nicht erreichbar. Neuer Versuch.");
            await Task.Delay(TimeSpan.FromMilliseconds(500 * (1 << transient++)), ct);
        }
    }

    private static JsonObject? UserMessage(JsonObject payload) =>
        ((payload["messages"] ?? payload["input"]) as JsonArray)?.LastOrDefault() as JsonObject;

    internal static bool RemoveUnsupportedImages(JsonObject payload, string details)
    {
        var message = UserMessage(payload);
        if (message?["content"] is not JsonArray parts || parts.Count < 2) return false;
        var error = details.ToLowerInvariant();
        if (!(error.Contains("image") || error.Contains("vision") || error.Contains("bilder")) ||
            !(error.Contains("support") || error.Contains("unsupported") || error.Contains("not allowed") ||
              error.Contains("invalid") || error.Contains("unterstützt"))) return false;
        var request = JsonNode.Parse(parts[0]!["text"]!.GetValue<string>())!.AsObject();
        if (string.IsNullOrWhiteSpace(request["instruction"]?.ToString()) &&
            request["values"]?.AsObject().Any(field => !string.IsNullOrWhiteSpace(field.Value?.ToString())) != true)
            throw new AiException("Das aktive Modell hat die Bilder abgelehnt. Wähle ein bildfähiges Modell oder ergänze Textangaben.", 502);
        request["images"] = 0;
        request["imageWarning"] = "Die Fotos konnten nicht verarbeitet werden. Nutze nur die Textangaben. Fehlen diese, gib leere values zurück.";
        message["content"] = request.ToJsonString();
        return true;
    }

    internal static string? Adjust(JsonObject payload, string details)
    {
        var error = details.ToLowerInvariant();
        if (error.Contains("temperature") && payload.Remove("temperature")) return "Weiter ohne temperature.";
        if ((error.Contains("json") || error.Contains("response_format")) && payload.Remove("response_format"))
            return "Weiter ohne JSON-Modus.";
        if (error.Contains("max_tokens") && payload.Remove("max_tokens"))
        {
            payload["max_completion_tokens"] = OutputBudget;
            return "Weiter mit max_completion_tokens.";
        }
        if (error.Contains("max_completion_tokens") && payload.Remove("max_completion_tokens"))
            return "Weiter mit dem Token-Limit des Anbieters.";
        return null;
    }
}
