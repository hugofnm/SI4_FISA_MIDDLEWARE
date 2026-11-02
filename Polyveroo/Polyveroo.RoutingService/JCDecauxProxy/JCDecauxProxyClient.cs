using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService.JCDecauxProxy;

// client SOAP du JCDecauxProxyService (System.ServiceModel côté client, CoreWCF c'est que pour le serveur)
public class JCDecauxProxyClient
{
    private readonly ChannelFactory<IJCDecauxProxyService> _factory;

    public JCDecauxProxyClient(IOptions<JCDecauxProxyOptions> options)
    {
        var binding = new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(10) };
        _factory = new ChannelFactory<IJCDecauxProxyService>(binding, new EndpointAddress(options.Value.Url));
    }

    public Station? GetClosestStation(Position position, bool needBike)
    {
        return Call(proxy => proxy.GetClosestStation(position, needBike));
    }

    private T Call<T>(Func<IJCDecauxProxyService, T> call)
    {
        var proxy = _factory.CreateChannel();
        var channel = (IClientChannel)proxy;
        try
        {
            var result = call(proxy);
            channel.Close();
            return result;
        }
        // FaultException hérite de CommunicationException
        catch (Exception e) when (e is CommunicationException or TimeoutException)
        {
            channel.Abort();
            throw new JCDecauxProxyException($"appel impossible ({e.Message})", e);
        }
    }
}
