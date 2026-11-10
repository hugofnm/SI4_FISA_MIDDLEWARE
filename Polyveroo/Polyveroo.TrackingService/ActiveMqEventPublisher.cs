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
        ActiveMqPublisher.Publish(settings.BrokerUrl, settings.BrokerUsername, settings.BrokerPassword,
            BrokerDestinations.DeliveryTrackingTopic(followId), data);
    }
}
