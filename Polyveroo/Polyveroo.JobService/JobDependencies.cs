using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.JobService;

public interface IJobDependencies
{
    Driver GetDriver(Guid driverId);
    void SetDriverStatus(Guid driverId, DriverStatus status);
    Route ComputeFastestRoute(Position from, Position to);
    Route ComputeWalkingRoute(Position from, Position to);
    Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs);
}

// même principe que QuoteDependencies : une factory par service, un canal par appel
public sealed class JobDependencies : IJobDependencies
{
    private readonly ChannelFactory<IDriverService> _drivers;
    private readonly ChannelFactory<IRoutingService> _routing;

    public JobDependencies(IOptions<JobOptions> options)
    {
        _drivers = CreateFactory<IDriverService>(options.Value.DriverServiceUrl);
        // l'optimisation ORS d'une tournée peut être un peu longue
        _routing = CreateFactory<IRoutingService>(options.Value.RoutingServiceUrl, TimeSpan.FromSeconds(30));
    }

    public Driver GetDriver(Guid driverId) => Call(_drivers, c => c.GetDriver(driverId));

    public void SetDriverStatus(Guid driverId, DriverStatus status) =>
        Call(_drivers, c => { c.SetStatus(driverId, status); return true; });

    public Route ComputeFastestRoute(Position from, Position to) => Call(_routing, c => c.ComputeFastestRoute(from, to));
    public Route ComputeWalkingRoute(Position from, Position to) => Call(_routing, c => c.ComputeWalkingRoute(from, to));

    public Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs) =>
        Call(_routing, c => c.ComputeGroupedRoute(start, jobs));

    private static ChannelFactory<T> CreateFactory<T>(string url, TimeSpan? timeout = null) where T : class
    {
        // 4 Mo : un Route contient le tracé ORS (des centaines de points), 64 Ko par défaut ça ne passe pas
        var binding = new BasicHttpBinding { SendTimeout = timeout ?? TimeSpan.FromSeconds(10), MaxReceivedMessageSize = 4 * 1024 * 1024 };
        return new ChannelFactory<T>(binding, new EndpointAddress(url));
    }

    private static TResult Call<T, TResult>(ChannelFactory<T> factory, Func<T, TResult> action) where T : class
    {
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
}
