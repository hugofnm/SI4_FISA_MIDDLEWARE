using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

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
