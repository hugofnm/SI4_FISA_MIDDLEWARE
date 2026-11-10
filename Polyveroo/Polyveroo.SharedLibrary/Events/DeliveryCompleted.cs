namespace Polyveroo.SharedLibrary.Events;

public record DeliveryCompleted
{
    public Guid FollowId { get; init; }
}
