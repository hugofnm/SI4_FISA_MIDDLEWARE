using System.Globalization;
using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.JCDecauxProxyService.JCDecaux;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JCDecauxProxyService.Services;

public class JCDecauxProxyService : IJCDecauxProxyService
{
    private const string ContractsKey = "contracts";

    private readonly JCDecauxClient _client;
    private readonly Cache<List<JCDecauxContract>> _contractsCache;
    private readonly StationsRefresher _stations;
    private readonly JCDecauxOptions _options;
    private readonly ILogger<JCDecauxProxyService> _logger;

    public JCDecauxProxyService(
        JCDecauxClient client,
        Cache<List<JCDecauxContract>> contractsCache,
        StationsRefresher stations,
        IOptions<JCDecauxOptions> options,
        ILogger<JCDecauxProxyService> logger)
    {
        _client = client;
        _contractsCache = contractsCache;
        _stations = stations;
        _options = options.Value;
        _logger = logger;
    }

    // stations Vélo'v d'une ville. Pas utilisée par le front (tests Postman)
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

    // station ouverte la plus proche avec un vélo (needBike) ou une place libre. Appelée par RoutingService pour savoir si un trajet en Vélo'v est possible
    public Station? GetClosestStation(Position position, bool needBike)
    {
        var errors = position?.Validate(nameof(position)) ?? [$"{nameof(position)} est obligatoire."];
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));

        return GetAllStations()
            .Where(s => s.IsOpen && (needBike ? s.AvailableBikes > 0 : s.AvailableBikeStands > 0))
            .MinBy(s => position!.DistanceTo(s.Position));
    }

    // contrats JCDecaux (villes couvertes), gardés en cache
    private List<JCDecauxContract> GetContracts() =>
        _contractsCache.Get(ContractsKey, _options.ContractsTtl, () => CallJCDecaux(_client.GetContracts));

    // stations de Lyon déjà chargées en tâche de fond par StationsRefresher, erreur si pas encore chargées
    private List<Station> GetAllStations() =>
        _stations.Stations ?? throw new FaultException("API JCDecaux indisponible : stations pas encore chargées.");

    // appelle l'API JCDecaux et transforme une panne en erreur SOAP lisible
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

    // convertit une station JCDecaux en Station du projet. Utilisée par StationsRefresher
    public static Station ToStation(JCDecauxStation s) => new()
    {
        Number = s.Number,
        City = s.ContractName,
        Name = s.Name,
        Address = s.Address ?? "",
        Position = new Position(s.Position.Latitude, s.Position.Longitude, s.Name),
        IsOpen = s.Status == "OPEN",
        AvailableBikes = s.AvailableBikes,
        AvailableBikeStands = s.AvailableBikeStands
    };

    // compare deux noms de ville sans tenir compte de la casse ni des accents
    private static bool SameName(string a, string b) =>
        string.Compare(a.Trim(), b.Trim(), CultureInfo.InvariantCulture,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;
}
