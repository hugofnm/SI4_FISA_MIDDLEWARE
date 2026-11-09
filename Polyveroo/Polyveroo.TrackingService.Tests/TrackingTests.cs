using CoreWCF;
using Microsoft.Extensions.Logging.Abstractions;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Polyveroo.TrackingService;
using Xunit;

namespace Polyveroo.TrackingService.Tests;

public class TrackingTests
{
    private readonly Guid _followId = Guid.NewGuid();
    private readonly FakeDependencies _dependencies = new();
    private readonly FakePublisher _publisher = new();
    private TrackingService CreateService() => new(_dependencies, _publisher, NullLogger<TrackingService>.Instance);

    [Fact]
    public void GetDeliveryStatus_ReturnsCurrentStateWithoutBroker()
    {
        _publisher.Fail = true;
        _dependencies.Job.Status = JobStatus.DELIVERED;
        _dependencies.Driver.Position = new Position(43.7, 7.2);

        var status = CreateService().GetDeliveryStatus(_followId);

        Assert.Equal(_followId, status.FollowId);
        Assert.Equal(JobStatus.DELIVERED, status.Status);
        Assert.Equal(43.7, status.Position.Latitude);
        Assert.Equal(7.2, status.Position.Longitude);
        Assert.Equal(_dependencies.Job.DriverId, _dependencies.RequestedDriver);
        Assert.Empty(_publisher.Events);
    }

    [Fact]
    public void GetDeliveryStatus_ReportsInvalidOrMissingData()
    {
        var service = CreateService();
        Assert.Throws<FaultException>(() => service.GetDeliveryStatus(Guid.Empty));
        _dependencies.MissingJob = true;
        Assert.Throws<FaultException>(() => service.GetDeliveryStatus(_followId));
        _dependencies.MissingJob = false;
        _dependencies.Job.DriverId = null;
        Assert.Throws<FaultException>(() => service.GetDeliveryStatus(_followId));
        _dependencies.Job.DriverId = Guid.NewGuid();
        _dependencies.MissingDriver = true;
        Assert.Throws<FaultException>(() => service.GetDeliveryStatus(_followId));
    }

    [Fact]
    public void UpdatePosition_UpdatesDriverAndPublishesEvent()
    {
        var position = new Position(43.7, 7.2);
        CreateService().UpdatePosition(_followId, position);
        Assert.Equal(_dependencies.Job.DriverId, _dependencies.UpdatedDriver);
        var message = Assert.IsType<PositionUpdated>(Assert.Single(_publisher.Events));
        Assert.Equal(_followId, message.FollowId);
        Assert.Equal(position.Latitude, message.Position.Latitude);
        Assert.Equal(position.Longitude, message.Position.Longitude);
    }

    [Fact]
    public void InvalidPositionAndInactiveJob_DoNotPublish()
    {
        var service = CreateService();
        Assert.Throws<FaultException>(() => service.UpdatePosition(_followId, new Position(91, 5)));
        _dependencies.Job.Status = JobStatus.DELIVERED;
        Assert.Throws<FaultException>(() => service.UpdatePosition(_followId, new Position(43, 7)));
        Assert.Empty(_publisher.Events);
        Assert.Null(_dependencies.UpdatedDriver);
    }

    [Fact]
    public void Completion_IsIdempotent_AndPreventsFurtherUpdates()
    {
        var service = CreateService();
        service.CompleteDelivery(_followId);
        service.CompleteDelivery(_followId);
        Assert.Equal(JobStatus.DELIVERED, _dependencies.Job.Status);
        Assert.Equal(_followId, Assert.IsType<DeliveryCompleted>(Assert.Single(_publisher.Events)).FollowId);
        Assert.Throws<FaultException>(() => service.UpdatePosition(_followId, new Position(43, 7)));
    }

    [Fact]
    public void BrokerFailure_LeavesJobActiveForRetry()
    {
        _publisher.Fail = true;
        Assert.Throws<FaultException>(() => CreateService().CompleteDelivery(_followId));
        Assert.Equal(JobStatus.ACCEPTED, _dependencies.Job.Status);
    }

    [Fact]
    public void JobService_ResolvesFollowIdAndMarksDelivered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"polyveroo-tests-{Guid.NewGuid():N}.json");
        try
        {
            var jobs = TestJobs.Create(path);
            var created = jobs.CreateJob(new Quote());
            var followId = jobs.AcceptJob(created.Id, Guid.NewGuid());
            Assert.Equal(JobStatus.ACCEPTED, jobs.GetJobByFollowId(followId).Status);
            jobs.CompleteJob(followId);
            jobs.CompleteJob(followId);
            Assert.Equal(JobStatus.DELIVERED, jobs.GetJobByFollowId(followId).Status);
            Assert.Throws<FaultException>(() => jobs.GetJobByFollowId(Guid.NewGuid()));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UpdatePosition_PublishesToEveryActiveDeliveryOfTheDriver()
    {
        // livreur avec 2 livraisons regroupées : les 2 clients doivent recevoir la position
        var otherFollowId = Guid.NewGuid();
        _dependencies.DriverJobs.Add(new DeliveryJob { FollowId = _followId, Status = JobStatus.ACCEPTED });
        _dependencies.DriverJobs.Add(new DeliveryJob { FollowId = otherFollowId, Status = JobStatus.PICKED_UP });

        CreateService().UpdatePosition(_followId, new Position(43.7, 7.2));

        var followIds = _publisher.Events.Cast<PositionUpdated>().Select(e => e.FollowId).ToList();
        Assert.Equal(new[] { _followId, otherFollowId }, followIds);
    }

    [Fact]
    public void ConfirmPickup_PublishesOnceAndMarksPickedUp()
    {
        var service = CreateService();
        service.ConfirmPickup(_followId);
        service.ConfirmPickup(_followId);
        Assert.Equal(JobStatus.PICKED_UP, _dependencies.Job.Status);
        Assert.Equal(_followId, Assert.IsType<DeliveryPickedUp>(Assert.Single(_publisher.Events)).FollowId);

        // une fois récupéré on peut toujours envoyer sa position et terminer
        service.UpdatePosition(_followId, new Position(43.7, 7.2));
        service.CompleteDelivery(_followId);
        Assert.Equal(JobStatus.DELIVERED, _dependencies.Job.Status);
    }

    [Fact]
    public void ConfirmPickup_RefusedWhenDelivered()
    {
        _dependencies.Job.Status = JobStatus.DELIVERED;
        Assert.Throws<FaultException>(() => CreateService().ConfirmPickup(_followId));
        Assert.Empty(_publisher.Events);
    }

    private sealed class FakeDependencies : ITrackingDependencies
    {
        public DeliveryJob Job { get; } = new() { Status = JobStatus.ACCEPTED, DriverId = Guid.NewGuid() };
        public List<DeliveryJob> DriverJobs { get; } = new();
        public Driver Driver { get; } = new();
        public bool MissingJob { get; set; }
        public bool MissingDriver { get; set; }
        public Guid? RequestedDriver { get; private set; }
        public Guid? UpdatedDriver { get; private set; }
        public DeliveryJob GetJob(Guid followId) => MissingJob ? throw new FaultException("Suivi introuvable.") : Job;
        public Driver GetDriver(Guid driverId)
        {
            RequestedDriver = driverId;
            return MissingDriver ? throw new FaultException("Livreur introuvable.") : Driver;
        }
        public List<DeliveryJob> GetDriverJobs(Guid driverId) => DriverJobs;
        public void UpdateDriverPosition(Guid driverId, Position position) => UpdatedDriver = driverId;
        public void PickUpJob(Guid followId) => Job.Status = JobStatus.PICKED_UP;
        public void CompleteJob(Guid followId) => Job.Status = JobStatus.DELIVERED;
    }
    private sealed class FakePublisher : ITrackingEventPublisher
    {
        public List<object> Events { get; } = [];
        public bool Fail { get; set; }
        public void Publish<T>(Guid followId, T data)
        {
            if (Fail) throw new InvalidOperationException("Broker unavailable");
            Events.Add(data!);
        }
    }
}
