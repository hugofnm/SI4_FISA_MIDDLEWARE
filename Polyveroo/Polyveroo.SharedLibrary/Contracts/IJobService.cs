using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du service des missions (création, acceptation, récupération, livraison, échec, annulation).
// Utilise : DeliveryJob (missions), Quote (créer une mission depuis un devis), JobDetails (vue livreur), FailureReason (motif d'échec).
// Utilisée par : JobService (implémentation) ; QuoteDependencies (créer la mission à l'acceptation du devis),
// TrackingDependencies (récupération, livraison, échec) ; Ps7Client [passerelle].
[ServiceContract]
public interface IJobService
{
    [OperationContract]
    DeliveryJob CreateJob(Quote quote);

    [OperationContract]
    DeliveryJob GetJob(Guid jobId); // le client relit sa mission : statut, followId une fois acceptée, motif d'un échec

    [OperationContract]
    List<DeliveryJob> GetPendingJobs();

    [OperationContract]
    List<DeliveryJob> GetDriverJobs(Guid driverId); // missions en cours (ACCEPTED ou PICKED_UP)

    // driverId en plus du diagramme : il faut sa position et sa tournée en cours pour le regroupement
    [OperationContract]
    JobDetails GetJobDetails(Guid jobId, Guid driverId);

    // tournée optimisée des missions en cours du livreur, depuis sa position (arrêts "Pickup job x" / "Dropoff job x")
    [OperationContract]
    Route GetDriverTour(Guid driverId);

    [OperationContract]
    Guid AcceptJob(Guid jobId, Guid driverId); // renvoie le followId

    [OperationContract]
    DeliveryJob GetJobByFollowId(Guid followId);

    [OperationContract]
    void PickUpJob(Guid followId);

    [OperationContract]
    void CompleteJob(Guid followId);

    // le livreur n'a pas pu livrer : la mission passe FAILED (jamais DELIVERED) avec son motif
    [OperationContract]
    void FailJob(Guid followId, FailureReason reason);

    // le client annule tant que le colis n'est pas récupéré (PENDING ou ACCEPTED)
    [OperationContract]
    void CancelJob(Guid jobId);
}
