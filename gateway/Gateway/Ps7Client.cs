using System.Runtime.CompilerServices;
using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Route = Polyveroo.SharedLibrary.Models.Route;

namespace Gateway;

public interface IPs7Client
{
    DeliveryJob GetJob(Guid jobId);
    DeliveryStatus GetDeliveryStatus(Guid followId);
    Driver GetDriver(Guid driverId);
    Quote RequestQuote(DeliveryRequest request);
    DeliveryJob AcceptQuote(Guid quoteId);
    void CancelJob(Guid jobId);
    Route ComputeFastestRoute(Position from, Position to);

    // côté livreur
    List<Driver> GetDrivers();
    Driver CreateDriver(Driver driver);
    void SetDriverStatus(Guid driverId, DriverStatus status);
    void UpdateDriverPosition(Guid driverId, Position position);
    List<DeliveryJob> GetPendingJobs();
    List<DeliveryJob> GetDriverJobs(Guid driverId);
    JobDetails GetJobDetails(Guid jobId, Guid driverId);
    Route GetDriverTour(Guid driverId);
    Guid AcceptJob(Guid jobId, Guid driverId);
    DeliveryJob GetJobByFollowId(Guid followId);
    void UpdateTrackingPosition(Guid followId, Position position);
    void ConfirmPickup(Guid followId);
    void CompleteDelivery(Guid followId);
    void ReportFailure(Guid followId, FailureReason reason);
}

// même principe que QuoteDependencies
public sealed class Ps7Client : IPs7Client
{
    private readonly ChannelFactory<IQuoteService> _quotes;
    private readonly ChannelFactory<IJobService> _jobs;
    private readonly ChannelFactory<IDriverService> _drivers;
    private readonly ChannelFactory<ITrackingService> _tracking;
    private readonly ChannelFactory<IRoutingService> _routing;

    public Ps7Client(IOptions<GatewayOptions> options)
    {
        var settings = options.Value;
        _quotes = CreateFactory<IQuoteService>(settings.QuoteServiceUrl);
        _jobs = CreateFactory<IJobService>(settings.JobServiceUrl);
        _drivers = CreateFactory<IDriverService>(settings.DriverServiceUrl);
        _tracking = CreateFactory<ITrackingService>(settings.TrackingServiceUrl);
        _routing = CreateFactory<IRoutingService>(settings.RoutingServiceUrl);
    }

    public DeliveryJob GetJob(Guid jobId) => Call(_jobs, client => client.GetJob(jobId));
    public DeliveryStatus GetDeliveryStatus(Guid followId) => Call(_tracking, client => client.GetDeliveryStatus(followId));
    public Driver GetDriver(Guid driverId) => Call(_drivers, client => client.GetDriver(driverId));
    public Quote RequestQuote(DeliveryRequest request) => Call(_quotes, client => client.RequestQuote(request));
    public DeliveryJob AcceptQuote(Guid quoteId) => Call(_quotes, client => client.AcceptQuote(quoteId));
    public void CancelJob(Guid jobId) => Call(_jobs, client => client.CancelJob(jobId));
    public Route ComputeFastestRoute(Position from, Position to) => Call(_routing, client => client.ComputeFastestRoute(from, to));

    public List<Driver> GetDrivers() => Call(_drivers, client => client.GetDrivers());
    public Driver CreateDriver(Driver driver) => Call(_drivers, client => client.CreateDriver(driver));
    public void SetDriverStatus(Guid driverId, DriverStatus status) => Call(_drivers, client => client.SetStatus(driverId, status));
    public void UpdateDriverPosition(Guid driverId, Position position) => Call(_drivers, client => client.UpdatePosition(driverId, position));
    public List<DeliveryJob> GetPendingJobs() => Call(_jobs, client => client.GetPendingJobs());
    public List<DeliveryJob> GetDriverJobs(Guid driverId) => Call(_jobs, client => client.GetDriverJobs(driverId));
    public JobDetails GetJobDetails(Guid jobId, Guid driverId) => Call(_jobs, client => client.GetJobDetails(jobId, driverId));
    public Route GetDriverTour(Guid driverId) => Call(_jobs, client => client.GetDriverTour(driverId));
    public Guid AcceptJob(Guid jobId, Guid driverId) => Call(_jobs, client => client.AcceptJob(jobId, driverId));
    public DeliveryJob GetJobByFollowId(Guid followId) => Call(_jobs, client => client.GetJobByFollowId(followId));
    public void UpdateTrackingPosition(Guid followId, Position position) => Call(_tracking, client => client.UpdatePosition(followId, position));
    public void ConfirmPickup(Guid followId) => Call(_tracking, client => client.ConfirmPickup(followId));
    public void CompleteDelivery(Guid followId) => Call(_tracking, client => client.CompleteDelivery(followId));
    public void ReportFailure(Guid followId, FailureReason reason) => Call(_tracking, client => client.ReportFailure(followId, reason));

    private static ChannelFactory<T> CreateFactory<T>(string url) where T : class
    {
        return new ChannelFactory<T>(
            // 30 s pour GetJobDetails qui appelle le routage
            // 4 Mo : JobDetails contient les tracés ORS
            new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(30), OpenTimeout = TimeSpan.FromSeconds(10),
                MaxReceivedMessageSize = 4 * 1024 * 1024 },
            new EndpointAddress(url));
    }

    private static TResult Call<T, TResult>(ChannelFactory<T> factory, Func<T, TResult> action,
        [CallerMemberName] string operation = "") where T : class
    {
        // IJobService -> JobService.GetJob
        Trace.Ajouter("ps7", $"{typeof(T).Name[1..]}.{operation}");
        var client = factory.CreateChannel();
        var channel = (IClientChannel)client;
        try
        {
            var result = action(client);
            channel.Close();
            return result;
        }
        catch
        {
            channel.Abort();
            throw;
        }
    }

    private static void Call<T>(ChannelFactory<T> factory, Action<T> action,
        [CallerMemberName] string operation = "") where T : class =>
        Call(factory, client =>
        {
            action(client);
            return true;
        }, operation);
}
