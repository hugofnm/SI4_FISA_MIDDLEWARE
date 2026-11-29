namespace Polyveroo.SharedLibrary.Events;

// Utilise : aucune classe de SharedLibrary.
// Utilisée par : TrackingService (publié sur le topic de suivi à la livraison) ; TrackingClient (fin du suivi à la réception).
public record DeliveryCompleted
{
    public Guid FollowId { get; init; }
}
