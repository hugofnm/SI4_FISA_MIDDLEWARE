namespace Polyveroo.SharedLibrary.Messaging;

// Rôle : noms des topics ActiveMQ partagés entre émetteurs et abonnés.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : JobService, JobEventPublisher, ActiveMqEventPublisher [TrackingService] (topics où publier) ;
// TrackingClient (topics à écouter).
public static class BrokerDestinations
{
    public const string NewDeliveryJobTopic = "polyveroo.delivery.jobs.new";
    public const string JobAcceptedTopic = "polyveroo.delivery.jobs.accepted";
    public static string DeliveryTrackingTopic(Guid followId) => $"polyveroo.delivery.tracking.{followId:D}";
}
