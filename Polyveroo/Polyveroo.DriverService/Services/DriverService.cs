using CoreWCF;
using Microsoft.Extensions.Options;
using Polyveroo.DriverService.Storage;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.DriverService.Services;

public class DriverService : IDriverService
{
    private readonly DriverStore _store;
    private readonly DriverOptions _options;
    private readonly ILogger<DriverService> _logger;

    public DriverService(DriverStore store, IOptions<DriverOptions> options, ILogger<DriverService> logger)
    {
        _store = store;
        _options = options.Value;
        _logger = logger;
    }

    // crée un livreur (hors ligne au départ). Appelée la 1re fois qu'un livreur ouvre l'espace livreur du front, et par le livreur auto
    public Driver CreateDriver(Driver driver)
    {
        if (driver is null)
            throw new FaultException($"{nameof(driver)} est obligatoire.");

        var errors = ValidateName(driver.Name);
        var position = driver.Position ?? new Position();
        if (position.Latitude != 0 || position.Longitude != 0)
            errors.AddRange(position.Validate("driver.Position"));
        ThrowIfAny(errors);

        var created = _store.Add(new Driver
        {
            Name = driver.Name.Trim(),
            Status = DriverStatus.OFFLINE,
            Position = position
        });
        _logger.LogInformation("Livreur {DriverId} ({Name}) créé", created.Id, created.Name);
        return created;
    }

    // renvoie un livreur. Appelée toutes les 2 s par l'espace livreur du front (statut, position), et par JobService / TrackingService
    public Driver GetDriver(Guid driverId) => _store.Get(driverId) ?? throw NotFound(driverId);

    // liste tous les livreurs. Appelée à l'ouverture de l'espace livreur (retrouver son livreur par son nom) et par la vue campus de l'admin
    public List<Driver> GetDrivers() => _store.GetAll();

    // renomme un livreur. Pas utilisée par le front (tests Postman)
    public Driver UpdateDriver(Driver driver)
    {
        if (driver is null)
            throw new FaultException($"{nameof(driver)} est obligatoire.");
        ThrowIfAny(ValidateName(driver.Name));

        var name = driver.Name.Trim();
        return _store.Update(driver.Id, d => d.Name = name) ?? throw NotFound(driver.Id);
    }

    // supprime un livreur, refusé s'il est en livraison. Pas utilisée par le front (tests Postman)
    public void DeleteDriver(Guid driverId)
    {
        var removed = _store.Remove(driverId, d =>
        {
            if (d.Status == DriverStatus.DELIVERING)
                throw new FaultException($"Le livreur {driverId} est en livraison, il ne peut pas être supprimé.");
        });
        if (!removed)
            throw NotFound(driverId);

        _logger.LogInformation("Livreur {DriverId} supprimé", driverId);
    }

    // livreurs en ligne proches d'une position, du plus proche au plus loin. Appelée par QuoteService à chaque devis (quand on choisit un créneau dans le front)
    public List<Driver> GetAvailableDrivers(Position position)
    {
        ThrowIfAny(position?.Validate(nameof(position)) ?? [$"{nameof(position)} est obligatoire."]);

        return _store.GetAll()
            .Where(d => d.Status != DriverStatus.OFFLINE && d.Position.Validate().Count == 0)
            .Select(d => (Driver: d, Distance: d.Position.DistanceTo(position!)))
            .Where(x => x.Distance <= _options.SearchRadiusMeters)
            .OrderBy(x => x.Distance)
            .Select(x => x.Driver)
            .ToList();
    }

    // change le statut du livreur. Appelée quand on clique sur « Passer en ligne » / « Passer hors ligne » dans l'espace livreur, et par JobService (DELIVERING / AVAILABLE)
    public void SetStatus(Guid driverId, DriverStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new FaultException($"{nameof(status)} est invalide.");

        _ = _store.Update(driverId, d => d.Status = status) ?? throw NotFound(driverId);
        _logger.LogInformation("Livreur {DriverId} -> {Status}", driverId, status);
    }

    // enregistre la position du livreur. Appelée quand il passe en ligne dans l'espace livreur, puis par TrackingService pendant qu'il roule
    public void UpdatePosition(Guid driverId, Position position)
    {
        ThrowIfAny(position?.Validate(nameof(position)) ?? [$"{nameof(position)} est obligatoire."]);

        var copy = new Position(position!.Latitude, position.Longitude, position.Name);
        _ = _store.Update(driverId, d => d.Position = copy) ?? throw NotFound(driverId);
        _logger.LogDebug("Livreur {DriverId} en {Position}", driverId, copy);
    }

    // erreur si le nom est vide
    private static List<string> ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? ["Name est obligatoire."] : [];

    // lève une erreur SOAP avec tous les messages, s'il y en a
    private static void ThrowIfAny(List<string> errors)
    {
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));
    }

    // erreur « livreur introuvable »
    private static FaultException NotFound(Guid driverId) => new($"Livreur {driverId} introuvable.");
}
