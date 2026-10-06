using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

public interface IJobService
{
    DeliveryJob CreateJob(Quote quote);
    Route GetJobDetails(Guid jobId);
    Guid AcceptJob(Guid jobId, Guid driverId); // renvoie le followId
}
