using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du suivi de livraison (état, position du livreur, récupération, livraison, échec).
// Utilise : DeliveryStatus (état du suivi), Position (position du livreur), FailureReason (motif d'échec).
// Utilisée par : TrackingService (implémentation) ; Ps7Client [passerelle] (suivi client et actions du livreur).
[ServiceContract]
public interface ITrackingService
{
    [OperationContract]
    DeliveryStatus GetDeliveryStatus(Guid followId);

    [OperationContract]
    void UpdatePosition(Guid followId, Position position);

    [OperationContract]
    void ConfirmPickup(Guid followId);

    [OperationContract]
    void CompleteDelivery(Guid followId);

    // échec signalé par le livreur : publie DeliveryFailed puis passe la mission FAILED
    [OperationContract]
    void ReportFailure(Guid followId, FailureReason reason);
}
