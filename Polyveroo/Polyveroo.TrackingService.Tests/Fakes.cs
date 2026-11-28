using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.TrackingService.Tests;

// DriverService et RoutingService en mémoire pour tester JobService sans lancer les autres services
internal sealed class FakeJobDependencies : IJobDependencies
{
    public Dictionary<Guid, Driver> Drivers { get; } = new();
    public bool CreateUnknownDrivers { get; set; } = true;
    public TimeSpan TourDurationPerJob { get; set; } = TimeSpan.FromMinutes(10);
    public List<List<DeliveryJob>> GroupedCalls { get; } = new();

    public Driver AddDriver(DriverStatus status = DriverStatus.AVAILABLE)
    {
        var driver = new Driver { Name = "Test", Status = status, Position = new Position(45.760, 4.835) };
        Drivers[driver.Id] = driver;
        return driver;
    }

    public Driver GetDriver(Guid driverId)
    {
        if (Drivers.TryGetValue(driverId, out var driver))
            return driver;
        if (!CreateUnknownDrivers)
            throw new System.ServiceModel.FaultException($"Livreur {driverId} introuvable.");
        driver = new Driver { Id = driverId, Status = DriverStatus.AVAILABLE, Position = new Position(45.760, 4.835) };
        Drivers[driverId] = driver;
        return driver;
    }

    public void SetDriverStatus(Guid driverId, DriverStatus status) => GetDriver(driverId).Status = status;

    public Route ComputeFastestRoute(Position from, Position to) =>
        new() { Distance = 1200, Duration = TimeSpan.FromMinutes(5) };

    public Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs)
    {
        GroupedCalls.Add(jobs);
        return new Route { Distance = 1000 * jobs.Count, Duration = TourDurationPerJob * jobs.Count };
    }
}

internal sealed class FakeQuoteDependencies : Polyveroo.QuoteService.IQuoteDependencies
{
    public Quote? CreatedFrom { get; private set; }
    public bool FailCreateJob { get; set; }

    public Route ComputeRoute(Position from, Position to) =>
        new() { Distance = 2500, Duration = TimeSpan.FromMinutes(12) };

    // par défaut 3 livreurs libres, les tests peuvent changer la liste
    public List<Driver> Drivers { get; } = new()
    {
        new Driver { Status = DriverStatus.AVAILABLE },
        new Driver { Status = DriverStatus.AVAILABLE },
        new Driver { Status = DriverStatus.AVAILABLE }
    };

    public List<Driver> GetAvailableDrivers(Position pickup) => Drivers;

    public DeliveryJob CreateJob(Quote quote)
    {
        if (FailCreateJob)
            throw new System.ServiceModel.CommunicationException("JobService arrêté");
        CreatedFrom = quote;
        return new DeliveryJob { QuoteId = quote.Id, Distance = quote.Distance };
    }

    public DeliveryJob GetJob(Guid jobId) => new() { Id = jobId };
}

internal sealed class RecordingJobPublisher : IJobEventPublisher
{
    public bool Fail { get; set; }
    public List<PendingJobEvent> Events { get; } = new();

    public void Publish(PendingJobEvent jobEvent)
    {
        if (Fail) throw new InvalidOperationException("Broker unavailable");
        Events.Add(jobEvent);
    }
}

// base SQLite en mémoire avec le même modèle EF que PostgreSQL : pas besoin de docker pour les tests.
// la connexion reste ouverte tant que la factory vit, donc deux services créés avec la même factory
// voient les mêmes données (comme un redémarrage du service sur la même base)
internal sealed class TestDbFactory<T> : IDbContextFactory<T>, IDisposable where T : DbContext
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly Func<DbContextOptions<T>, T> _create;

    public TestDbFactory(Func<DbContextOptions<T>, T> create)
    {
        _create = create;
        _connection.Open();
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public T CreateDbContext() => _create(new DbContextOptionsBuilder<T>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();
}

internal static class TestJobs
{
    public static TestDbFactory<JobDbContext> Database() => new(options => new JobDbContext(options));

    public static JobService.JobService Create(IDbContextFactory<JobDbContext> database, IJobEventPublisher? publisher = null,
        IJobDependencies? dependencies = null) =>
        new(database, publisher ?? new RecordingJobPublisher(), dependencies ?? new FakeJobDependencies(),
            Options.Create(new JobOptions()), NullLogger<JobService.JobService>.Instance);

    public static Quote Quote(Position pickup, Position dropoff, TimeSpan estimatedTime) => new()
    {
        Request = new DeliveryRequest { Pickup = pickup, Dropoff = dropoff },
        Price = 8m,
        Distance = 1500,
        EstimatedTime = estimatedTime
    };

    // un devis valide quelconque quand le trajet n'a pas d'importance
    public static Quote AnyQuote() => Quote(new Position(45.7578, 4.8320), new Position(45.7606, 4.8596), TimeSpan.FromHours(1));
}
