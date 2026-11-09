namespace Polyveroo.JobService;

// événement enregistré en base avec la mission, publié sur ActiveMQ ensuite (outbox)
public sealed class PendingJobEvent
{
    public long Sequence { get; set; } // auto-incrément, donne l'ordre de publication
    public Guid Id { get; set; } = Guid.NewGuid(); // envoyé dans la propriété NMS EventId pour dédoublonner
    public string Type { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Payload { get; set; } = "";
}
