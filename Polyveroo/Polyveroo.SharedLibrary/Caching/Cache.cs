using System.Collections.Concurrent;

namespace Polyveroo.SharedLibrary.Caching;

// cache mémoire générique pour les requêtes répétitives (API externes)
// une instance par type de donnée, à enregistrer en singleton
public class Cache<T>
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    // renvoie la valeur en cache si elle a moins de ttl, sinon appelle factory et la stocke
    // si factory lève une exception rien n'est stocké (on ne garde pas une erreur en cache)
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
