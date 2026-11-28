using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Polyveroo.TrackingService.Tests;

// le verrou est par livreur : un livreur lent ne bloque pas les autres,
// mais pour un même livreur la fin d'une livraison attend la position en cours
public class TrackingLockTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly Guid _driverA = Guid.NewGuid();
    private readonly Guid _driverB = Guid.NewGuid();
    private readonly Guid _followA1 = Guid.NewGuid();
    private readonly Guid _followA2 = Guid.NewGuid();
    private readonly Guid _followB = Guid.NewGuid();
    private readonly BlockingDependencies _dependencies = new();
    private readonly OrderedPublisher _publisher = new();
    private readonly TrackingService _tracking;

    public TrackingLockTests()
    {
        _dependencies.Add(_followA1, _driverA);
        _dependencies.Add(_followA2, _driverA);
        _dependencies.Add(_followB, _driverB);
        _dependencies.BlockedDriver = _driverA;
        _tracking = new TrackingService(_dependencies, _publisher, NullLogger<TrackingService>.Instance);
    }

    public void Dispose() => _dependencies.Release.Set();

    [Fact]
    public async Task SlowDriver_DoesNotBlockOtherDrivers()
    {
        var slow = Task.Run(() => _tracking.UpdatePosition(_followA1, new Position(45.76, 4.83)));
        Assert.True(_dependencies.Entered.Wait(Timeout));

        // A est bloqué au milieu de sa mise à jour, B passe quand même
        var other = Task.Run(() => _tracking.UpdatePosition(_followB, new Position(45.77, 4.85)));
        await other.WaitAsync(Timeout);
        Assert.False(slow.IsCompleted);

        _dependencies.Release.Set();
        await slow.WaitAsync(Timeout);
    }

    [Fact]
    public async Task SameDriver_CompletionWaitsForPosition_AndComesLast()
    {
        var position = Task.Run(() => _tracking.UpdatePosition(_followA1, new Position(45.76, 4.83)));
        Assert.True(_dependencies.Entered.Wait(Timeout));

        // même livreur : la fin de sa 2e livraison doit attendre la position en cours
        var completion = Task.Run(() => _tracking.CompleteDelivery(_followA2));
        await Task.Delay(300);
        Assert.False(completion.IsCompleted);

        _dependencies.Release.Set();
        await position.WaitAsync(Timeout);
        await completion.WaitAsync(Timeout);

        // la position est aussi publiée sur A2 (regroupement), mais avant DeliveryCompleted
        var eventsA2 = _publisher.Events.Where(e => e.FollowId == _followA2).Select(e => e.Data).ToList();
        Assert.Collection(eventsA2,
            e => Assert.IsType<PositionUpdated>(e),
            e => Assert.IsType<DeliveryCompleted>(e));
    }

    private sealed class BlockingDependencies : ITrackingDependencies
    {
        private readonly ConcurrentDictionary<Guid, DeliveryJob> _jobs = new();
        public Guid BlockedDriver { get; set; }
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        public void Add(Guid followId, Guid driverId) =>
            _jobs[followId] = new DeliveryJob { FollowId = followId, DriverId = driverId, Status = JobStatus.ACCEPTED };

        public DeliveryJob GetJob(Guid followId) => _jobs[followId];

        public Driver GetDriver(Guid driverId) => new() { Id = driverId };

        public List<DeliveryJob> GetDriverJobs(Guid driverId) => _jobs.Values
            .Where(j => j.DriverId == driverId && j.Status is JobStatus.ACCEPTED or JobStatus.PICKED_UP)
            .ToList();

        public void UpdateDriverPosition(Guid driverId, Position position)
        {
            // simule un DriverService lent pour ce livreur
            if (driverId != BlockedDriver) return;
            Entered.Set();
            Release.Wait(Timeout);
        }

        public void PickUpJob(Guid followId) => _jobs[followId].Status = JobStatus.PICKED_UP;

        public void CompleteJob(Guid followId) => _jobs[followId].Status = JobStatus.DELIVERED;

        public void FailJob(Guid followId, FailureReason reason) => _jobs[followId].Status = JobStatus.FAILED;
    }

    private sealed class OrderedPublisher : ITrackingEventPublisher
    {
        private readonly ConcurrentQueue<(Guid FollowId, object Data)> _events = new();
        public List<(Guid FollowId, object Data)> Events => _events.ToList();

        public void Publish<T>(Guid followId, T data) => _events.Enqueue((followId, data!));
    }
}
