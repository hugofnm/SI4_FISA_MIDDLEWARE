namespace Polyveroo.SharedLibrary.Events;

public record NewDeliveryJob
{
    public Guid JobId { get; init; }
}
