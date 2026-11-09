using System.Text.Json;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Messaging;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Polyveroo.TrackingService.Tests;

public class JobIntegrationTests
{
    [Fact]
    public void CreateAndAccept_PersistAcrossRestart_AndPublishTypedEvents()
    {
        var path = TestJobs.TempPath();
        try
        {
            var publisher = new RecordingJobPublisher();
            var first = TestJobs.Create(path, publisher);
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
                },
                // le topic de suivi de la livraison est créé à l'acceptation
                e => Assert.Equal(BrokerDestinations.DeliveryTrackingTopic(followId), e.Topic));
            var second = TestJobs.Create(path, publisher);
            Assert.Equal(JobStatus.ACCEPTED, second.GetJobByFollowId(followId).Status);
            second.CompleteJob(followId);
            Assert.Equal(JobStatus.DELIVERED, TestJobs.Create(path, publisher).GetJobByFollowId(followId).Status);
            Assert.Equal(3, publisher.Events.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BrokerFailure_KeepsEventForRetryAfterRestart()
    {
        var path = TestJobs.TempPath();
        try
        {
            var unavailable = new RecordingJobPublisher { Fail = true };
            var job = TestJobs.Create(path, unavailable).CreateJob(new Quote());
            Assert.Empty(unavailable.Events);
            var available = new RecordingJobPublisher();
            TestJobs.Create(path, available);
            Assert.Equal(job.Id,
                JsonSerializer.Deserialize<NewDeliveryJob>(Assert.Single(available.Events).Payload)!.JobId);
            Assert.Empty(new FileJobStore(path).Load().PendingEvents);
        }
        finally { File.Delete(path); }
    }
}
