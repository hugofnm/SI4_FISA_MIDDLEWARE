using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IJobService
{
    [OperationContract]
    DeliveryJob CreateJob(Quote quote);

    [OperationContract]
    Route GetJobDetails(Guid jobId);

    [OperationContract]
    Guid AcceptJob(Guid jobId, Guid driverId); // renvoie le followId

    [OperationContract]
    DeliveryJob GetJobByFollowId(Guid followId);

    [OperationContract]
    void CompleteJob(Guid followId);
}
