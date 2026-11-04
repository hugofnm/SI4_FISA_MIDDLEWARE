using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Polyveroo.TrackingService.Tests;

public class JobIntegrationTests
{
    [Fact]
    public void CreateAndAccept_PersistAcrossRestart_AndPublishTypedEvents()
    {
        var path = Path.Combine(Path.GetTempPath(), $"polyveroo-{Guid.NewGuid():N}.json");
        try
        {
            var publisher = new RecordingPublisher();
            var first = CreateService(path, publisher);
            var job = first.CreateJob(new Quote());
            var driverId = Guid.NewGuid();
            var followId = first.AcceptJob(job.Id, driverId);

            Assert.Collection(publisher.Events,
                e => Assert.Equal(job.Id, JsonSerializer.Deserialize<NewDeliveryJob>(e.Payload)!.JobId),
                e =>
                {
                    var accepted = JsonSerializer.Deserialize<JobAccepted>(e.Payload)!;
                    Assert.Equal(job.Id, accepted.JobId);
                    Assert.Equal(driverId, accepted.DriverId);
                    Assert.Equal(followId, accepted.FollowId);
                });
            var second = CreateService(path, publisher);
            Assert.Equal(JobStatus.ACCEPTED, second.GetJobByFollowId(followId).Status);
            second.CompleteJob(followId);
            Assert.Equal(JobStatus.DELIVERED, CreateService(path, publisher).GetJobByFollowId(followId).Status);
            Assert.Equal(2, publisher.Events.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BrokerFailure_KeepsEventForRetryAfterRestart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"polyveroo-{Guid.NewGuid():N}.json");
        try
        {
            var unavailable = new RecordingPublisher { Fail = true };
            var job = CreateService(path, unavailable).CreateJob(new Quote());
            Assert.Empty(unavailable.Events);
            var available = new RecordingPublisher();
            CreateService(path, available);
            Assert.Equal(job.Id,
                JsonSerializer.Deserialize<NewDeliveryJob>(Assert.Single(available.Events).Payload)!.JobId);
            Assert.Empty(new FileJobStore(path).Load().PendingEvents);
        }
        finally { File.Delete(path); }
    }

    private static JobService.JobService CreateService(string path, RecordingPublisher publisher) =>
        new(new FileJobStore(path), publisher, NullLogger<JobService.JobService>.Instance);

    private sealed class RecordingPublisher : IJobEventPublisher
    {
        public bool Fail { get; set; }
        public List<PendingJobEvent> Events { get; } = [];
        public void Publish(PendingJobEvent jobEvent)
        {
            if (Fail) throw new InvalidOperationException("Broker unavailable");
            Events.Add(jobEvent);
        }
    }
}
