using CoreWCF;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JobService;

// Contrat CoreWCF : reprend les méthodes de IJobService (SharedLibrary) avec les attributs WCF,
// pour ne pas faire dépendre la SharedLibrary de CoreWCF
[ServiceContract(Name = nameof(IJobService))]
public interface IJobServiceContract : IJobService
{
    [OperationContract]
    new DeliveryJob CreateJob(Quote quote);

    [OperationContract]
    new Route GetJobDetails(Guid jobId);

    [OperationContract]
    new Guid AcceptJob(Guid jobId, Guid driverId); // renvoie le followId
}
