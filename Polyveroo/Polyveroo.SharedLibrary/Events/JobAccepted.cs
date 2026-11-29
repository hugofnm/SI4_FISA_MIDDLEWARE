namespace Polyveroo.SharedLibrary.Events;

// Rôle : événement ActiveMQ : un livreur a accepté la mission, donne le followId pour le suivi.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : JobService (publié quand un livreur accepte), JobEventPublisher (choix du topic JobAccepted) ;
// TrackingClient (récupère le followId pour suivre la livraison).
public record JobAccepted
{
    public Guid JobId { get; init; }
    public Guid DriverId { get; init; }
    public Guid FollowId { get; init; }
}
