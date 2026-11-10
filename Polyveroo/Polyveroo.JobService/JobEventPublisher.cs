using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Messaging;

namespace Polyveroo.JobService;

public interface IJobEventPublisher
{
    void Publish(PendingJobEvent jobEvent);
}

public sealed class ActiveMqJobEventPublisher(IOptions<JobOptions> options) : IJobEventPublisher
{
    public void Publish(PendingJobEvent jobEvent)
    {
        // les anciens événements du fichier n'ont pas de Topic, on le retrouve avec le type
        var topic = !string.IsNullOrEmpty(jobEvent.Topic) ? jobEvent.Topic : jobEvent.Type switch
        {
            nameof(SharedLibrary.Events.NewDeliveryJob) => BrokerDestinations.NewDeliveryJobTopic,
            nameof(SharedLibrary.Events.JobAccepted) => BrokerDestinations.JobAcceptedTopic,
            _ => throw new InvalidDataException($"Type d'événement inconnu : {jobEvent.Type}")
        };
        var settings = options.Value;
        ActiveMqPublisher.Publish(settings.BrokerUrl, settings.BrokerUsername, settings.BrokerPassword,
            topic, jobEvent.Type, jobEvent.Payload, jobEvent.Id);
    }
}
