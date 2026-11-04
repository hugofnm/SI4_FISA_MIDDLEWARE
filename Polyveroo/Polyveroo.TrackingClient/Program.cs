using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Polyveroo.SharedLibrary.Messaging;

if (args.Length is < 1 or > 2 || !Guid.TryParse(args[0], out var followId) || followId == Guid.Empty)
{
    Console.Error.WriteLine("Usage: dotnet run --project Polyveroo.TrackingClient -- <followId> [subscriberId]");
    return 1;
}

var subscriberId = args.Length == 2 ? args[1] : $"client-{followId:N}";
if (string.IsNullOrWhiteSpace(subscriberId))
{
    Console.Error.WriteLine("subscriberId ne peut pas être vide.");
    return 1;
}

var brokerUrl = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_URL") ?? "tcp://localhost:61616";
var username = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_USERNAME");
var password = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_PASSWORD");
var factory = new ConnectionFactory(brokerUrl);
using var connection = string.IsNullOrEmpty(username)
    ? factory.CreateConnection()
    : factory.CreateConnection(username, password);
connection.ClientId = subscriberId;
connection.Start();
using var session = connection.CreateSession(AcknowledgementMode.ClientAcknowledge);
var topic = session.GetTopic(BrokerDestinations.DeliveryTrackingTopic(followId));
Console.WriteLine($"Abonné au suivi {followId:D}. Ctrl+C pour quitter.");
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
var completed = false;
using (var consumer = session.CreateDurableConsumer(topic, "tracking", null, false))
{
    while (!cancellation.IsCancellationRequested)
    {
        var message = consumer.Receive(TimeSpan.FromSeconds(1));
        if (message is not ITextMessage text) continue;
        Console.WriteLine($"{text.NMSType}: {text.Text}");
        if (text.NMSType == "DeliveryCompleted")
        {
            // Garder le message non acquitté jusqu'à la suppression de l'abonnement :
            // si la suppression échoue, un redémarrage pourra la retenter.
            completed = true;
            break;
        }
        message.Acknowledge();
    }
}
if (completed)
{
    session.Unsubscribe("tracking");
    Console.WriteLine("Abonnement de suivi supprimé.");
}
return 0;
