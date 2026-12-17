using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace MatMonkey.Web.Ai;

/// <summary>The DB contains a random handle only. Keep this directory and the key ring out of every backup.</summary>
internal sealed class AiVault(IConfiguration config, IDataProtectionProvider protection)
{
    private readonly string _directory = Path.Combine(config["DataPath"] ?? "App_Data", "vault");
    private readonly ConcurrentDictionary<Guid, DeviceSession> _sessions = new();

    internal DeviceSession Session(AiProfile profile) => _sessions.GetOrAdd(profile.Token, _ => new DeviceSession());

    private string FileName(AiProfile profile) => Path.Combine(_directory, $"{profile.Token:N}.credential");

    private IDataProtector Protector(AiProfile profile) =>
        protection.CreateProtector("MatMonkey.Ai.v1", profile.Token.ToString("N"), profile.Provider, profile.Address);

    internal bool Exists(AiProfile profile) => File.Exists(FileName(profile));

    internal async Task<string?> ReadAsync(AiProfile profile, CancellationToken ct)
    {
        if (!Exists(profile)) return null;
        try
        {
            return Protector(profile).Unprotect(await File.ReadAllTextAsync(FileName(profile), ct));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IOException)
        {
            throw new AiException("Zugangsdaten nicht lesbar. Bitte das Profil neu verbinden.", 503);
        }
    }

    internal async Task WriteAsync(AiProfile profile, string value)
    {
        Directory.CreateDirectory(_directory);
        var target = FileName(profile);
        var temp = Path.Combine(_directory, Path.GetRandomFileName());
        try
        {
            // Complete the rotation even if the request has gone away.
            await File.WriteAllTextAsync(temp, Protector(profile).Protect(value), CancellationToken.None);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal async Task DeleteAsync(AiProfile profile)
    {
        var session = Session(profile);
        await session.Gate.WaitAsync();
        try
        {
            session.Pending = null;
            File.Delete(FileName(profile));
            _sessions.TryRemove(profile.Token, out _);
        }
        finally
        {
            session.Gate.Release();
        }
    }
}
