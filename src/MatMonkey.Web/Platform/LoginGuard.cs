using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace MatMonkey.Web.Platform;

// Per-instance state. No addresses or attempted names in PostgreSQL.
internal sealed class LoginGuard : IDisposable
{
    private readonly MemoryCache _attempts = new(new MemoryCacheOptions { SizeLimit = 10_000 });
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    internal bool CanTry(HttpContext http, string name)
    {
        var address = AddressKey(http);
        lock (_attempts)
        {
            if (_attempts.Get<int>(address) >= 30 || _attempts.Get<int>(AccountKey(address, name)) >= 5)
                return false;

            Increment(address, TimeSpan.FromMinutes(1));
            return true;
        }
    }

    internal async Task FailedAsync(HttpContext http, string name)
    {
        var key = AccountKey(AddressKey(http), name);
        lock (_attempts)
            Increment(key, TimeSpan.FromMinutes(5));

        await Task.Delay(TimeSpan.FromMilliseconds(450), http.RequestAborted);
    }

    internal void Reset(HttpContext http, string name) =>
        _attempts.Remove(AccountKey(AddressKey(http), name));

    private void Increment(string key, TimeSpan window) =>
        _attempts.Set(key, _attempts.Get<int>(key) + 1,
            new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = window });

    private string AddressKey(HttpContext http) =>
        Digest($"address|{DateTime.UtcNow:yyyyMMdd}|{http.Connection.RemoteIpAddress}");

    private string AccountKey(string address, string name) =>
        Digest($"pair|{address}|{name.ToUpperInvariant()}");

    private string Digest(string value) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(value)));

    public void Dispose() => _attempts.Dispose();
}
