using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.RoutingService.Haversine;
using Polyveroo.RoutingService.JCDecauxProxy;
using Polyveroo.RoutingService.OpenRouteService;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.RoutingService.Services;

public class RoutingService : IRoutingService
{
    private readonly OrsClient _ors;
    private readonly HaversineEstimator _haversine;
    private readonly JCDecauxProxyClient _jcdecaux;
    private readonly OrsOptions _options;
    private readonly ILogger<RoutingService> _logger;

    public RoutingService(OrsClient ors, HaversineEstimator haversine, JCDecauxProxyClient jcdecaux,
        IOptions<OrsOptions> options, ILogger<RoutingService> logger)
    {
        _ors = ors;
        _haversine = haversine;
        _jcdecaux = jcdecaux;
        _options = options.Value;
        _logger = logger;
    }

    // trajet le plus rapide entre deux points, à pied ou en Vélo'v. Appelée par QuoteService (devis), JobService (détail d'une mission) et pour le tracé de la page de suivi du front
    public Route ComputeFastestRoute(Position from, Position to)
    {
        CheckFromTo(from, to);
        return Fastest(from, to);
    }

    // estimation simple à pied, à vol d'oiseau, jamais d'appel ORS. Pas utilisée par le front (tests Postman)
    public Route EstimateRoute(Position from, Position to)
    {
        CheckFromTo(from, to);
        return NewWalkRoute(from, to, _haversine.Walk(from, to));
    }

    // marche seule, ou marche -> Vélo'v -> marche si c'est plus rapide. Utilisée pour un trajet simple et pour chaque étape d'une tournée
    private Route Fastest(Position from, Position to)
    {
        var walk = NewWalkRoute(from, to, CallOrs(() => Walk(from, to)));
        // on garde la marche seule si le vélo est impossible ou pas plus rapide
        return ComputeBikeRoute(from, to, walk.Duration) ?? walk;
    }

    // marche -> vélo JCDecaux -> marche, null si pas de station ou si ça bat pas maxDuration
    private Route? ComputeBikeRoute(Position from, Position to, TimeSpan maxDuration)
    {
        try
        {
            // le proxy choisit les stations à vol d'oiseau sur son cache, sans appel ORS
            var pickup = _jcdecaux.GetClosestStation(from, needBike: true);
            var dropoff = _jcdecaux.GetClosestStation(to, needBike: false);
            // un vélo se rend dans le même contrat, et prendre puis rendre à la même station sert à rien
            if (pickup == null || dropoff == null || pickup.City != dropoff.City || pickup.Number == dropoff.Number)
                return null;

            var route = new Route();
            route.Steps.Add(NewStep("Départ", from));
            route.Steps.Add(NewStep($"Prise vélo station {pickup.Name}", pickup.Position));
            route.Steps.Add(NewStep($"Dépôt vélo station {dropoff.Name}", dropoff.Position));
            route.Steps.Add(NewStep("Arrivée", to));

            var legs = new List<Func<OrsSummary>>
            {
                () => Walk(from, pickup.Position),
                () => Bike(pickup.Position, dropoff.Position),
                () => Walk(dropoff.Position, to)
            };
            var ends = new[] { (from, pickup.Position), (pickup.Position, dropoff.Position), (dropoff.Position, to) };
            for (int i = 0; i < legs.Count; i++)
            {
                var summary = legs[i]();
                route.Distance += summary.Distance;
                route.Duration += TimeSpan.FromSeconds(summary.Duration);
                // une étape estimée à vol d'oiseau n'a pas de tracé : on met juste ses deux bouts
                route.Path.AddRange(summary.Path.Count > 0 ? summary.Path : new List<Position> { ends[i].Item1, ends[i].Item2 });
                // déjà plus lent qu'à pied, pas la peine de faire les appels ORS suivants
                if (route.Duration >= maxDuration)
                    return null;
            }
            return route;
        }
        catch (Exception e) when (e is OrsException or JCDecauxProxyException)
        {
            _logger.LogWarning(e, "Itinéraire vélo impossible, on reste à pied");
            return null;
        }
    }

    // tournée optimisée de plusieurs missions (ordre des arrêts, puis chaque étape au plus rapide). Appelée par JobService : détail et acceptation d'une mission, tournée de l'espace livreur
    public Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs)
    {
        if (jobs == null)
            jobs = new List<DeliveryJob>();

        var errors = new List<string>();
        errors.AddRange(CheckPosition(start, nameof(start)));
        for (int i = 0; i < jobs.Count; i++)
        {
            if (jobs[i] == null || jobs[i].Request == null)
            {
                errors.Add($"jobs[{i}].Request est obligatoire.");
                continue;
            }
            if (jobs[i].Status != JobStatus.PICKED_UP)
                errors.AddRange(CheckPosition(jobs[i].Request.Pickup, $"jobs[{i}].Pickup"));
            errors.AddRange(CheckPosition(jobs[i].Request.Dropoff, $"jobs[{i}].Dropoff"));
        }
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));

        var route = new Route();
        route.Steps.Add(NewStep("Départ", start));
        if (jobs.Count == 0)
            return route;

        // VROOM (ou le plus proche voisin) ne donne que l'ordre des arrêts, optimisé à pied ; chaque étape est
        // ensuite faite au plus rapide, à pied ou en Vélo'v, comme un trajet simple
        // pas de cache ici : le départ c'est la position du livreur, elle change à chaque appel
        // les échéances (DeliveryJob.Deadline) sont vérifiées par JobService sur la durée totale de la tournée
        var tour = CallOrs(() => WithFallback(() => _ors.Optimize(start, jobs), () => _haversine.Tour(start, jobs)));
        var current = start;
        foreach (var step in tour.Steps)
        {
            // "job" = dropoff d'un colis déjà récupéré (cf OrsClient.Optimize)
            var pickup = step.Type == "pickup";
            if (!pickup && step.Type != "delivery" && step.Type != "job")
                continue;
            var job = jobs[step.Id];
            var target = pickup ? job.Request.Pickup : job.Request.Dropoff;
            AddLeg(route, current, target);
            route.Steps.Add(NewStep(pickup ? $"Pickup job {job.Id}" : $"Dropoff job {job.Id}", target));
            current = target;
        }
        return route;
    }

    // une étape de la tournée : durée, distance, tracé et stations Vélo'v éventuelles du trajet le plus rapide
    private void AddLeg(Route route, Position from, Position to)
    {
        // deux arrêts au même endroit (deux commandes du même restaurant) : rien à parcourir
        if (from.Latitude == to.Latitude && from.Longitude == to.Longitude)
            return;
        var leg = Fastest(from, to);
        route.Distance += leg.Distance;
        route.Duration += leg.Duration;
        // sans Départ ni Arrivée : l'arrêt de la tournée est ajouté par l'appelant
        route.Steps.AddRange(leg.Steps.Skip(1).SkipLast(1));
        // une étape estimée à vol d'oiseau n'a pas de tracé : on met juste ses deux bouts
        route.Path.AddRange(leg.Path.Count > 0 ? leg.Path : new List<Position> { from, to });
    }

    // distance et durée à pied (ORS, sinon à vol d'oiseau)
    private OrsSummary Walk(Position from, Position to)
    {
        return WithFallback(() => _ors.GetDirections(from, to), () => _haversine.Walk(from, to));
    }

    // distance et durée à vélo (ORS, sinon à vol d'oiseau)
    private OrsSummary Bike(Position from, Position to)
    {
        return WithFallback(() => _ors.GetBikeDirections(from, to), () => _haversine.Bike(from, to));
    }

    // appelle ORS, ou l'estimation à vol d'oiseau si ORS est désactivé ou en panne
    private T WithFallback<T>(Func<T> ors, Func<T> haversine)
    {
        if (!_options.Enabled)
            return haversine();

        try
        {
            return ors();
        }
        catch (OrsException e) when (e.Unavailable)
        {
            // timeout, quota dépassé ou panne : mieux vaut une estimation qu'une erreur pour le devis
            _logger.LogWarning("ORS indisponible ({Message}), estimation à vol d'oiseau", e.Message);
            return haversine();
        }
    }

    // transforme une erreur ORS en erreur SOAP lisible
    private T CallOrs<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (OrsException e)
        {
            _logger.LogError(e, "Appel ORS en échec");
            throw new FaultException($"OpenRouteService : {e.Message}");
        }
    }

    // erreur si le départ ou l'arrivée est invalide
    private static void CheckFromTo(Position from, Position to)
    {
        var errors = new List<string>();
        errors.AddRange(CheckPosition(from, nameof(from)));
        errors.AddRange(CheckPosition(to, nameof(to)));
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));
    }

    // construit un itinéraire à pied (Départ -> Arrivée)
    private static Route NewWalkRoute(Position from, Position to, OrsSummary walk)
    {
        var route = new Route();
        route.Steps.Add(NewStep("Départ", from));
        route.Steps.Add(NewStep("Arrivée", to));
        route.Distance = walk.Distance;
        route.Duration = TimeSpan.FromSeconds(walk.Duration);
        route.Path = walk.Path;
        return route;
    }

    // messages d'erreur d'une position (absente ou invalide)
    private static List<string> CheckPosition(Position? position, string field)
    {
        if (position == null)
            return new List<string> { $"{field} est obligatoire." };
        return position.Validate(field);
    }

    // crée une étape nommée de l'itinéraire
    private static Step NewStep(string name, Position position)
    {
        return new Step { Name = name, Position = position };
    }
}
