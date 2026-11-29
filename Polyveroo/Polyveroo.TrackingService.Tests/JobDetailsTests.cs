using CoreWCF;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Polyveroo.TrackingService.Tests;

// scénarios 3 et 4 : consultation d'une mission (trajet + regroupement) et prise en charge par un livreur
public class JobDetailsTests : IDisposable
{
    private static readonly Position Bellecour = new(45.7578, 4.8320, "Bellecour");
    private static readonly Position NearBellecour = new(45.7590, 4.8340, "à 200 m de Bellecour");
    private static readonly Position PartDieu = new(45.7606, 4.8596, "Part-Dieu");
    private static readonly Position Villeurbanne = new(45.7719, 4.8902, "Villeurbanne");

    private readonly TestDbFactory<JobDbContext> _database = TestJobs.Database();
    private readonly FakeJobDependencies _dependencies = new();
    private readonly JobService.JobService _jobs;

    public JobDetailsTests()
    {
        _jobs = TestJobs.Create(_database, dependencies: _dependencies);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public void GetJobDetails_ReturnsFastestRouteAndTour()
    {
        var driver = _dependencies.AddDriver();
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));

        var details = _jobs.GetJobDetails(job.Id, driver.Id);

        Assert.Equal(job.Id, details.Job.Id);
        Assert.Equal(1500, details.Job.Distance);
        Assert.Equal(TimeSpan.FromMinutes(5), details.Route.Duration);
        Assert.Equal(TimeSpan.FromMinutes(10), details.Tour.Duration);
        Assert.True(details.DeadlinesRespected);
        Assert.Empty(details.GroupedJobIds);
    }

    [Fact]
    public void GetJobDetails_GroupsNearbyPendingJob_NotFarOne()
    {
        var driver = _dependencies.AddDriver();
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        var nearby = _jobs.CreateJob(TestJobs.Quote(NearBellecour, PartDieu, TimeSpan.FromHours(1)));
        _jobs.CreateJob(TestJobs.Quote(Villeurbanne, Bellecour, TimeSpan.FromHours(1)));

        var details = _jobs.GetJobDetails(job.Id, driver.Id);

        Assert.Equal(new[] { nearby.Id }, details.GroupedJobIds);
        Assert.Equal(TimeSpan.FromMinutes(20), details.Tour.Duration);
        Assert.True(details.DeadlinesRespected);
    }

    [Fact]
    public void GetJobDetails_DoesNotGroup_WhenItWouldBeLate()
    {
        var driver = _dependencies.AddDriver();
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        // promise dans 15 min, la tournée à 2 missions dure 20 min
        _jobs.CreateJob(TestJobs.Quote(NearBellecour, PartDieu, TimeSpan.FromMinutes(15)));

        var details = _jobs.GetJobDetails(job.Id, driver.Id);

        Assert.Empty(details.GroupedJobIds);
        Assert.True(details.DeadlinesRespected);
        Assert.Equal(TimeSpan.FromMinutes(10), details.Tour.Duration);
    }

    [Fact]
    public void GetJobDetails_AddsJobToCurrentTour_AndReportsMissedDeadline()
    {
        var driver = _dependencies.AddDriver();
        var current = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromMinutes(15)));
        _jobs.AcceptJob(current.Id, driver.Id);
        var job = _jobs.CreateJob(TestJobs.Quote(Villeurbanne, PartDieu, TimeSpan.FromHours(1)));

        var details = _jobs.GetJobDetails(job.Id, driver.Id);

        // la tournée contient la mission en cours + la nouvelle, 20 min > 15 min promises pour la 1re
        var tourJobs = _dependencies.GroupedCalls[^1].Select(j => j.Id).ToList();
        Assert.Equal(new[] { current.Id, job.Id }, tourJobs);
        Assert.False(details.DeadlinesRespected);
    }

    [Fact]
    public void GetDriverTour_GroupsAllCurrentJobs()
    {
        var driver = _dependencies.AddDriver();
        Assert.Empty(_jobs.GetDriverTour(driver.Id).Steps);

        var first = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        var second = _jobs.CreateJob(TestJobs.Quote(Villeurbanne, PartDieu, TimeSpan.FromHours(1)));
        _jobs.AcceptJob(first.Id, driver.Id);
        _jobs.AcceptJob(second.Id, driver.Id);

        var tour = _jobs.GetDriverTour(driver.Id);

        var tourJobs = _dependencies.GroupedCalls[^1].Select(j => j.Id).OrderBy(id => id).ToList();
        Assert.Equal(new[] { first.Id, second.Id }.OrderBy(id => id), tourJobs);
        Assert.Equal(TimeSpan.FromMinutes(20), tour.Duration);
    }

    [Fact]
    public void OfflineDriver_CannotConsultNorAccept()
    {
        var driver = _dependencies.AddDriver(DriverStatus.OFFLINE);
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));

        Assert.Throws<FaultException>(() => _jobs.GetJobDetails(job.Id, driver.Id));
        Assert.Throws<FaultException>(() => _jobs.AcceptJob(job.Id, driver.Id));
        Assert.Equal(JobStatus.PENDING, _jobs.GetJob(job.Id).Status);
    }

    [Fact]
    public void UnknownDriverOrJob_GiveReadableFaults()
    {
        _dependencies.CreateUnknownDrivers = false;
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));

        var unknownDriver = Assert.Throws<FaultException>(() => _jobs.AcceptJob(job.Id, Guid.NewGuid()));
        Assert.Contains("DriverService", unknownDriver.Message);
        Assert.Throws<FaultException>(() => _jobs.GetJob(Guid.NewGuid()));
        Assert.Throws<FaultException>(() => _jobs.AcceptJob(Guid.NewGuid(), _dependencies.AddDriver().Id));
    }

    [Fact]
    public void AcceptAndComplete_UpdateDriverStatus()
    {
        var driver = _dependencies.AddDriver();
        var first = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        var second = _jobs.CreateJob(TestJobs.Quote(NearBellecour, PartDieu, TimeSpan.FromHours(1)));

        var firstFollowId = _jobs.AcceptJob(first.Id, driver.Id);
        var secondFollowId = _jobs.AcceptJob(second.Id, driver.Id);
        Assert.Equal(DriverStatus.DELIVERING, driver.Status);
        Assert.Equal(2, _jobs.GetDriverJobs(driver.Id).Count);
        Assert.Empty(_jobs.GetPendingJobs());

        _jobs.CompleteJob(firstFollowId);
        Assert.Equal(DriverStatus.DELIVERING, driver.Status);
        _jobs.CompleteJob(secondFollowId);
        Assert.Equal(DriverStatus.AVAILABLE, driver.Status);
        Assert.Empty(_jobs.GetDriverJobs(driver.Id));
    }

    [Fact]
    public void AcceptedJob_CanNoLongerBeConsultedNorAcceptedTwice()
    {
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        var followId = _jobs.AcceptJob(job.Id, _dependencies.AddDriver().Id);

        Assert.Equal(followId, _jobs.GetJob(job.Id).FollowId);
        Assert.Throws<FaultException>(() => _jobs.AcceptJob(job.Id, _dependencies.AddDriver().Id));
        Assert.Throws<FaultException>(() => _jobs.GetJobDetails(job.Id, _dependencies.AddDriver().Id));
    }

    [Fact]
    public void PickUp_OnlyForAcceptedJob()
    {
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromHours(1)));
        var followId = _jobs.AcceptJob(job.Id, _dependencies.AddDriver().Id);

        _jobs.PickUpJob(followId);
        _jobs.PickUpJob(followId);
        Assert.Equal(JobStatus.PICKED_UP, _jobs.GetJob(job.Id).Status);

        _jobs.CompleteJob(followId);
        Assert.Throws<FaultException>(() => _jobs.PickUpJob(followId));
    }

    [Fact]
    public void CreateJob_SetsDeadlineFromQuote()
    {
        var before = DateTime.UtcNow;
        var job = _jobs.CreateJob(TestJobs.Quote(Bellecour, PartDieu, TimeSpan.FromMinutes(40)));

        Assert.InRange(job.Deadline, before.AddMinutes(40), DateTime.UtcNow.AddMinutes(40));
        Assert.Throws<FaultException>(() => _jobs.CreateJob(null!));
    }
}
