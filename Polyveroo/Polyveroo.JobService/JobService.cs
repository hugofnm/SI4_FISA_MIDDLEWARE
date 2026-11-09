using System.Text.Json;
using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Messaging;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.JobService;

public class JobService : IJobService
{
    private readonly object _sync = new();
    private readonly IJobStore _store;
    private readonly IJobEventPublisher _publisher;
    private readonly IJobDependencies _dependencies;
    private readonly JobOptions _options;
    private readonly ILogger<JobService> _logger;
    private JobState _state;

    public JobService(IJobStore store, IJobEventPublisher publisher, IJobDependencies dependencies,
        IOptions<JobOptions> options, ILogger<JobService> logger)
    {
        _store = store;
        _publisher = publisher;
        _dependencies = dependencies;
        _options = options.Value;
        _logger = logger;
        _state = store.Load();
        FlushPendingEvents();
    }

    public DeliveryJob CreateJob(Quote quote)
    {
        if (quote is null)
            throw new FaultException("Le devis est obligatoire.");

        DeliveryJob job;
        lock (_sync)
        {
            var next = Copy(_state);
            job = new DeliveryJob
            {
                QuoteId = quote.Id,
                Request = Copy(quote.Request),
                Price = quote.Price,
                Distance = quote.Distance,
                Deadline = DateTime.UtcNow + quote.EstimatedTime
            };
            next.Jobs.Add(job);
            Queue(next, new NewDeliveryJob { JobId = job.Id });
            Commit(next);
        }
        FlushPendingEvents();
        return Copy(job);
    }

    public DeliveryJob GetJob(Guid jobId)
    {
        lock (_sync) return Copy(FindById(_state, jobId));
    }

    public List<DeliveryJob> GetPendingJobs()
    {
        lock (_sync) return Copy(_state.Jobs.Where(j => j.Status == JobStatus.PENDING).ToList());
    }

    public List<DeliveryJob> GetDriverJobs(Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");
        lock (_sync) return Copy(ActiveJobsOf(_state, driverId));
    }

    public JobDetails GetJobDetails(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");

        DeliveryJob job;
        List<DeliveryJob> current;
        List<DeliveryJob> pending;
        lock (_sync)
        {
            job = Copy(FindById(_state, jobId));
            if (job.Status != JobStatus.PENDING)
                throw new FaultException($"La mission {jobId} n'est plus disponible.");
            current = Copy(ActiveJobsOf(_state, driverId));
            pending = Copy(_state.Jobs.Where(j => j.Status == JobStatus.PENDING && j.Id != jobId).ToList());
        }

        // les appels aux autres services se font hors du verrou
        var driver = GetDriverReady(driverId);
        if (driver.Position.Validate().Count > 0)
            throw new FaultException("La position du livreur est inconnue, il doit d'abord l'envoyer (DriverService.UpdatePosition).");

        var details = new JobDetails { Job = job };
        details.Route = CallService("RoutingService",
            () => _dependencies.ComputeFastestRoute(job.Request.Pickup, job.Request.Dropoff));

        // tournée de base : ce que le livreur a déjà en cours + cette mission
        var tourJobs = new List<DeliveryJob>(current);
        tourJobs.Add(job);
        details.Tour = ComputeTour(driver.Position, tourJobs);
        details.DeadlinesRespected = RespectsDeadlines(details.Tour, tourJobs);
        if (!details.DeadlinesRespected)
            return details;

        // regroupement : on essaie d'ajouter une par une les missions en attente qui partent du même coin,
        // on garde celles qui ne font pas dépasser une heure promise
        var candidates = pending
            .Where(p => p.Request.Pickup.DistanceTo(job.Request.Pickup) <= _options.GroupingRadiusMeters)
            .OrderBy(p => p.Request.Pickup.DistanceTo(job.Request.Pickup))
            .Take(_options.MaxGroupedJobs)
            .ToList();
        foreach (var candidate in candidates)
        {
            var withCandidate = new List<DeliveryJob>(tourJobs);
            withCandidate.Add(candidate);
            var tour = ComputeTour(driver.Position, withCandidate);
            if (!RespectsDeadlines(tour, withCandidate))
                continue;

            tourJobs = withCandidate;
            details.Tour = tour;
            details.GroupedJobIds.Add(candidate.Id);
        }
        return details;
    }

    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");
        GetDriverReady(driverId);

        Guid followId;
        lock (_sync)
        {
            var next = Copy(_state);
            var job = FindById(next, jobId);
            if (job.Status != JobStatus.PENDING)
                throw new FaultException($"La mission {jobId} n'est plus disponible.");
            followId = Guid.NewGuid();
            job.DriverId = driverId;
            job.FollowId = followId;
            job.Status = JobStatus.ACCEPTED;
            var accepted = new JobAccepted { JobId = jobId, DriverId = driverId, FollowId = followId };
            Queue(next, accepted);
            // scénario 4 : chaque livraison a son topic de suivi, ActiveMQ le crée au premier message publié dessus
            Queue(next, accepted, BrokerDestinations.DeliveryTrackingTopic(followId));
            Commit(next);
        }
        FlushPendingEvents();
        TrySetDriverStatus(driverId, DriverStatus.DELIVERING);
        return followId;
    }

    public DeliveryJob GetJobByFollowId(Guid followId)
    {
        lock (_sync) return Copy(FindByFollowId(_state, followId));
    }

    public void PickUpJob(Guid followId)
    {
        lock (_sync)
        {
            var next = Copy(_state);
            var job = FindByFollowId(next, followId);
            if (job.Status == JobStatus.PICKED_UP) return;
            if (job.Status != JobStatus.ACCEPTED)
                throw new FaultException("Le colis ne peut être récupéré que pour une mission acceptée.");
            job.Status = JobStatus.PICKED_UP;
            Commit(next);
        }
    }

    public void CompleteJob(Guid followId)
    {
        Guid? driverId;
        bool driverStillBusy;
        lock (_sync)
        {
            var next = Copy(_state);
            var job = FindByFollowId(next, followId);
            if (job.Status == JobStatus.DELIVERED) return;
            if (job.Status is not (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
                throw new FaultException("Cette mission ne peut pas être terminée dans son état actuel.");
            job.Status = JobStatus.DELIVERED;
            Commit(next);
            driverId = job.DriverId;
            driverStillBusy = driverId is not null && ActiveJobsOf(next, driverId.Value).Count > 0;
        }

        // nettoyage côté livreur : il redevient dispo s'il n'a plus de mission en cours
        if (driverId is not null && !driverStillBusy)
            ReleaseDriver(driverId.Value);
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

    private Driver GetDriverReady(Guid driverId)
    {
        var driver = CallService("DriverService", () => _dependencies.GetDriver(driverId));
        if (driver.Status == DriverStatus.OFFLINE)
            throw new FaultException($"Le livreur {driverId} est hors ligne, il doit passer AVAILABLE avant de prendre une mission.");
        return driver;
    }

    private Route ComputeTour(Position start, List<DeliveryJob> jobs) =>
        CallService("RoutingService", () => _dependencies.ComputeGroupedRoute(start, jobs));

    // version simple : toute la tournée doit finir avant la plus proche des heures promises.
    // c'est plus strict que nécessaire (la 1re livraison arrive avant la fin) mais Route n'a pas les heures de passage
    private static bool RespectsDeadlines(Route tour, List<DeliveryJob> jobs)
    {
        var end = DateTime.UtcNow + tour.Duration;
        foreach (var job in jobs)
        {
            if (end > job.Deadline)
                return false;
        }
        return true;
    }

    private void TrySetDriverStatus(Guid driverId, DriverStatus status)
    {
        try
        {
            _dependencies.SetDriverStatus(driverId, status);
        }
        catch (Exception e)
        {
            // la mission est déjà enregistrée, on ne la fait pas échouer pour ça
            _logger.LogWarning(e, "Statut du livreur {DriverId} pas passé à {Status}", driverId, status);
        }
    }

    private void ReleaseDriver(Guid driverId)
    {
        try
        {
            // s'il est passé OFFLINE entre temps on ne le remet pas dispo
            if (_dependencies.GetDriver(driverId).Status == DriverStatus.DELIVERING)
                _dependencies.SetDriverStatus(driverId, DriverStatus.AVAILABLE);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Livreur {DriverId} pas remis disponible", driverId);
        }
    }

    private void Commit(JobState next)
    {
        _store.Save(next);
        _state = next;
    }

    private static void Queue<T>(JobState state, T value, string topic = "") => state.PendingEvents.Add(new PendingJobEvent
    {
        Type = typeof(T).Name,
        Topic = topic,
        Payload = JsonSerializer.Serialize(value)
    });

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    private static List<DeliveryJob> ActiveJobsOf(JobState state, Guid driverId) => state.Jobs
        .Where(j => j.DriverId == driverId && j.Status is (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
        .ToList();

    private static DeliveryJob FindById(JobState state, Guid jobId)
    {
        if (jobId == Guid.Empty) throw new FaultException("L'identifiant de la mission est obligatoire.");
        return state.Jobs.FirstOrDefault(j => j.Id == jobId)
            ?? throw new FaultException($"La mission {jobId} est introuvable.");
    }

    private static DeliveryJob FindByFollowId(JobState state, Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        return state.Jobs.FirstOrDefault(j => j.FollowId == followId)
            ?? throw new FaultException($"Suivi {followId} introuvable.");
    }

    // même chose que dans QuoteService : on renvoie une erreur SOAP lisible quand un service appelé plante
    private static T CallService<T>(string service, Func<T> call)
    {
        try
        {
            return call();
        }
        catch (System.ServiceModel.FaultException exception)
        {
            var reason = exception.Reason?.ToString();
            if (string.IsNullOrWhiteSpace(reason)
                || reason.Contains("internal", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("interne", StringComparison.OrdinalIgnoreCase))
                throw new FaultException($"Le service {service} a échoué.");
            throw new FaultException($"Le service {service} a rejeté la requête : {reason}");
        }
        catch (TimeoutException)
        {
            throw new FaultException($"Le service {service} n'a pas répondu à temps.");
        }
        catch (System.ServiceModel.CommunicationException)
        {
            throw new FaultException($"Le service {service} est indisponible.");
        }
    }
}
