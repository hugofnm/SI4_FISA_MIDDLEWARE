using CoreWCF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.QuoteService;

public sealed class QuoteService : IQuoteService
{
    private readonly IQuoteDependencies _dependencies;
    private readonly IDbContextFactory<QuoteDbContext> _dbFactory;
    private readonly QuoteOptions _options;
    private readonly ILogger<QuoteService> _logger;

    public QuoteService(IQuoteDependencies dependencies, IDbContextFactory<QuoteDbContext> dbFactory,
        IOptions<QuoteOptions> options, ILogger<QuoteService> logger)
    {
        _dependencies = dependencies;
        _dbFactory = dbFactory;
        _options = options.Value;
        _logger = logger;
        if (_options.Validity <= TimeSpan.Zero)
            throw new ArgumentException("La durée de validité du devis doit être positive.");

        // si le service s'est arrêté pendant une acceptation, le devis resterait bloqué "en cours"
        using var db = _dbFactory.CreateDbContext();
        db.Quotes.Where(q => q.IsBeingAccepted).ExecuteUpdate(q => q.SetProperty(x => x.IsBeingAccepted, false));
    }

    public Quote RequestQuote(DeliveryRequest request)
    {
        if (request is null)
            throw new FaultException("La demande de livraison est obligatoire.");

        var errors = request.Validate();
        if (errors.Count != 0)
            throw new FaultException(string.Join(" ", errors));

        // Les services aval sont interrogés à chaque devis : la disponibilité peut changer.
        var snapshot = Copy(request);
        var route = CallService("RoutingService", () => _dependencies.ComputeRoute(snapshot.Pickup, snapshot.Dropoff));
        if (route is null || !double.IsFinite(route.Distance) || route.Distance <= 0 || route.Duration <= TimeSpan.Zero)
            throw new FaultException("L'itinéraire calculé est invalide.");

        var drivers = CallService("DriverService", () => _dependencies.GetAvailableDrivers(snapshot.Pickup))
            ?? throw new FaultException("La disponibilité des livreurs est indisponible.");
        // DriverService renvoie aussi les livreurs DELIVERING (ils peuvent regrouper une mission),
        // mais pour le prix et le délai seuls ceux qui sont vraiment libres comptent
        var available = drivers.Count(d => d.Status == DriverStatus.AVAILABLE);
        var scarcityFactor = available switch { 0 => 1.30m, <= 2 => 1.15m, _ => 1m };
        var urgencyFactor = snapshot.Urgency switch
        {
            Urgency.LOW => 0.90m,
            Urgency.HIGH => 1.30m,
            _ => 1m
        };
        var price = (_options.BasePrice + (decimal)(route.Distance / 1000) * _options.PricePerKilometer
            + snapshot.ItemCount * _options.PricePerItem + (decimal)snapshot.Weight * _options.PricePerKilogram)
            * scarcityFactor * urgencyFactor;

        // Un délai d'attente est ajouté au temps ORS lorsque peu de livreurs sont libres.
        var availabilityDelay = available switch { 0 => 20, <= 2 => 5, _ => 0 };
        var handlingMinutes = 3 + snapshot.ItemCount + (snapshot.Urgency == Urgency.HIGH ? 0 : 2);
        var now = DateTime.UtcNow;
        var quote = new Quote
        {
            Request = snapshot,
            Price = decimal.Round(price, 2, MidpointRounding.AwayFromZero),
            EstimatedTime = route.Duration + TimeSpan.FromMinutes(availabilityDelay + handlingMinutes),
            Distance = route.Distance,
            ExpiresAt = now + _options.Validity
        };

        // heure promise par le client : PS7 ne s'engage que s'il peut la tenir avec son délai estimé
        var earliest = now + quote.EstimatedTime;
        if (snapshot.DeliverAt is { } deliverAt && deliverAt < earliest)
            throw new FaultException($"Heure de livraison trop proche : PS7 peut livrer au plus tôt à {earliest:HH:mm} UTC.");

        using (var db = _dbFactory.CreateDbContext())
        {
            // ménage : un devis expiré jamais accepté ne sert plus à rien, les acceptés restent (historique)
            db.Quotes.Where(q => q.JobId == null && !q.IsBeingAccepted && q.ExpiresAt <= now).ExecuteDelete();
            db.Quotes.Add(QuoteRecord.From(Copy(quote), now));
            db.SaveChanges();
        }
        _logger.LogInformation("Devis {QuoteId} pour {Reference} : {Price} €, {EstimatedTime}, livraison {DeliverAt}",
            quote.Id, snapshot.Reference ?? "-", quote.Price, quote.EstimatedTime, snapshot.DeliverAt?.ToString("u") ?? "au plus tôt");
        return quote;
    }

    public DeliveryJob AcceptQuote(Guid quoteId)
    {
        if (quoteId == Guid.Empty)
            throw new FaultException("L'identifiant du devis est obligatoire.");

        Quote quote;
        using (var db = _dbFactory.CreateDbContext())
        {
            var stored = db.Quotes.FirstOrDefault(q => q.Id == quoteId)
                ?? throw new FaultException("Devis introuvable.");
            // déjà accepté (réponse perdue, nouvel essai du client) : on renvoie la même mission, jamais une 2e
            if (stored.JobId is { } jobId)
                return CallService("JobService", () => _dependencies.GetJob(jobId));
            if (stored.ExpiresAt <= DateTime.UtcNow)
            {
                db.Quotes.Remove(stored);
                db.SaveChanges();
                throw new FaultException("Ce devis a expiré.");
            }
            if (stored.IsBeingAccepted)
                throw new FaultException("L'acceptation de ce devis est déjà en cours.");

            // on marque le devis avant d'appeler JobService pour qu'une 2e acceptation ne crée pas une 2e mission
            stored.IsBeingAccepted = true;
            try
            {
                db.SaveChanges();
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new FaultException("L'acceptation de ce devis est déjà en cours.");
            }
            quote = stored.ToQuote();
        }

        // l'appel à JobService se fait sans garder de connexion à la base ouverte
        DeliveryJob? job = null;
        try
        {
            job = CallService("JobService", () => _dependencies.CreateJob(quote));
            if (job is null)
                throw new FaultException("La création de la mission a échoué.");
            _logger.LogInformation("Devis {QuoteId} accepté : mission {JobId} pour {Reference}, à livrer avant {Deadline}",
                quoteId, job.Id, quote.Request.Reference ?? "-", job.Deadline.ToString("u"));
            return job;
        }
        finally
        {
            using var db = _dbFactory.CreateDbContext();
            var stored = db.Quotes.First(q => q.Id == quoteId);
            stored.IsBeingAccepted = false;
            stored.JobId = job?.Id;
            db.SaveChanges();
        }
    }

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

    private static DeliveryRequest Copy(DeliveryRequest request) => new()
    {
        Pickup = Copy(request.Pickup),
        Dropoff = Copy(request.Dropoff),
        ItemCount = request.ItemCount,
        Weight = request.Weight,
        Reference = request.Reference,
        Urgency = request.Urgency,
        DeliverAt = AsUtc(request.DeliverAt)
    };

    // SOAP ou la base peuvent perdre le fuseau : une heure sans fuseau est en UTC
    private static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc)
    };

    private static Position Copy(Position position) => new(position.Latitude, position.Longitude, position.Name);

    private static Quote Copy(Quote quote) => new()
    {
        Id = quote.Id,
        Request = Copy(quote.Request),
        Price = quote.Price,
        EstimatedTime = quote.EstimatedTime,
        Distance = quote.Distance,
        ExpiresAt = quote.ExpiresAt
    };
}
