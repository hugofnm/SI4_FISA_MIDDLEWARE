using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Messaging;

namespace Polyveroo.TrackingService;

public interface ITrackingEventPublisher
{
    void Publish<T>(Guid followId, T data);
}

public sealed class ActiveMqEventPublisher(IOptions<TrackingOptions> options) : ITrackingEventPublisher, IDisposable
{
    // Un trajet publie plusieurs points par seconde ; ouvrir une connexion OpenWire par point ralentit fortement l'affichage.
    private readonly object _gate = new();
    private IConnection? _connection;
    private Apache.NMS.ISession? _session;

    public void Publish<T>(Guid followId, T data)
    {
        lock (_gate)
        {
            try
            {
                if (_session is null)
                {
                    var settings = options.Value;
                    var factory = new ConnectionFactory(settings.BrokerUrl);
                    _connection = string.IsNullOrEmpty(settings.BrokerUsername)
                        ? factory.CreateConnection()
                        : factory.CreateConnection(settings.BrokerUsername, settings.BrokerPassword);
                    _connection.Start();
                    _session = _connection.CreateSession(AcknowledgementMode.AutoAcknowledge);
                }

                using var producer = _session.CreateProducer(_session.GetTopic(BrokerDestinations.DeliveryTrackingTopic(followId)));
                producer.DeliveryMode = MsgDeliveryMode.Persistent;
                var message = _session.CreateTextMessage(JsonSerializer.Serialize(data));
                message.NMSType = typeof(T).Name;
                producer.Send(message);
            }
            catch
            {
                // Une connexion cassée est recréée au prochain envoi ; l'échec courant reste visible à l'appelant.
                Fermer();
                throw;
            }
        }
    }

    private void Fermer()
    {
        try { _session?.Dispose(); } catch { }
        try { _connection?.Dispose(); } catch { }
        _session = null;
        _connection = null;
    }

    public void Dispose()
    {
        lock (_gate) Fermer();
    }
}
