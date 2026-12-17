using System.Text.Json;
using MatMonkey.Web.Ai;
using MatMonkey.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace MatMonkey.Tests;

public sealed class MatAiBindingTests
{
    [Fact]
    public async Task BrokerKeySurvivesRestartAndIsRedactedInConnections()
    {
        var temp = Directory.CreateTempSubdirectory("monkey-binding-");
        try
        {
            var config = new ConfigurationManager { ["DataPath"] = temp.FullName };
            var protection = new EphemeralDataProtectionProvider();
            var options = new MatPlatformOptions(MonkeyPlatform.Describe);
            var store = new MatBindingStore(options, protection);
            var broker = new MatAiBinding(config, protection);
            const string address = "https://gateway.example/v1";
            const string secret = "local-test-key";
            Assert.False((await broker.Resolve(store).GetAsync("ai.openai")).IsBound);
            await broker.InstallAsync(JsonSerializer.Serialize(new { MATAI_URL = address, MATAI_KEY = secret }));
            await Assert.ThrowsAsync<InvalidDataException>(() => broker.InstallAsync("""{"MATAI_KEY":"x","Unexpected":"x"}"""));
            await Assert.ThrowsAsync<AiException>(() => broker.InstallAsync("""{"MATAI_URL":"file:///x","MATAI_KEY":"x"}"""));
            Assert.DoesNotContain(secret, await File.ReadAllTextAsync(Path.Combine(temp.FullName, "vault", "ai.openai")));
            var bindings = new MatAiBinding(config, protection).Resolve(store);
            var relay = await bindings.GetAsync(MatCapabilities.AiOpenAi);
            Assert.Equal(secret, relay.Key);
            Assert.Equal(address, relay.ServerUrl);
            Assert.Null(config["MATAI_KEY"]);
            var view = await new MatConnections(options, new MatPlatformSettings { AppId = "matmonkey" }, bindings, store, []).ViewAsync("de");
            var connection = Assert.Single(view.Uses, use => use.Capability == MatCapabilities.AiOpenAi);
            Assert.Equal(MatBindingSource.Variables, connection.Source);
            Assert.Contains(connection.Values, v => v.Key == "key" && v.Value is MatSecret { IsSet: true });
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(view));

            // A different address must never inherit the old key.
            config["MATAI_URL"] = "https://other.example/v1";
            Assert.False((await broker.Resolve(store).GetAsync("ai.openai")).IsBound);
            config["MATAI_KEY"] = "replacement";
            Assert.Equal("replacement", (await broker.Resolve(store).GetAsync("ai.openai")).Key);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
