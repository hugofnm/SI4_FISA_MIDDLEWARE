using System.Collections.Concurrent;

namespace Polyveroo.SharedLibrary.Caching;

// Rôle : cache mémoire générique clé -> valeur avec expiration, pour éviter de rappeler les API externes.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : OrsClient [RoutingService] (cache des trajets ORS), JCDecauxProxyService (cache des contrats et stations JCDecaux).
// cache mémoire avec durée de validité (ttl), une erreur de factory n'est pas mise en cache
public class Cache<T>
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public T Get(string key, TimeSpan ttl, Func<T> factory)
    {
        if (_entries.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTimeOffset.UtcNow)
            return entry.Value;

        var value = factory();
        _entries[key] = new Entry(value, DateTimeOffset.UtcNow + ttl);
        return value;
    }

    public void Invalidate(string key) => _entries.TryRemove(key, out _);

    private record Entry(T Value, DateTimeOffset ExpiresAt);
}
