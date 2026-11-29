namespace Polyveroo.SharedLibrary.Events;

// Rôle : événement ActiveMQ : le livreur a récupéré le colis.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : TrackingService (publié sur le topic de suivi quand le colis est récupéré).
public record DeliveryPickedUp
{
    public Guid FollowId { get; init; }
}
