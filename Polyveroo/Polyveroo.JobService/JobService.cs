using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JobService;

public class JobService : IJobServiceContract
{
    public DeliveryJob CreateJob(Quote quote)
    {
        throw new NotImplementedException();
    }

    public Route GetJobDetails(Guid jobId)
    {
        throw new NotImplementedException();
    }

    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        throw new NotImplementedException();
    }
}
