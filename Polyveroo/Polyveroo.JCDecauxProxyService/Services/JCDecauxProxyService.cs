using System.Globalization;
using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.JCDecauxProxyService.JCDecaux;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JCDecauxProxyService.Services;

// proxy JCDecaux : met en cache les données de l'API et répond aux autres services (RoutingService)
// le calcul d'itinéraire n'est pas fait ici (OpenRouteService, côté RoutingService)
public class JCDecauxProxyService : IJCDecauxProxyService
{
    private const string ContractsKey = "contracts";
    private const string StationsKey = "stations";
    private const double EarthRadiusMeters = 6_371_000;

    private readonly JCDecauxClient _client;
    private readonly Cache<List<JCDecauxContract>> _contractsCache;
    private readonly Cache<List<Station>> _stationsCache;
    private readonly JCDecauxOptions _options;
    private readonly ILogger<JCDecauxProxyService> _logger;

    public JCDecauxProxyService(
        JCDecauxClient client,
        Cache<List<JCDecauxContract>> contractsCache,
        Cache<List<Station>> stationsCache,
        IOptions<JCDecauxOptions> options,
        ILogger<JCDecauxProxyService> logger)
    {
        _client = client;
        _contractsCache = contractsCache;
        _stationsCache = stationsCache;
        _options = options.Value;
        _logger = logger;
    }

    public List<Station> GetStations(string city)
    {
        if (string.IsNullOrWhiteSpace(city))
            throw new FaultException("city est obligatoire.");

        var contractNames = GetContracts()
            .Where(c => SameName(c.Name, city) || (c.Cities ?? []).Any(name => SameName(name, city)))
            .Select(c => c.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (contractNames.Count == 0)
        {
            _logger.LogWarning("Aucun contrat JCDecaux pour la ville {City}", city);
            return [];
        }

        return GetAllStations().Where(s => contractNames.Contains(s.City)).ToList();
    }

    public Station? GetClosestStation(Position position, bool needBike)
    {
        var errors = position?.Validate(nameof(position)) ?? [$"{nameof(position)} est obligatoire."];
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));

        return GetAllStations()
            .Where(s => s.IsOpen && (needBike ? s.AvailableBikes > 0 : s.AvailableBikeStands > 0))
            .MinBy(s => DistanceMeters(position!, s.Position));
    }

    private List<JCDecauxContract> GetContracts() =>
        _contractsCache.Get(ContractsKey, _options.ContractsTtl, () => CallJCDecaux(_client.GetContracts));

    // toutes les stations en une requête : un seul appel JCDecaux par minute quel que soit le nombre de villes demandées
    private List<Station> GetAllStations() =>
        _stationsCache.Get(StationsKey, _options.StationsTtl, () => CallJCDecaux(_client.GetAllStations).Select(ToStation).ToList());

    // une erreur JCDecaux remonte au client sous forme de fault lisible plutôt qu'une erreur interne générique
    private T CallJCDecaux<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            _logger.LogError(e, "Appel JCDecaux en échec");
            throw new FaultException($"API JCDecaux indisponible : {e.Message}");
        }
    }

    private static Station ToStation(JCDecauxStation s) => new()
    {
        Number = s.Number,
        City = s.ContractName,
        Name = s.Name,
        Address = s.Address ?? "",
        Position = new Position(s.Position.Latitude, s.Position.Longitude, s.Name),
        // une station déconnectée a des disponibilités qui ne sont plus à jour
        IsOpen = s.Status == "OPEN" && s.Connected,
        AvailableBikes = s.TotalStands?.Availabilities.Bikes ?? 0,
        AvailableBikeStands = s.TotalStands?.Availabilities.Stands ?? 0
    };

    // "lyon", "Lyon" et "LYON" pareil, "Creteil" et "Créteil" aussi
    private static bool SameName(string a, string b) =>
        string.Compare(a.Trim(), b.Trim(), CultureInfo.InvariantCulture,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    // distance à vol d'oiseau (haversine), suffisant pour choisir la station la plus proche
    private static double DistanceMeters(Position a, Position b)
    {
        var dLat = ToRadians(b.Latitude - a.Latitude);
        var dLon = ToRadians(b.Longitude - a.Longitude);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(a.Latitude)) * Math.Cos(ToRadians(b.Latitude))
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Sqrt(h));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
