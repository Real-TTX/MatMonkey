using System.Text.Json;
using MatMonkey.Web.Ai;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;

namespace MatMonkey.Web.Platform;

// MatDock can receive the same binding as a Mattiverse installation without
// writing the provider's cleartext key to the Compose project or environment.
internal sealed class MatAiBinding(IConfiguration configuration, IDataProtectionProvider protection)
{
    private readonly string _file = Path.Combine(configuration["DataPath"] ?? "App_Data", "vault", "ai.openai");
    private readonly IDataProtector _protector = protection.CreateProtector("MatMonkey.Mattiverse.ai.openai.v1");

    public MatBindings Resolve(MatBindingStore store)
    {
        if (!File.Exists(_file) || MatCapabilities.Of(MatCapabilities.AiOpenAi).Values
                .Any(v => !string.IsNullOrWhiteSpace(configuration[v.Variable])))
            return new MatBindings(configuration, store);

        var values = Read(_protector.Unprotect(File.ReadAllText(_file)));
        var local = new ConfigurationBuilder().AddConfiguration(configuration).AddInMemoryCollection(values).Build();
        return new MatBindings(local, store);
    }

    // Only the deployment command can import the result of the broker. No
    // request handler or admin form ever handles the provider's platform key.
    public async Task InstallAsync(string json)
    {
        var values = Read(json);
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temporary = Path.Combine(directory.FullName, Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(temporary, _protector.Protect(JsonSerializer.Serialize(values)));
            File.Move(temporary, _file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static Dictionary<string, string?> Read(string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
        if (values == null || values.Keys.Any(k => k is not ("MATAI_URL" or "MATAI_KEY" or "MATAI_MODEL")) ||
            values.GetValueOrDefault("MATAI_KEY") is not { Length: > 0 and <= 4096 } key ||
            key.Any(c => c is < '!' or > '~') ||
            values.GetValueOrDefault("MATAI_MODEL") is { } model &&
                (model.Length > 160 || model.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._:-".Contains(c))))
            throw new InvalidDataException("Ungültige MatAi-Verbindung.");
        values["MATAI_URL"] = AiProfiles.CheckAddress(values.GetValueOrDefault("MATAI_URL"));
        return values;
    }
}
