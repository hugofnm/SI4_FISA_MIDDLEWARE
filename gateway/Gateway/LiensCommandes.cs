using System.Collections.Concurrent;

namespace Gateway;

// mission PS7 -> commande COO, PS7 ne connait pas les commandes
// en mémoire : perdu si on relance la passerelle (les statuts ne remontent plus au COO pour les anciennes)
public sealed class LiensCommandes
{
    private readonly ConcurrentDictionary<Guid, Guid> _commandes = new();

    public void Lier(Guid jobId, Guid orderId) => _commandes[jobId] = orderId;

    public Guid? Commande(Guid jobId) => _commandes.TryGetValue(jobId, out var orderId) ? orderId : null;
}
