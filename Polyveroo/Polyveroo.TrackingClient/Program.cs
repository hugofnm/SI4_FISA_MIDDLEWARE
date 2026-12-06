using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Messaging;

// 3 façons de le lancer :
//   <followId> [subscriberId]  suit une livraison (abonnement durable au topic de suivi)
//   --job <jobId>              attend qu'un livreur accepte la mission puis suit la livraison (scénario 2)
//   --drivers                  affiche les nouvelles missions, comme le recevrait l'appli des livreurs
const string usage = "Usage: dotnet run --project Polyveroo.TrackingClient -- <followId> [subscriberId] | --job <jobId> | --drivers";

var followId = Guid.Empty;
var jobId = Guid.Empty;
var driversMode = false;
string? subscriberId = null;

if (args.Length == 1 && args[0] == "--drivers")
{
    driversMode = true;
}
else if (args.Length == 2 && args[0] == "--job")
{
    if (!Guid.TryParse(args[1], out jobId) || jobId == Guid.Empty)
    {
        Console.Error.WriteLine(usage);
        return 1;
    }
    subscriberId = $"client-{jobId:N}";
}
else if (args.Length is 1 or 2 && Guid.TryParse(args[0], out followId) && followId != Guid.Empty)
{
    subscriberId = args.Length == 2 ? args[1] : $"client-{followId:N}";
    if (string.IsNullOrWhiteSpace(subscriberId))
    {
        Console.Error.WriteLine("subscriberId ne peut pas être vide.");
        return 1;
    }
}
else
{
    Console.Error.WriteLine(usage);
    return 1;
}

var brokerUrl = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_URL") ?? "tcp://localhost:61616";
// compte en lecture seule du broker (il ne peut que s'abonner) ; mot de passe dans gateway/.env (launch.py)
var username = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_USERNAME") ?? "lecteur";
var password = Environment.GetEnvironmentVariable("POLYVEROO_BROKER_PASSWORD")
               ?? Environment.GetEnvironmentVariable("POLYVEROO_BROKER_LECTEUR_PASSWORD");
var factory = new ConnectionFactory(brokerUrl);
using var connection = string.IsNullOrEmpty(username)
    ? factory.CreateConnection()
    : factory.CreateConnection(username, password);
// le ClientId sert à retrouver l'abonnement durable, pas utile pour --drivers
if (subscriberId != null)
    connection.ClientId = subscriberId;
connection.Start();
using var session = connection.CreateSession(AcknowledgementMode.ClientAcknowledge);
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };

if (driversMode)
{
    using var newJobs = session.CreateConsumer(session.GetTopic(BrokerDestinations.NewDeliveryJobTopic));
    Console.WriteLine("En attente de nouvelles missions. Ctrl+C pour quitter.");
    while (!cancellation.IsCancellationRequested)
    {
        var message = newJobs.Receive(TimeSpan.FromSeconds(1));
        if (message is not ITextMessage text) continue;
        Console.WriteLine($"{text.NMSType}: {text.Text}");
        message.Acknowledge();
    }
    return 0;
}

if (jobId != Guid.Empty)
{
    // le topic des acceptations n'est pas durable : lancer ce mode avant qu'un livreur accepte,
    // sinon récupérer le followId avec JobService.GetJob
    using var accepted = session.CreateConsumer(session.GetTopic(BrokerDestinations.JobAcceptedTopic));
    Console.WriteLine($"En attente qu'un livreur accepte la mission {jobId:D}. Ctrl+C pour quitter.");
    while (followId == Guid.Empty && !cancellation.IsCancellationRequested)
    {
        var message = accepted.Receive(TimeSpan.FromSeconds(1));
        if (message is not ITextMessage text) continue;
        message.Acknowledge();
        var jobAccepted = JsonSerializer.Deserialize<JobAccepted>(text.Text);
        if (jobAccepted != null && jobAccepted.JobId == jobId)
            followId = jobAccepted.FollowId;
    }
    if (followId == Guid.Empty)
        return 0;
    Console.WriteLine($"Mission acceptée, followId {followId:D} (pour se reconnecter : -- {followId:D} {subscriberId})");
}

var topic = session.GetTopic(BrokerDestinations.DeliveryTrackingTopic(followId));
Console.WriteLine($"Abonné au suivi {followId:D}. Ctrl+C pour quitter.");
var completed = false;
using (var consumer = session.CreateDurableConsumer(topic, "tracking", null, false))
{
    while (!cancellation.IsCancellationRequested)
    {
        var message = consumer.Receive(TimeSpan.FromSeconds(1));
        if (message is not ITextMessage text) continue;
        Console.WriteLine($"{text.NMSType}: {text.Text}");
        if (text.NMSType is nameof(DeliveryCompleted) or nameof(DeliveryFailed))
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
    // Unsubscribe n'est pas implémenté dans Apache.NMS.ActiveMQ 2.3 (NotImplementedException),
    // DeleteDurableConsumer (marqué obsolète par NMS) fait la même chose côté ActiveMQ
#pragma warning disable CS0618
    session.DeleteDurableConsumer("tracking");
#pragma warning restore CS0618
    Console.WriteLine("Abonnement de suivi supprimé.");
}
return 0;
