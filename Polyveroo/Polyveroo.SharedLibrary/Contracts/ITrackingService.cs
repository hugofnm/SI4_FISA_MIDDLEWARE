using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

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
}
