using System.Text.Json;
using CoreWCF;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.JobService;

public class JobService : IJobService
{
    private readonly object _sync = new();
    private readonly IJobStore _store;
    private readonly IJobEventPublisher _publisher;
    private readonly ILogger<JobService> _logger;
    private JobState _state;

    public JobService(IJobStore store, IJobEventPublisher publisher, ILogger<JobService> logger)
    {
        _store = store;
        _publisher = publisher;
        _logger = logger;
        _state = store.Load();
        FlushPendingEvents();
    }

    public DeliveryJob CreateJob(Quote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        DeliveryJob job;
        lock (_sync)
        {
            var next = Copy(_state);
            job = new DeliveryJob { QuoteId = quote.Id, Request = Copy(quote.Request), Price = quote.Price };
            next.Jobs.Add(job);
            Queue(next, new NewDeliveryJob { JobId = job.Id });
            Commit(next);
        }
        FlushPendingEvents();
        return Copy(job);
    }

    public Route GetJobDetails(Guid jobId) => throw new NotImplementedException();

    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty) throw new ArgumentException("Un identifiant de livreur est requis.", nameof(driverId));
        Guid followId;
        lock (_sync)
        {
            var next = Copy(_state);
            var job = next.Jobs.FirstOrDefault(j => j.Id == jobId)
                ?? throw new KeyNotFoundException($"La mission {jobId} est introuvable.");
            if (job.Status != JobStatus.PENDING)
                throw new InvalidOperationException($"La mission {jobId} n'est plus disponible.");
            followId = Guid.NewGuid();
            job.DriverId = driverId;
            job.FollowId = followId;
            job.Status = JobStatus.ACCEPTED;
            Queue(next, new JobAccepted { JobId = jobId, DriverId = driverId, FollowId = followId });
            Commit(next);
        }
        FlushPendingEvents();
        return followId;
    }

    public DeliveryJob GetJobByFollowId(Guid followId)
    {
        lock (_sync) return Copy(FindByFollowId(_state, followId));
    }

    public void CompleteJob(Guid followId)
    {
        lock (_sync)
        {
            var next = Copy(_state);
            var job = FindByFollowId(next, followId);
            if (job.Status == JobStatus.DELIVERED) return;
            if (job.Status is not (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
                throw new FaultException("Cette mission ne peut pas être terminée dans son état actuel.");
            job.Status = JobStatus.DELIVERED;
            Commit(next);
        }
    }

    public void FlushPendingEvents()
    {
        lock (_sync)
        {
            while (_state.PendingEvents.Count > 0)
            {
                var next = Copy(_state);
                var jobEvent = next.PendingEvents[0];
                try { _publisher.Publish(jobEvent); }
                catch (Exception exception)
                {
                    _logger.LogWarning(exception, "Publication de l'événement {EventId} reportée", jobEvent.Id);
                    return;
                }
                next.PendingEvents.RemoveAt(0);
                Commit(next);
            }
        }
    }

    private void Commit(JobState next)
    {
        _store.Save(next);
        _state = next;
    }

    private static void Queue<T>(JobState state, T value) => state.PendingEvents.Add(new PendingJobEvent
    {
        Type = typeof(T).Name,
        Payload = JsonSerializer.Serialize(value)
    });

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    private static DeliveryJob FindByFollowId(JobState state, Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        return state.Jobs.FirstOrDefault(j => j.FollowId == followId)
            ?? throw new FaultException($"Suivi {followId} introuvable.");
    }
}
