using Polyveroo.SharedLibrary.Messaging;

namespace Polyveroo.JobService;

public interface IJobEventPublisher
{
    void Publish(PendingJobEvent jobEvent);
}

public sealed class ActiveMqJobEventPublisher(IConfiguration configuration) : IJobEventPublisher
{
    public void Publish(PendingJobEvent jobEvent)
    {
        var topic = jobEvent.Type switch
        {
            nameof(SharedLibrary.Events.NewDeliveryJob) => BrokerDestinations.NewDeliveryJobTopic,
            nameof(SharedLibrary.Events.JobAccepted) => BrokerDestinations.JobAcceptedTopic,
            _ => throw new InvalidDataException($"Type d'événement inconnu : {jobEvent.Type}")
        };
        ActiveMqPublisher.Publish(configuration["Job:BrokerUrl"] ?? "tcp://localhost:61616",
            configuration["Job:BrokerUsername"], configuration["Job:BrokerPassword"],
            topic, jobEvent.Type, jobEvent.Payload, jobEvent.Id);
    }
}
