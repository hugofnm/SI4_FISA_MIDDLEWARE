using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.JobService;

public class JobService : IJobService
{
    private readonly Dictionary<Guid, DeliveryJob> _jobs = new();
    private readonly object _jobsLock = new();

    public DeliveryJob CreateJob(Quote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);

        var job = new DeliveryJob
        {
            QuoteId = quote.Id,
            Request = quote.Request,
            Price = quote.Price
        };

        lock (_jobsLock)
        {
            _jobs.Add(job.Id, job);
        }

        // Ne pas exposer l'instance stockée : son état ne doit changer que sous le verrou.
        return new DeliveryJob
        {
            Id = job.Id,
            QuoteId = job.QuoteId,
            Request = job.Request,
            Price = job.Price,
            Status = job.Status
        };
    }

    public Route GetJobDetails(Guid jobId)
    {
        throw new NotImplementedException();
    }

    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new ArgumentException("Un identifiant de livreur est requis.", nameof(driverId));

        lock (_jobsLock)
        {
            if (!_jobs.TryGetValue(jobId, out var job))
                throw new KeyNotFoundException($"La mission {jobId} est introuvable.");

            if (job.Status != JobStatus.PENDING)
                throw new InvalidOperationException($"La mission {jobId} n'est plus disponible.");

            var followId = Guid.NewGuid();
            job.DriverId = driverId;
            job.FollowId = followId;
            job.Status = JobStatus.ACCEPTED;

            return followId;
        }
    }
}
