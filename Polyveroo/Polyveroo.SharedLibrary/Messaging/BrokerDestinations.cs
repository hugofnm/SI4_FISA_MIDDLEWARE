namespace Polyveroo.SharedLibrary.Messaging;

public static class BrokerDestinations
{
    public const string NewDeliveryJobTopic = "polyveroo.delivery.jobs.new";
    public const string JobAcceptedTopic = "polyveroo.delivery.jobs.accepted";
    public static string DeliveryTrackingTopic(Guid followId) => $"polyveroo.delivery.tracking.{followId:D}";
}
