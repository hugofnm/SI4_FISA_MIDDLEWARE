using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.QuoteService;

public sealed class QuoteService : IQuoteService
{
    private readonly IQuoteDependencies _dependencies;
    private readonly QuoteOptions _options;
    private readonly Dictionary<Guid, StoredQuote> _quotes = new();
    private readonly object _gate = new();

    public QuoteService(IQuoteDependencies dependencies, IOptions<QuoteOptions> options)
    {
        _dependencies = dependencies;
        _options = options.Value;
        if (_options.Validity <= TimeSpan.Zero)
            throw new ArgumentException("La durée de validité du devis doit être positive.");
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

        var available = CallService("DriverService", () => _dependencies.GetAvailableDrivers(snapshot.Pickup))?.Count
            ?? throw new FaultException("La disponibilité des livreurs est indisponible.");
        var scarcityFactor = available switch { 0 => 1.30m, <= 2 => 1.15m, _ => 1m };
        var urgencyFactor = snapshot.Urgency switch
        {
            Urgency.LOW => 0.90m,
            Urgency.HIGH => 1.30m,
            _ => 1m
        };
        var price = (_options.BasePrice + (decimal)(route.Distance / 1000) * _options.PricePerKilometer
            + snapshot.ItemCount * _options.PricePerItem) * scarcityFactor * urgencyFactor;

        // Un délai d'attente est ajouté au temps ORS lorsque peu de livreurs sont libres.
        var availabilityDelay = available switch { 0 => 20, <= 2 => 5, _ => 0 };
        var handlingMinutes = 3 + snapshot.ItemCount + (snapshot.Urgency == Urgency.HIGH ? 0 : 2);
        var quote = new Quote
        {
            Request = snapshot,
            Price = decimal.Round(price, 2, MidpointRounding.AwayFromZero),
            EstimatedTime = route.Duration + TimeSpan.FromMinutes(availabilityDelay + handlingMinutes),
            Distance = route.Distance
        };

        lock (_gate)
        {
            foreach (var expired in _quotes.Where(pair => !pair.Value.IsBeingAccepted
                                                       && pair.Value.ExpiresAt <= DateTimeOffset.UtcNow)
                         .Select(pair => pair.Key).ToList())
                _quotes.Remove(expired);
            _quotes.Add(quote.Id, new StoredQuote(quote, DateTimeOffset.UtcNow + _options.Validity));
        }
        return Copy(quote);
    }

    public DeliveryJob AcceptQuote(Guid quoteId)
    {
        if (quoteId == Guid.Empty)
            throw new FaultException("L'identifiant du devis est obligatoire.");

        StoredQuote stored;
        lock (_gate)
        {
            if (!_quotes.TryGetValue(quoteId, out stored!))
                throw new FaultException("Devis introuvable ou déjà accepté.");
            if (stored.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _quotes.Remove(quoteId);
                throw new FaultException("Ce devis a expiré.");
            }
            if (stored.IsBeingAccepted)
                throw new FaultException("L'acceptation de ce devis est déjà en cours.");

            stored.IsBeingAccepted = true;
        }

        try
        {
            var job = CallService("JobService", () => _dependencies.CreateJob(Copy(stored.Quote)));
            if (job is null)
                throw new FaultException("La création de la mission a échoué.");

            lock (_gate)
                _quotes.Remove(quoteId);
            return job;
        }
        catch
        {
            lock (_gate)
                stored.IsBeingAccepted = false;
            throw;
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
        Urgency = request.Urgency
    };

    private static Position Copy(Position position) => new(position.Latitude, position.Longitude, position.Name);

    private static Quote Copy(Quote quote) => new()
    {
        Id = quote.Id,
        Request = Copy(quote.Request),
        Price = quote.Price,
        EstimatedTime = quote.EstimatedTime,
        Distance = quote.Distance
    };

    private sealed class StoredQuote(Quote quote, DateTimeOffset expiresAt)
    {
        public Quote Quote { get; } = quote;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public bool IsBeingAccepted { get; set; }
    }
}
