namespace Polyveroo.SharedLibrary.Events;

public record JobAccepted
{
    public Guid JobId { get; init; }
    public Guid DriverId { get; init; }
    public Guid FollowId { get; init; }
}
