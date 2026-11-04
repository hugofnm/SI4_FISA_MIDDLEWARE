using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface ITrackingService
{
    [OperationContract]
    void UpdatePosition(Guid followId, Position position);
    [OperationContract]
    void CompleteDelivery(Guid followId);
}
