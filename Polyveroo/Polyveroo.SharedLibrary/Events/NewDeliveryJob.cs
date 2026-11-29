namespace Polyveroo.SharedLibrary.Events;

// Rôle : événement ActiveMQ : une nouvelle mission est disponible pour les livreurs.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : JobService (publié à la création d'une mission), JobEventPublisher (choix du topic NewDeliveryJob).
public record NewDeliveryJob
{
    public Guid JobId { get; init; }
}
