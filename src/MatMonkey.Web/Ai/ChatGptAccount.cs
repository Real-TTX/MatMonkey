using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MatMonkey.Web.Ai;

internal sealed class DeviceSession
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    internal DeviceCode? Pending { get; set; }
}

internal sealed record DeviceCode(string Id, string Code, long Actor, DateTimeOffset Expires, int Interval, DateTimeOffset NextPoll)
{
    public override string ToString() => "Device code";
}

internal sealed record Credentials(string Access, string Refresh, string? Account, DateTimeOffset Expires)
{
    public override string ToString() => "ChatGPT";
}

/// <summary>Device flow and Responses headers based on MatAi's ChatGptAccount. One account per vault handle.</summary>
internal static class ChatGptAccount
{
    private const string Issuer = "https://auth.openai.com";
    private const string DeviceUrl = Issuer + "/api/accounts/deviceauth";
    internal const string VerificationUrl = Issuer + "/codex/device";
    private const string ClientId = "app_EMoamEEZ73f0CkXaXp7hrann"; // Public OAuth identifier of the Codex client.

    internal static async Task<string?> SignInAsync(IServiceProvider sp, ClaimsPrincipal user, long id, bool start, CancellationToken ct)
    {
        var actor = AiStore.RequireUser(user, admin: true);
        var profile = await AiProfiles.GetAsync(sp, user, id, ct);
        if (profile.Provider != "ChatGPT") throw new AiException("Bitte ein ChatGPT-Profil auswählen.");
        var vault = sp.GetRequiredService<AiVault>();
        var session = vault.Session(profile);
        await session.Gate.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var client = sp.GetRequiredService<IHttpClientFactory>().CreateClient(AiSetup.Client);
            var now = DateTimeOffset.UtcNow;
            if (start)
            {
                using var response = await client.PostAsJsonAsync(DeviceUrl + "/usercode", new { client_id = ClientId }, timeout.Token);
                if (!response.IsSuccessStatusCode) throw new AiException($"Kein Gerätecode verfügbar (HTTP {(int)response.StatusCode}).");
                var body = await response.Content.ReadFromJsonAsync<JsonObject>(timeout.Token);
                var code = body?["user_code"]?.ToString() ?? body?["usercode"]?.ToString();
                var device = body?["device_auth_id"]?.ToString();
                if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(device))
                    throw new AiException("Die Anmeldung lieferte keinen gültigen Gerätecode.");
                var wait = int.TryParse(body?["interval"]?.ToString(), out var seconds) ? Math.Clamp(seconds, 3, 900) : 5;
                session.Pending = new DeviceCode(device, code, actor, now.AddMinutes(15), wait, now.AddSeconds(wait));
                return code;
            }

            var pending = session.Pending;
            if (pending == null || pending.Actor != actor || pending.Expires <= now)
                throw new AiException("Die Anmeldung ist abgelaufen. Einen neuen Code anfordern.");
            if (pending.NextPoll > now) return pending.Code;

            session.Pending = pending with { NextPoll = now.AddSeconds(pending.Interval) };
            using var poll = await client.PostAsJsonAsync(DeviceUrl + "/token",
                new { device_auth_id = pending.Id, user_code = pending.Code }, timeout.Token);
            if ((int)poll.StatusCode is 403 or 404 or 429) return pending.Code;
            if (!poll.IsSuccessStatusCode) throw new AiException($"Anmeldung abgelehnt (HTTP {(int)poll.StatusCode}).");
            var result = await poll.Content.ReadFromJsonAsync<JsonObject>(timeout.Token);
            var authCode = result?["authorization_code"]?.ToString();
            var verifier = result?["code_verifier"]?.ToString();
            if (string.IsNullOrEmpty(authCode) || string.IsNullOrEmpty(verifier))
                throw new AiException("Ungültige Antwort bei der Anmeldung.");

            await ExchangeAsync(client, vault, profile, new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = authCode,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = Issuer + "/deviceauth/callback"
            }, null);
            session.Pending = null;
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            throw new AiException("ChatGPT antwortet gerade nicht. Anmeldung erneut versuchen.", 502);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    internal static async Task DisconnectAsync(IServiceProvider sp, ClaimsPrincipal user, long id, CancellationToken ct)
    {
        var profile = await AiProfiles.GetAsync(sp, user, id, ct);
        if (profile.Provider != "ChatGPT") throw new AiException("Kein ChatGPT-Profil.");
        await sp.GetRequiredService<AiVault>().DeleteAsync(profile);
    }

    internal static async Task AuthorizeAsync(HttpClient client, AiVault vault, AiProfile profile, HttpRequestMessage request,
        CancellationToken ct, string? refusedToken = null)
    {
        var session = vault.Session(profile);
        await session.Gate.WaitAsync(ct);
        try
        {
            var raw = await vault.ReadAsync(profile, ct);
            if (raw is null || JsonSerializer.Deserialize<Credentials>(raw) is not { } tokens)
                throw new AiException("Bitte zuerst das ChatGPT-Profil neu verbinden.", 503);

            if (tokens.Expires <= DateTimeOffset.UtcNow.AddMinutes(2) || refusedToken == tokens.Access)
            {
                tokens = await ExchangeAsync(client, vault, profile, new()
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = tokens.Refresh
                }, tokens);
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Access);
            if (!string.IsNullOrEmpty(tokens.Account))
                request.Headers.Add("ChatGPT-Account-ID", tokens.Account);
            request.Headers.Add("originator", "matmonkey");
            request.Headers.Add("OpenAI-Beta", "responses=experimental");
        }
        finally
        {
            session.Gate.Release();
        }
    }

    private static async Task<Credentials> ExchangeAsync(HttpClient client, AiVault vault, AiProfile profile,
        Dictionary<string, string> form, Credentials? previous)
    {
        // Do not cancel or retry a rotating token exchange when the initiating browser goes away.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        form["client_id"] = ClientId;
        using var content = new FormUrlEncodedContent(form);
        using var response = await client.PostAsync(Issuer + "/oauth/token", content, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new AiException($"ChatGPT-Verbindung fehlgeschlagen (HTTP {(int)response.StatusCode}). Bitte erneut anmelden.", 502);

        var body = await response.Content.ReadFromJsonAsync<JsonObject>(timeout.Token);
        string? access = body?["access_token"]?.ToString(), refresh = body?["refresh_token"]?.ToString() ?? previous?.Refresh;
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh))
            throw new AiException("Anmeldung unvollständig. Bitte erneut anmelden.", 502);

        var claims = Claims(access);
        var auth = claims?["https://api.openai.com/auth"] ?? Claims(body?["id_token"]?.ToString())?["https://api.openai.com/auth"];
        var account = auth?["chatgpt_account_id"]?.ToString() ?? previous?.Account;
        var expires = long.TryParse(claims?["exp"]?.ToString(), out var exp)
            ? DateTimeOffset.FromUnixTimeSeconds(exp)
            : DateTimeOffset.UtcNow.AddSeconds(int.TryParse(body?["expires_in"]?.ToString(), out var ttl) ? ttl : 1800);
        var tokens = new Credentials(access, refresh, account, expires);
        await vault.WriteAsync(profile, JsonSerializer.Serialize(tokens));
        return tokens;
    }

    // Only metadata for the outgoing request. Never used for MatMonkey identity or permission decisions.
    private static JsonObject? Claims(string? token)
    {
        if (token?.Split('.') is not [_, var payload, _]) return null;
        try
        {
            return JsonNode.Parse(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(payload)) as JsonObject;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}
