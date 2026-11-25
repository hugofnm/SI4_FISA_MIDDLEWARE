using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Events;

public record DeliveryFailed
{
    public Guid FollowId { get; init; }
    public FailureReason Reason { get; init; }
}
