namespace Polyveroo.SharedLibrary.Events;

public record DeliveryPickedUp
{
    public Guid FollowId { get; init; }
}
