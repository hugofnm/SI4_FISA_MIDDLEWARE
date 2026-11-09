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

internal static class TestJobs
{
    public static JobService.JobService Create(string path, IJobEventPublisher? publisher = null,
        IJobDependencies? dependencies = null) =>
        new(new FileJobStore(path), publisher ?? new RecordingJobPublisher(), dependencies ?? new FakeJobDependencies(),
            Options.Create(new JobOptions()), NullLogger<JobService.JobService>.Instance);

    public static string TempPath() => Path.Combine(Path.GetTempPath(), $"polyveroo-tests-{Guid.NewGuid():N}.json");

    public static Quote Quote(Position pickup, Position dropoff, TimeSpan estimatedTime) => new()
    {
        Request = new DeliveryRequest { Pickup = pickup, Dropoff = dropoff },
        Price = 8m,
        Distance = 1500,
        EstimatedTime = estimatedTime
    };
}
