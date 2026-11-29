using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

// Rôle : l'état de suivi d'une livraison vu par le client (statut, position et nom du livreur).
// Utilise : JobStatus (statut de la mission), Position (position du livreur).
// Utilisée par : ITrackingService (retour de GetDeliveryStatus) ; TrackingService (le construit), Ps7Client [passerelle].
public class DeliveryStatus
{
    public Guid FollowId { get; set; }
    public JobStatus Status { get; set; }
    public Position Position { get; set; } = new();
    public string? DriverName { get; set; }
}
