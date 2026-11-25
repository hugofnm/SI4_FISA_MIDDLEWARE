using System.Text.Json;
using CoreWCF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Messaging;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.JobService;

public class JobService : IJobService
{
    // un seul flush à la fois, sinon deux threads publieraient le même événement
    private readonly object _flushSync = new();
    private readonly IDbContextFactory<JobDbContext> _dbFactory;
    private readonly IJobEventPublisher _publisher;
    private readonly IJobDependencies _dependencies;
    private readonly JobOptions _options;
    private readonly ILogger<JobService> _logger;

    public JobService(IDbContextFactory<JobDbContext> dbFactory, IJobEventPublisher publisher,
        IJobDependencies dependencies, IOptions<JobOptions> options, ILogger<JobService> logger)
    {
        _dbFactory = dbFactory;
        _publisher = publisher;
        _dependencies = dependencies;
        _options = options.Value;
        _logger = logger;
        // les événements pas encore publiés avant un arrêt partent au redémarrage
        FlushPendingEvents();
    }

    public DeliveryJob CreateJob(Quote quote)
    {
        if (quote is null)
            throw new FaultException("Le devis est obligatoire.");
        var errors = quote.Request?.Validate() ?? new List<string> { "La demande de livraison est obligatoire." };
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));

        var job = new DeliveryJob
        {
            QuoteId = quote.Id,
            Request = Copy(quote.Request!),
            Price = quote.Price,
            Distance = quote.Distance,
            Deadline = DateTime.UtcNow + quote.EstimatedTime
        };
        using (var db = _dbFactory.CreateDbContext())
        {
            db.Jobs.Add(job);
            Queue(db, new NewDeliveryJob { JobId = job.Id });
            // la mission et son événement sont enregistrés dans la même transaction
            db.SaveChanges();
        }
        FlushPendingEvents();
        return job;
    }

    public DeliveryJob GetJob(Guid jobId)
    {
        using var db = _dbFactory.CreateDbContext();
        return FindById(db.Jobs.AsNoTracking(), jobId);
    }

    public List<DeliveryJob> GetPendingJobs()
    {
        using var db = _dbFactory.CreateDbContext();
        return db.Jobs.AsNoTracking().Where(j => j.Status == JobStatus.PENDING).ToList();
    }

    public List<DeliveryJob> GetDriverJobs(Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");
        using var db = _dbFactory.CreateDbContext();
        return ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
    }

    public JobDetails GetJobDetails(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");

        DeliveryJob job;
        List<DeliveryJob> current;
        List<DeliveryJob> pending;
        using (var db = _dbFactory.CreateDbContext())
        {
            job = FindById(db.Jobs.AsNoTracking(), jobId);
            if (job.Status != JobStatus.PENDING)
                throw new FaultException($"La mission {jobId} n'est plus disponible.");
            current = ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
            pending = db.Jobs.AsNoTracking().Where(j => j.Status == JobStatus.PENDING && j.Id != jobId).ToList();
        }

        var driver = GetDriverReady(driverId);
        if (driver.Position.Validate().Count > 0)
            throw new FaultException("La position du livreur est inconnue, il doit d'abord l'envoyer (DriverService.UpdatePosition).");

        var details = new JobDetails { Job = job };
        details.Route = CallService("RoutingService",
            () => _dependencies.ComputeFastestRoute(job.Request.Pickup, job.Request.Dropoff));
        details.Approach = CallService("RoutingService",
            () => _dependencies.ComputeWalkingRoute(driver.Position, job.Request.Pickup));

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

        var followId = Guid.NewGuid();
        using (var db = _dbFactory.CreateDbContext())
        {
            var job = FindById(db.Jobs, jobId);
            if (job.Status != JobStatus.PENDING)
                throw new FaultException($"La mission {jobId} n'est plus disponible.");
            job.DriverId = driverId;
            job.FollowId = followId;
            job.Status = JobStatus.ACCEPTED;
            var accepted = new JobAccepted { JobId = jobId, DriverId = driverId, FollowId = followId };
            Queue(db, accepted);
            // scénario 4 : chaque livraison a son topic de suivi, ActiveMQ le crée au premier message publié dessus
            Queue(db, accepted, BrokerDestinations.DeliveryTrackingTopic(followId));
            Save(db, $"La mission {jobId} vient d'être acceptée par un autre livreur.");
        }
        FlushPendingEvents();
        TrySetDriverStatus(driverId, DriverStatus.DELIVERING);
        return followId;
    }

    public DeliveryJob GetJobByFollowId(Guid followId)
    {
        using var db = _dbFactory.CreateDbContext();
        return FindByFollowId(db.Jobs.AsNoTracking(), followId);
    }

    public void PickUpJob(Guid followId)
    {
        using var db = _dbFactory.CreateDbContext();
        var job = FindByFollowId(db.Jobs, followId);
        if (job.Status == JobStatus.PICKED_UP) return;
        if (job.Status != JobStatus.ACCEPTED)
            throw new FaultException("Le colis ne peut être récupéré que pour une mission acceptée.");
        job.Status = JobStatus.PICKED_UP;
        Save(db, "La mission a changé d'état en même temps, réessayer.");
    }

    public void CompleteJob(Guid followId)
    {
        Guid? driverId;
        bool driverStillBusy;
        using (var db = _dbFactory.CreateDbContext())
        {
            var job = FindByFollowId(db.Jobs, followId);
            if (job.Status == JobStatus.DELIVERED) return;
            if (job.Status is not (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
                throw new FaultException("Cette mission ne peut pas être terminée dans son état actuel.");
            // on garde la mission en base (historique, facturation), elle passe juste DELIVERED
            job.Status = JobStatus.DELIVERED;
            Save(db, "La mission a changé d'état en même temps, réessayer.");
            driverId = job.DriverId;
            driverStillBusy = driverId is not null && ActiveJobsOf(db.Jobs, driverId.Value).Any();
        }

        // nettoyage côté livreur : il redevient dispo s'il n'a plus de mission en cours
        if (driverId is not null && !driverStillBusy)
            ReleaseDriver(driverId.Value);
    }

    public void CancelJob(Guid jobId)
    {
        Guid? driverId;
        bool driverStillBusy;
        using (var db = _dbFactory.CreateDbContext())
        {
            var job = FindById(db.Jobs, jobId);
            if (job.Status == JobStatus.CANCELLED) return;
            if (job.Status == JobStatus.PICKED_UP)
                throw new FaultException("Le livreur a déjà récupéré le repas, la livraison ne peut plus être annulée.");
            if (job.Status == JobStatus.DELIVERED)
                throw new FaultException("La livraison est déjà terminée.");
            job.Status = JobStatus.CANCELLED;
            Save(db, "La mission a changé d'état en même temps, réessayer.");
            driverId = job.DriverId;
            driverStillBusy = driverId is not null && ActiveJobsOf(db.Jobs, driverId.Value).Any();
        }

        // le livreur qui l'avait acceptée est libéré
        if (driverId is not null && !driverStillBusy)
            ReleaseDriver(driverId.Value);
    }

    public void FlushPendingEvents()
    {
        lock (_flushSync)
        {
            try
            {
                using var db = _dbFactory.CreateDbContext();
                var events = db.PendingEvents.OrderBy(e => e.Sequence).ToList();
                foreach (var jobEvent in events)
                {
                    try { _publisher.Publish(jobEvent); }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(exception, "Publication de l'événement {EventId} reportée", jobEvent.Id);
                        return;
                    }
                    db.PendingEvents.Remove(jobEvent);
                    db.SaveChanges();
                }
            }
            catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException
                                                  or System.Data.Common.DbException)
            {
                // base indisponible : JobEventRetryService réessaie dans 5 s
                _logger.LogError(exception, "Lecture des événements à publier impossible");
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

    // Status est un jeton de concurrence (cf JobDbContext) : si quelqu'un l'a changé entre la lecture
    // et l'écriture, SaveChanges échoue au lieu d'écraser l'autre modification
    private static void Save(JobDbContext db, string conflictMessage)
    {
        try
        {
            db.SaveChanges();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new FaultException(conflictMessage);
        }
    }

    private static void Queue<T>(JobDbContext db, T value, string topic = "") => db.PendingEvents.Add(new PendingJobEvent
    {
        Type = typeof(T).Name,
        Topic = topic,
        Payload = JsonSerializer.Serialize(value)
    });

    private static DeliveryRequest Copy(DeliveryRequest request) => new()
    {
        Pickup = new Position(request.Pickup.Latitude, request.Pickup.Longitude, request.Pickup.Name),
        Dropoff = new Position(request.Dropoff.Latitude, request.Dropoff.Longitude, request.Dropoff.Name),
        ItemCount = request.ItemCount,
        Weight = request.Weight,
        Reference = request.Reference,
        Urgency = request.Urgency
    };

    private static IQueryable<DeliveryJob> ActiveJobsOf(IQueryable<DeliveryJob> jobs, Guid driverId) =>
        jobs.Where(j => j.DriverId == driverId && (j.Status == JobStatus.ACCEPTED || j.Status == JobStatus.PICKED_UP));

    private static DeliveryJob FindById(IQueryable<DeliveryJob> jobs, Guid jobId)
    {
        if (jobId == Guid.Empty) throw new FaultException("L'identifiant de la mission est obligatoire.");
        return jobs.FirstOrDefault(j => j.Id == jobId)
            ?? throw new FaultException($"La mission {jobId} est introuvable.");
    }

    private static DeliveryJob FindByFollowId(IQueryable<DeliveryJob> jobs, Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        return jobs.FirstOrDefault(j => j.FollowId == followId)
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
