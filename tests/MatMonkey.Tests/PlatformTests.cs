using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Http;

namespace MatMonkey.Tests;

public sealed class PlatformTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void ContractUsesRealMatUiIconsAndOptionalServices(string language)
    {
        var sprite = Path.Combine(AppContext.BaseDirectory, "../../../../../src/MatMonkey.Web/wwwroot/matui/matui-icons.svg");
        var description = MatPlatformBuilder.Build(MonkeyPlatform.Describe, language);
        Assert.Empty(MatPlatformValidator.Validate(description, MatPlatformValidator.ReadSprite(sprite)));
        Assert.Equal("matmonkey", description.App.Id);
        Assert.Equal(["identity.oidc", "mail.smtp", "ai.openai"], description.Consumes.Select(c => c.Capability));
        Assert.All(description.Consumes, c => Assert.True(c.Optional));
        Assert.Equal(["admin", "member"], description.Roles!.Select(r => r.Key));
    }

    [Fact]
    public async Task AdminCookieIsNotAPlatformCredential()
    {
        var settings = new MatPlatformSettings { AppId = "matmonkey", ApiKey = Guid.NewGuid().ToString() };
        var access = new MatApiAccess(settings);
        var http = new DefaultHttpContext { User = Principal("Admin") };
        Assert.Null(await access.AuthenticateAsync(http));
        http.Request.Headers[MatApiAccess.HeaderName] = settings.ApiKey;
        Assert.Equal("api-key", await access.AuthenticateAsync(http));
    }

    [Fact]
    public async Task TestMailRejectsMembersAndHeaderInjectionBeforeConnecting()
    {
        var smtp = new MatSmtpSettings { Host = "127.0.0.1", FromAddress = "server@example.invalid" };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            PlatformMail.SendTestAsync(Principal("Member"), smtp, "test@example.invalid", CancellationToken.None));
        var error = await PlatformMail.SendTestAsync(Principal("Admin"), smtp,
            "test@example.invalid\r\nBcc: other@example.invalid", CancellationToken.None);
        Assert.Contains("E-Mail-Adresse", error);
    }

    [Fact]
    public async Task TestMailReachesAnIsolatedSmtpListener()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var smtp = new MatSmtpSettings
        {
            Host = "127.0.0.1",
            Port = ((IPEndPoint)server.LocalEndpoint).Port,
            FromAddress = "server@example.invalid"
        };
        var conversation = AcceptMailAsync(server, deadline.Token);
        Assert.Null(await PlatformMail.SendTestAsync(Principal("Admin"), smtp, "test@example.invalid", deadline.Token));
        var transcript = await conversation;
        Assert.Contains("MAIL FROM:<server@example.invalid>", transcript);
        Assert.Contains("RCPT TO:<test@example.invalid>", transcript);
        Assert.Contains("Testnachricht", transcript);
    }

    private static ClaimsPrincipal Principal(string role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));

    private static async Task<string> AcceptMailAsync(TcpListener server, CancellationToken ct)
    {
        using var socket = await server.AcceptTcpClientAsync(ct);
        await using var stream = socket.GetStream();
        using var input = new StreamReader(stream);
        await using var output = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
        await output.WriteLineAsync("220 localhost");
        var received = new StringBuilder();
        var inMessage = false;
        while (await input.ReadLineAsync(ct) is { } line)
        {
            received.AppendLine(line);
            if (inMessage && line != ".")
                continue;
            inMessage = line == "DATA";
            await output.WriteLineAsync(line switch
            {
                "DATA" => "354 Enter message",
                "QUIT" => "221 Goodbye",
                _ => "250 OK"
            });
            if (line == "QUIT")
                break;
        }
        return received.ToString();
    }
}
