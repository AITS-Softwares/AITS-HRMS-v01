using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Erp_Aits.Services;

// One shared cache per application process. Writes advance the scope version so
// an older in-flight read cannot repopulate the current cache after a save.
public sealed class ErpNextReadCache(IMemoryCache cache)
{
    private readonly ConcurrentDictionary<string, long> _versions = new();
    private readonly SemaphoreSlim[] _locks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public void Invalidate(string scope) => _versions.AddOrUpdate(scope, 1, (_, version) => version + 1);

    public async Task<string> ReadAsync(string scope, string request, Func<Task<string>> fetch, TimeSpan lifetime)
    {
        var version = _versions.GetOrAdd(scope, 0);
        var key = $"erp-performance:{scope}:{version}:{request}";
        if (cache.TryGetValue(key, out string? value)) return value!;
        var gate = _locks[(int)((uint)StringComparer.Ordinal.GetHashCode(key) % (uint)_locks.Length)];
        await gate.WaitAsync();
        try
        {
            if (cache.TryGetValue(key, out value)) return value!;
            value = await fetch();
            cache.Set(key, value, lifetime);
            return value;
        }
        finally { gate.Release(); }
    }
}
