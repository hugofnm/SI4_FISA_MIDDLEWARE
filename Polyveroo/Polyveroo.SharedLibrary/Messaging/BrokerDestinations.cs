namespace Polyveroo.SharedLibrary.Messaging;

public static class BrokerDestinations
{
    public static string DeliveryTrackingTopic(Guid followId) => $"polyveroo.delivery.tracking.{followId:D}";
}
