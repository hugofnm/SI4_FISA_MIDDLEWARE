using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

// les appels SOAP vers Polyveroo, derrière une interface pour tester les routes sans lancer les services
public interface IPs7Client
{
    DeliveryJob GetJob(Guid jobId);
    DeliveryStatus GetDeliveryStatus(Guid followId);
    Driver GetDriver(Guid driverId);
    Quote RequestQuote(DeliveryRequest request);
    DeliveryJob AcceptQuote(Guid quoteId);
}

// comme QuoteDependencies : les factories vivent avec la passerelle, chaque appel ferme son canal
public sealed class Ps7Client : IPs7Client
{
    private readonly ChannelFactory<IQuoteService> _quotes;
    private readonly ChannelFactory<IJobService> _jobs;
    private readonly ChannelFactory<IDriverService> _drivers;
    private readonly ChannelFactory<ITrackingService> _tracking;

    public Ps7Client(IOptions<GatewayOptions> options)
    {
        var settings = options.Value;
        _quotes = CreateFactory<IQuoteService>(settings.QuoteServiceUrl);
        _jobs = CreateFactory<IJobService>(settings.JobServiceUrl);
        _drivers = CreateFactory<IDriverService>(settings.DriverServiceUrl);
        _tracking = CreateFactory<ITrackingService>(settings.TrackingServiceUrl);
    }

    public DeliveryJob GetJob(Guid jobId) => Call(_jobs, client => client.GetJob(jobId));
    public DeliveryStatus GetDeliveryStatus(Guid followId) => Call(_tracking, client => client.GetDeliveryStatus(followId));
    public Driver GetDriver(Guid driverId) => Call(_drivers, client => client.GetDriver(driverId));
    public Quote RequestQuote(DeliveryRequest request) => Call(_quotes, client => client.RequestQuote(request));
    public DeliveryJob AcceptQuote(Guid quoteId) => Call(_quotes, client => client.AcceptQuote(quoteId));

    private static ChannelFactory<T> CreateFactory<T>(string url) where T : class
    {
        return new ChannelFactory<T>(
            new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(10), OpenTimeout = TimeSpan.FromSeconds(10) },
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
