using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Events;

// Rôle : événement ActiveMQ : le livreur n'a pas pu livrer, avec le motif.
// Utilise : FailureReason (motif de l'échec).
// Utilisée par : TrackingService (publié quand le livreur signale un échec) ; TrackingClient (fin du suivi à la réception).
public record DeliveryFailed
{
    public Guid FollowId { get; init; }
    public FailureReason Reason { get; init; }
}
