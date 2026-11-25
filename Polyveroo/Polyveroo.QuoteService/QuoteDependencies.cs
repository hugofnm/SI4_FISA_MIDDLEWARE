using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Route = Polyveroo.SharedLibrary.Models.Route;

namespace Polyveroo.QuoteService;

// Les factories sont conservées pendant la vie du service ; chaque appel ferme son canal.
public sealed class QuoteDependencies : IQuoteDependencies
{
    private readonly ChannelFactory<IRoutingService> _routing;
    private readonly ChannelFactory<IDriverService> _drivers;
    private readonly ChannelFactory<IJobService> _jobs;

    public QuoteDependencies(IOptions<QuoteOptions> options)
    {
        var settings = options.Value;
        _routing = CreateFactory<IRoutingService>(settings.RoutingServiceUrl);
        _drivers = CreateFactory<IDriverService>(settings.DriverServiceUrl);
        _jobs = CreateFactory<IJobService>(settings.JobServiceUrl);
    }

    public Route ComputeRoute(Position from, Position to) => Call(_routing, client => client.ComputeFastestRoute(from, to));
    public List<Driver> GetAvailableDrivers(Position pickup) => Call(_drivers, client => client.GetAvailableDrivers(pickup));
    public DeliveryJob CreateJob(Quote quote) => Call(_jobs, client => client.CreateJob(quote));
    public DeliveryJob GetJob(Guid jobId) => Call(_jobs, client => client.GetJob(jobId));

    private static ChannelFactory<T> CreateFactory<T>(string url) where T : class
    {
        return new ChannelFactory<T>(
            // le Route renvoyé contient le tracé ORS, trop gros pour les 64 Ko par défaut
            new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(10), MaxReceivedMessageSize = 4 * 1024 * 1024 },
            new EndpointAddress(url));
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
