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
        using var database = TestJobs.Database();
        var publisher = new RecordingJobPublisher();
        var first = TestJobs.Create(database, publisher);
        var job = first.CreateJob(TestJobs.AnyQuote());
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

        // "redémarrage" : un nouveau service sur la même base retrouve la mission
        var second = TestJobs.Create(database, publisher);
        var reloaded = second.GetJobByFollowId(followId);
        Assert.Equal(JobStatus.ACCEPTED, reloaded.Status);
        Assert.Equal(driverId, reloaded.DriverId);
        Assert.Equal(job.Request.Pickup.Latitude, reloaded.Request.Pickup.Latitude);
        Assert.Equal(job.Deadline, reloaded.Deadline);
        second.CompleteJob(followId);
        Assert.Equal(JobStatus.DELIVERED, TestJobs.Create(database, publisher).GetJobByFollowId(followId).Status);
        Assert.Equal(3, publisher.Events.Count);
    }

    [Fact]
    public void BrokerFailure_KeepsEventInDatabaseForRetryAfterRestart()
    {
        using var database = TestJobs.Database();
        var unavailable = new RecordingJobPublisher { Fail = true };
        var job = TestJobs.Create(database, unavailable).CreateJob(TestJobs.AnyQuote());
        Assert.Empty(unavailable.Events);

        var available = new RecordingJobPublisher();
        TestJobs.Create(database, available);
        Assert.Equal(job.Id,
            JsonSerializer.Deserialize<NewDeliveryJob>(Assert.Single(available.Events).Payload)!.JobId);
        using var db = database.CreateDbContext();
        Assert.Empty(db.PendingEvents);
    }

    [Fact]
    public void ConcurrentAcceptance_OnlyOneDriverGetsTheJob()
    {
        using var database = TestJobs.Database();
        var jobs = TestJobs.Create(database);
        var job = jobs.CreateJob(TestJobs.AnyQuote());

        // 2 lectures avant la 1re écriture, comme 2 instances de JobService qui reçoivent AcceptJob en même temps
        using var first = database.CreateDbContext();
        using var second = database.CreateDbContext();
        var firstCopy = first.Jobs.Single(j => j.Id == job.Id);
        var secondCopy = second.Jobs.Single(j => j.Id == job.Id);
        firstCopy.Status = JobStatus.ACCEPTED;
        first.SaveChanges();
        secondCopy.Status = JobStatus.ACCEPTED;
        Assert.Throws<Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>(() => second.SaveChanges());
    }
}
