using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;

namespace Polyveroo.SharedLibrary.Messaging;

// Rôle : utilitaire qui publie un message (JSON) sur un topic ActiveMQ.
// Utilise : aucune classe de SharedLibrary (seulement Apache.NMS).
// Utilisée par : JobEventPublisher [JobService], ActiveMqEventPublisher [TrackingService] (publier les événements sur ActiveMQ).
public static class ActiveMqPublisher
{
    public static void Publish(string brokerUrl, string? username, string? password,
        string topic, string type, string payload, Guid? eventId = null)
    {
        var factory = new ConnectionFactory(brokerUrl);
        using var connection = string.IsNullOrEmpty(username)
            ? factory.CreateConnection()
            : factory.CreateConnection(username, password);
        connection.Start();
        using var session = connection.CreateSession(AcknowledgementMode.AutoAcknowledge);
        using var producer = session.CreateProducer(session.GetTopic(topic));
        producer.DeliveryMode = MsgDeliveryMode.Persistent;
        var message = session.CreateTextMessage(payload);
        message.NMSType = type;
        if (eventId.HasValue) message.Properties.SetString("EventId", eventId.Value.ToString("D"));
        producer.Send(message);
    }

    public static void Publish<T>(string brokerUrl, string? username, string? password,
        string topic, T data) => Publish(brokerUrl, username, password, topic,
            typeof(T).Name, JsonSerializer.Serialize(data));
}
