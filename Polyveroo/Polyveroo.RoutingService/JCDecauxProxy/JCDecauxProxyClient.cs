using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService.JCDecauxProxy;

// client SOAP du JCDecauxProxyService (System.ServiceModel côté client, CoreWCF c'est que pour le serveur)
public class JCDecauxProxyClient
{
    private static DateTime _pausedUntil = DateTime.MinValue;

    private readonly ChannelFactory<IJCDecauxProxyService> _factory;
    private readonly JCDecauxProxyOptions _options;

    public JCDecauxProxyClient(IOptions<JCDecauxProxyOptions> options)
    {
        _options = options.Value;
        var binding = new BasicHttpBinding { SendTimeout = _options.Timeout };
        _factory = new ChannelFactory<IJCDecauxProxyService>(binding, new EndpointAddress(options.Value.Url));
    }

    public Station? GetClosestStation(Position position, bool needBike)
    {
        return Call(proxy => proxy.GetClosestStation(position, needBike));
    }

    private T Call<T>(Func<IJCDecauxProxyService, T> call)
    {
        if (DateTime.UtcNow < _pausedUntil)
            throw new JCDecauxProxyException("JCDecaux en pause après une erreur");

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
            // le proxy renvoie aussi une panne JCDecaux en FaultException
            _pausedUntil = DateTime.UtcNow + _options.PauseAfterError;
            throw new JCDecauxProxyException($"appel impossible ({e.Message})", e);
        }
    }
}
