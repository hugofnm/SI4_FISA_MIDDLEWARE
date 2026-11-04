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

public sealed class ActiveMqEventPublisher(IOptions<TrackingOptions> options) : ITrackingEventPublisher
{
    public void Publish<T>(Guid followId, T data)
    {
        var settings = options.Value;
        var factory = new ConnectionFactory(settings.BrokerUrl);
        using var connection = string.IsNullOrEmpty(settings.BrokerUsername)
            ? factory.CreateConnection()
            : factory.CreateConnection(settings.BrokerUsername, settings.BrokerPassword);
        connection.Start();
        using var session = connection.CreateSession(AcknowledgementMode.AutoAcknowledge);
        var destination = session.GetTopic(BrokerDestinations.DeliveryTrackingTopic(followId));
        using var producer = session.CreateProducer(destination);
        producer.DeliveryMode = MsgDeliveryMode.Persistent;
        var message = session.CreateTextMessage(JsonSerializer.Serialize(data));
        message.NMSType = typeof(T).Name;
        producer.Send(message);
    }
}
