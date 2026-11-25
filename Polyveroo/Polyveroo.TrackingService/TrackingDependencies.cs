using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.TrackingService;

public interface ITrackingDependencies
{
    DeliveryJob GetJob(Guid followId);
    Driver GetDriver(Guid driverId);
    List<DeliveryJob> GetDriverJobs(Guid driverId);
    void UpdateDriverPosition(Guid driverId, Position position);
    void PickUpJob(Guid followId);
    void CompleteJob(Guid followId);
    void FailJob(Guid followId, FailureReason reason);
}

public sealed class TrackingDependencies : ITrackingDependencies
{
    private readonly ChannelFactory<IJobService> _jobs;
    private readonly ChannelFactory<IDriverService> _drivers;
    public TrackingDependencies(IOptions<TrackingOptions> options)
    {
        _jobs = CreateFactory<IJobService>(options.Value.JobServiceUrl);
        _drivers = CreateFactory<IDriverService>(options.Value.DriverServiceUrl);
    }
    public DeliveryJob GetJob(Guid id) => Call(_jobs, c => c.GetJobByFollowId(id));
    public Driver GetDriver(Guid id) => Call(_drivers, c => c.GetDriver(id));
    public List<DeliveryJob> GetDriverJobs(Guid id) => Call(_jobs, c => c.GetDriverJobs(id));
    public void UpdateDriverPosition(Guid id, Position position) => Call(_drivers, c => { c.UpdatePosition(id, position); return true; });
    public void PickUpJob(Guid id) => Call(_jobs, c => { c.PickUpJob(id); return true; });
    public void CompleteJob(Guid id) => Call(_jobs, c => { c.CompleteJob(id); return true; });
    public void FailJob(Guid id, FailureReason reason) => Call(_jobs, c => { c.FailJob(id, reason); return true; });
    private static ChannelFactory<T> CreateFactory<T>(string url) where T : class =>
        new(new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(10), OpenTimeout = TimeSpan.FromSeconds(10) }, new EndpointAddress(url));
    private static TResult Call<T, TResult>(ChannelFactory<T> factory, Func<T, TResult> action) where T : class
    {
        var client = factory.CreateChannel();
        var channel = (IClientChannel)client;
        try { var result = action(client); channel.Close(); return result; }
        catch { channel.Abort(); throw; }
    }
}
