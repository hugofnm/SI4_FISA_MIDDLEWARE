using System.Collections.Concurrent;
using CoreWCF;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.TrackingService;

public sealed class TrackingService(ITrackingDependencies dependencies, ITrackingEventPublisher publisher, ILogger<TrackingService> logger) : ITrackingService
{
    // un verrou par livreur : ses positions et la fin de ses livraisons restent dans l'ordre
    // (pas de position publiée après la fin), mais deux livreurs différents ne s'attendent plus.
    // un objet par livreur déjà vu, ça reste petit
    private readonly ConcurrentDictionary<Guid, object> _driverLocks = new();

    // état de la livraison avec la position et le nom du livreur. Appelée par le COO à l'ouverture du suivi, lors des changements d'étape et après une reconnexion.
    public DeliveryStatus GetDeliveryStatus(Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        // simple lecture, pas besoin de verrou
        DeliveryStatus? result = null;
        Execute(() =>
        {
            var job = dependencies.GetJob(followId);
            if (job.DriverId is null || job.DriverId == Guid.Empty)
                throw new FaultException("Aucun livreur n'est associé à cette mission.");
            var driver = dependencies.GetDriver(job.DriverId.Value);
            result = new DeliveryStatus { FollowId = followId, Status = job.Status, Position = driver.Position, DriverName = driver.Name };
        });
        return result!;
    }

    // enregistre la position du livreur et la publie à tous ses clients en cours. Appelée pendant que le livreur roule (après « Partir vers le restaurant » / « Partir vers le client »)
    public void UpdatePosition(Guid followId, Position position)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        var errors = position?.Validate("position") ?? ["La position est obligatoire."];
        if (errors.Count > 0) throw new FaultException(string.Join(" ", errors));
        WithDriverLock(followId, job =>
        {
            EnsureActive(job);
            if (job.DriverId is null || job.DriverId == Guid.Empty) throw new FaultException("Aucun livreur n'est associé à cette mission.");
            var copy = new Position(position!.Latitude, position.Longitude, position.Name);
            dependencies.UpdateDriverPosition(job.DriverId.Value, copy);

            // avec le regroupement un livreur peut avoir plusieurs livraisons en cours,
            // tous les clients concernés doivent voir sa nouvelle position
            var followIds = new List<Guid> { followId };
            foreach (var other in dependencies.GetDriverJobs(job.DriverId.Value))
            {
                if (other.FollowId is Guid id && id != Guid.Empty && !followIds.Contains(id))
                    followIds.Add(id);
            }
            foreach (var id in followIds)
                publisher.Publish(id, new PositionUpdated { FollowId = id, Position = copy });
        });
    }

    // repas récupéré : publie DeliveryPickedUp puis passe la mission PICKED_UP. Appelée quand on clique sur « J'ai récupéré le repas » dans l'espace livreur
    public void ConfirmPickup(Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        WithDriverLock(followId, job =>
        {
            if (job.Status == JobStatus.PICKED_UP) return;
            if (job.Status != JobStatus.ACCEPTED)
                throw new FaultException("Le colis ne peut être récupéré que pour une livraison acceptée.");
            // même ordre que pour la fin : publication puis changement d'état, pour pouvoir retenter
            publisher.Publish(followId, new DeliveryPickedUp { FollowId = followId });
            dependencies.PickUpJob(followId);
        });
    }

    // livraison faite : publie DeliveryCompleted puis passe la mission DELIVERED. Appelée quand on clique sur « Confirmer la livraison » dans l'espace livreur
    public void CompleteDelivery(Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        WithDriverLock(followId, job =>
        {
            if (job.Status == JobStatus.DELIVERED) return;
            EnsureActive(job);
            // La publication précède la transition pour permettre une nouvelle tentative en cas d'échec.
            publisher.Publish(followId, new DeliveryCompleted { FollowId = followId });
            dependencies.CompleteJob(followId);
        });
    }

    // échec : publie DeliveryFailed puis passe la mission FAILED. Appelée quand on clique sur « Signaler l'échec » dans l'espace livreur
    public void ReportFailure(Guid followId, FailureReason reason)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        if (!Enum.IsDefined(reason)) throw new FaultException("Le motif de l'échec est invalide.");
        WithDriverLock(followId, job =>
        {
            if (job.Status == JobStatus.FAILED) return;
            EnsureActive(job);
            // comme pour la fin : publication puis changement d'état, pour pouvoir retenter
            publisher.Publish(followId, new DeliveryFailed { FollowId = followId, Reason = reason });
            dependencies.FailJob(followId, reason);
        });
    }

    // relit la mission et lance l'action sous le verrou de son livreur
    private void WithDriverLock(Guid followId, Action<DeliveryJob> action)
    {
        Execute(() =>
        {
            var job = dependencies.GetJob(followId);
            // pas encore de livreur : rien à protéger, l'action refuse avec le bon message
            if (job.DriverId is not Guid driverId || driverId == Guid.Empty)
            {
                action(job);
                return;
            }
            // le livreur d'une mission ne change plus après l'acceptation, on peut le lire avant de verrouiller
            lock (_driverLocks.GetOrAdd(driverId, _ => new object()))
            {
                // on relit la mission dans le verrou : son statut a pu changer pendant qu'on attendait
                action(dependencies.GetJob(followId));
            }
        });
    }

    // erreur si la livraison n'est pas en cours
    private static void EnsureActive(DeliveryJob job)
    {
        if (job.Status is not (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
            throw new FaultException("Cette livraison n'est pas en cours.");
    }

    // lance l'action et transforme toute panne en erreur SOAP lisible
    private void Execute(Action action)
    {
        try { action(); }
        catch (FaultException) { throw; }
        catch (System.ServiceModel.FaultException e) { throw new FaultException(e.Message); }
        catch (Exception e)
        {
            logger.LogError(e, "Échec du suivi de livraison");
            throw new FaultException("Impossible d'accéder au suivi : un service ou la messagerie est indisponible.");
        }
    }
}
