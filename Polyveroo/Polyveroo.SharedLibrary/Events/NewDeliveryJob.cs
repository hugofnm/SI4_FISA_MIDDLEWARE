namespace Polyveroo.SharedLibrary.Events;

// Utilise : aucune classe de SharedLibrary.
// Utilisée par : JobService (publié à la création d'une mission), JobEventPublisher (choix du topic NewDeliveryJob).
public record NewDeliveryJob
{
    public Guid JobId { get; init; }
}
