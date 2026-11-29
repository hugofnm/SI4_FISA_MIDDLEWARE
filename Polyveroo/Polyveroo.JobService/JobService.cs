using System.Collections.Concurrent;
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
    // un verrou par livreur : deux acceptations en même temps calculeraient chacune une tournée sans l'autre mission
    private readonly ConcurrentDictionary<Guid, object> _driverLocks = new();
    private readonly IDbContextFactory<JobDbContext> _dbFactory;
    private readonly IJobEventPublisher _publisher;
    private readonly IJobDependencies _dependencies;
    private readonly JobOptions _options;
    private readonly ILogger<JobService> _logger;

    // au démarrage, publie les événements restés en attente avant un arrêt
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

    // crée la mission depuis un devis accepté et publie NewDeliveryJob. Appelée par QuoteService.AcceptQuote, quand on clique sur « Payer » dans le front (via le COO)
    public DeliveryJob CreateJob(Quote quote)
    {
        if (quote is null)
            throw new FaultException("Le devis est obligatoire.");
        var errors = quote.Request?.Validate() ?? new List<string> { "La demande de livraison est obligatoire." };
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));

        // livraison programmée (Request.DeliverAt) : l'heure promise devient l'heure limite, et la mission
        // n'est proposée aux livreurs qu'à l'approche de cette heure (JobOptions.OfferWindow)
        var now = DateTime.UtcNow;
        var deadline = quote.Request!.DeliverAt ?? now + quote.EstimatedTime;
        var availableFrom = deadline - (quote.EstimatedTime > _options.OfferWindow ? quote.EstimatedTime : _options.OfferWindow);
        var job = new DeliveryJob
        {
            QuoteId = quote.Id,
            Request = Copy(quote.Request),
            Price = quote.Price,
            Distance = quote.Distance,
            Deadline = deadline,
            AvailableFrom = availableFrom > now ? availableFrom : now
        };
        using (var db = _dbFactory.CreateDbContext())
        {
            // même devis rejoué (réponse perdue entre QuoteService et JobService) : pas de 2e mission
            var existing = db.Jobs.AsNoTracking().FirstOrDefault(j => j.QuoteId == quote.Id);
            if (existing is not null)
                return existing;
            db.Jobs.Add(job);
            Queue(db, new NewDeliveryJob { JobId = job.Id });
            // la mission et son événement sont enregistrés dans la même transaction
            db.SaveChanges();
        }
        FlushPendingEvents();
        return job;
    }

    // renvoie une mission. Appelée par le COO pour relire l'état de la commande (page de suivi du front) et pour afficher le tracé de la livraison
    public DeliveryJob GetJob(Guid jobId)
    {
        using var db = _dbFactory.CreateDbContext();
        return FindById(db.Jobs.AsNoTracking(), jobId);
    }

    // missions que les livreurs peuvent prendre maintenant (pas les livraisons programmées plus tard). Appelée toutes les 2 s par l'espace livreur (missions disponibles) et par la vue campus
    public List<DeliveryJob> GetPendingJobs()
    {
        using var db = _dbFactory.CreateDbContext();
        return OfferedJobs(db.Jobs.AsNoTracking()).ToList();
    }

    // missions en cours d'un livreur (acceptées ou récupérées). Appelée toutes les 2 s par l'espace livreur (ses livraisons) et par TrackingService
    public List<DeliveryJob> GetDriverJobs(Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");
        using var db = _dbFactory.CreateDbContext();
        return ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
    }

    // détail d'une mission pour un livreur : trajets, tournée, délais tenus ou non, missions à regrouper. Appelée quand le livreur clique sur une mission disponible dans le front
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
            EnsureOffered(job);
            current = ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
            pending = OfferedJobs(db.Jobs.AsNoTracking()).Where(j => j.Id != jobId).ToList();
        }

        var driver = GetDriverWithPosition(driverId);

        var details = new JobDetails { Job = job };
        details.Route = CallService("RoutingService",
            () => _dependencies.ComputeFastestRoute(job.Request.Pickup, job.Request.Dropoff));
        // le livreur rejoint le restaurant au plus rapide aussi : en Vélo'v si ça bat la marche
        details.Approach = CallService("RoutingService",
            () => _dependencies.ComputeFastestRoute(driver.Position, job.Request.Pickup));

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

    // tournée optimisée de toutes les livraisons en cours du livreur. Appelée par l'espace livreur quand il en a plusieurs et que l'une change (acceptée, récupérée, livrée)
    public Route GetDriverTour(Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");

        List<DeliveryJob> current;
        using (var db = _dbFactory.CreateDbContext())
        {
            current = ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
        }
        // rien en cours : pas besoin d'appeler le routage
        if (current.Count == 0)
            return new Route();
        var driver = GetDriverWithPosition(driverId);
        return ComputeTour(driver.Position, current);
    }

    // le livreur prend la mission : ACCEPTED, followId créé, JobAccepted publié. Appelée quand on clique sur « Accepter la mission » dans l'espace livreur
    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        if (driverId == Guid.Empty)
            throw new FaultException("L'identifiant du livreur est obligatoire.");

        var followId = Guid.NewGuid();
        lock (_driverLocks.GetOrAdd(driverId, _ => new object()))
        {
            // tournée recalculée ici avec la position et les missions en cours du livreur (elles ont pu changer
            // depuis GetJobDetails) : elle donne l'heure à laquelle il pourra avoir tout livré
            var driver = GetDriverWithPosition(driverId);
            List<Guid> tourJobIds;
            DateTime tourEnd;
            using (var db = _dbFactory.CreateDbContext())
            {
                var job = FindById(db.Jobs.AsNoTracking(), jobId);
                EnsureOffered(job);
                var tourJobs = ActiveJobsOf(db.Jobs.AsNoTracking(), driverId).ToList();
                tourJobs.Add(job);
                tourJobIds = tourJobs.Select(j => j.Id).ToList();
                tourEnd = DateTime.UtcNow + ComputeTour(driver.Position, tourJobs).Duration;
            }

            using var save = _dbFactory.CreateDbContext();
            var stored = FindById(save.Jobs, jobId);
            if (stored.Status != JobStatus.PENDING)
                throw new FaultException($"La mission {jobId} n'est plus disponible.");
            stored.DriverId = driverId;
            stored.FollowId = followId;
            stored.Status = JobStatus.ACCEPTED;
            // le livreur peut toujours accepter : une heure promise que sa tournée ne tient plus est repoussée
            // à la fin estimée de la tournée. Le client de PS7 (ex. PolyMiam) la relit avec GetJob
            foreach (var late in save.Jobs.Where(j => tourJobIds.Contains(j.Id) && j.Deadline < tourEnd))
            {
                _logger.LogInformation("Mission {JobId} : heure promise repoussée de {Deadline} à {TourEnd}",
                    late.Id, late.Deadline.ToString("u"), tourEnd.ToString("u"));
                late.Deadline = tourEnd;
            }
            var accepted = new JobAccepted { JobId = jobId, DriverId = driverId, FollowId = followId };
            Queue(save, accepted);
            // scénario 4 : chaque livraison a son topic de suivi, ActiveMQ le crée au premier message publié dessus
            Queue(save, accepted, BrokerDestinations.DeliveryTrackingTopic(followId));
            Save(save, $"La mission {jobId} vient d'être acceptée par un autre livreur.");
        }
        FlushPendingEvents();
        TrySetDriverStatus(driverId, DriverStatus.DELIVERING);
        return followId;
    }

    // renvoie une mission par son followId. Appelée après chaque action du livreur (récupération, livraison, échec) et par TrackingService
    public DeliveryJob GetJobByFollowId(Guid followId)
    {
        using var db = _dbFactory.CreateDbContext();
        return FindByFollowId(db.Jobs.AsNoTracking(), followId);
    }

    // passe la mission PICKED_UP. Appelée par TrackingService.ConfirmPickup (clic sur « J'ai récupéré le repas »)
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

    // passe la mission DELIVERED et libère le livreur s'il n'a plus rien. Appelée par TrackingService.CompleteDelivery (clic sur « Confirmer la livraison »)
    public void CompleteJob(Guid followId)
    {
        Guid? driverId;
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
        }
        ReleaseDriverIfIdle(driverId);
    }

    // passe la mission FAILED avec son motif et libère le livreur. Appelée par TrackingService.ReportFailure (clic sur « Signaler l'échec »)
    public void FailJob(Guid followId, FailureReason reason)
    {
        if (!Enum.IsDefined(reason))
            throw new FaultException("Le motif de l'échec est invalide.");
        Guid? driverId;
        using (var db = _dbFactory.CreateDbContext())
        {
            var job = FindByFollowId(db.Jobs, followId);
            if (job.Status == JobStatus.FAILED) return;
            if (job.Status is not (JobStatus.ACCEPTED or JobStatus.PICKED_UP))
                throw new FaultException("Cette livraison n'est pas en cours, elle ne peut pas échouer.");
            // un échec reste un échec (jamais DELIVERED), avec son motif pour le client de PS7
            job.Status = JobStatus.FAILED;
            job.FailureReason = reason;
            Save(db, "La mission a changé d'état en même temps, réessayer.");
            driverId = job.DriverId;
        }
        ReleaseDriverIfIdle(driverId);
    }

    // annule la mission tant que le repas n'est pas récupéré. Appelée par le COO quand le client clique sur « Annuler la commande » dans la page de suivi
    public void CancelJob(Guid jobId)
    {
        Guid? driverId;
        using (var db = _dbFactory.CreateDbContext())
        {
            var job = FindById(db.Jobs, jobId);
            if (job.Status == JobStatus.CANCELLED) return;
            if (job.Status == JobStatus.PICKED_UP)
                throw new FaultException("Le livreur a déjà récupéré le repas, la livraison ne peut plus être annulée.");
            if (job.Status is JobStatus.DELIVERED or JobStatus.FAILED)
                throw new FaultException("La livraison est déjà terminée.");
            job.Status = JobStatus.CANCELLED;
            Save(db, "La mission a changé d'état en même temps, réessayer.");
            driverId = job.DriverId;
        }
        // le livreur qui l'avait acceptée est libéré
        ReleaseDriverIfIdle(driverId);
    }

    // publie dans ActiveMQ, dans l'ordre, les événements enregistrés en base. Appelée après une création / acceptation de mission et toutes les 5 s par JobEventRetryService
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

    // récupère le livreur, erreur s'il est hors ligne ou sans position (sans elle pas de tournée, donc pas de vérification des délais)
    private Driver GetDriverWithPosition(Guid driverId)
    {
        var driver = CallService("DriverService", () => _dependencies.GetDriver(driverId));
        if (driver.Status == DriverStatus.OFFLINE)
            throw new FaultException($"Le livreur {driverId} est hors ligne, il doit passer AVAILABLE avant de prendre une mission.");
        if (driver.Position is null || driver.Position.Validate().Count > 0)
            throw new FaultException("La position du livreur est inconnue, il doit d'abord l'envoyer (DriverService.UpdatePosition).");
        return driver;
    }

    // erreur si la mission n'est plus en attente ou pas encore proposée (livraison programmée)
    private static void EnsureOffered(DeliveryJob job)
    {
        if (job.Status != JobStatus.PENDING)
            throw new FaultException($"La mission {job.Id} n'est plus disponible.");
        if (job.AvailableFrom > DateTime.UtcNow)
            throw new FaultException($"La mission {job.Id} est une livraison programmée, proposée à partir de {job.AvailableFrom:HH:mm} UTC.");
    }

    // missions en attente déjà proposables aux livreurs
    private static IQueryable<DeliveryJob> OfferedJobs(IQueryable<DeliveryJob> jobs)
    {
        var now = DateTime.UtcNow;
        return jobs.Where(j => j.Status == JobStatus.PENDING && j.AvailableFrom <= now);
    }

    // demande à RoutingService la tournée optimisée depuis une position
    private Route ComputeTour(Position start, List<DeliveryJob> jobs) =>
        CallService("RoutingService", () => _dependencies.ComputeGroupedRoute(start, jobs));

    // vrai si la tournée finit avant toutes les heures promises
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

    // change le statut du livreur sans faire échouer la mission si DriverService ne répond pas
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

    // le livreur redevient disponible s'il n'a plus de mission en cours. Appelée après une livraison, un échec ou une annulation
    private void ReleaseDriverIfIdle(Guid? driverId)
    {
        if (driverId is null)
            return;
        using (var db = _dbFactory.CreateDbContext())
        {
            if (ActiveJobsOf(db.Jobs.AsNoTracking(), driverId.Value).Any())
                return;
        }
        try
        {
            // s'il est passé OFFLINE entre temps on ne le remet pas dispo
            if (_dependencies.GetDriver(driverId.Value).Status == DriverStatus.DELIVERING)
                _dependencies.SetDriverStatus(driverId.Value, DriverStatus.AVAILABLE);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Livreur {DriverId} pas remis disponible", driverId);
        }
    }

    // enregistre en base, erreur lisible si la mission a changé en même temps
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

    // enregistre un événement à publier, dans la même transaction que la mission
    private static void Queue<T>(JobDbContext db, T value, string topic = "") => db.PendingEvents.Add(new PendingJobEvent
    {
        Type = typeof(T).Name,
        Topic = topic,
        Payload = JsonSerializer.Serialize(value)
    });

    // copie de la demande, pour ne pas garder l'objet reçu
    private static DeliveryRequest Copy(DeliveryRequest request) => new()
    {
        Pickup = new Position(request.Pickup.Latitude, request.Pickup.Longitude, request.Pickup.Name),
        Dropoff = new Position(request.Dropoff.Latitude, request.Dropoff.Longitude, request.Dropoff.Name),
        ItemCount = request.ItemCount,
        Weight = request.Weight,
        Reference = request.Reference,
        Urgency = request.Urgency,
        DeliverAt = request.DeliverAt
    };

    // missions en cours (ACCEPTED ou PICKED_UP) d'un livreur
    private static IQueryable<DeliveryJob> ActiveJobsOf(IQueryable<DeliveryJob> jobs, Guid driverId) =>
        jobs.Where(j => j.DriverId == driverId && (j.Status == JobStatus.ACCEPTED || j.Status == JobStatus.PICKED_UP));

    // cherche une mission par son id, erreur si introuvable
    private static DeliveryJob FindById(IQueryable<DeliveryJob> jobs, Guid jobId)
    {
        if (jobId == Guid.Empty) throw new FaultException("L'identifiant de la mission est obligatoire.");
        return jobs.FirstOrDefault(j => j.Id == jobId)
            ?? throw new FaultException($"La mission {jobId} est introuvable.");
    }

    // cherche une mission par son followId, erreur si introuvable
    private static DeliveryJob FindByFollowId(IQueryable<DeliveryJob> jobs, Guid followId)
    {
        if (followId == Guid.Empty) throw new FaultException("L'identifiant de suivi est obligatoire.");
        return jobs.FirstOrDefault(j => j.FollowId == followId)
            ?? throw new FaultException($"Suivi {followId} introuvable.");
    }

    // appelle un autre service PS7 et renvoie une erreur SOAP lisible s'il plante (comme dans QuoteService)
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
