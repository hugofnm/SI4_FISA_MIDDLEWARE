using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Events;

public record PositionUpdated
{
    public Guid FollowId { get; init; }
    public Position Position { get; init; } = new();
}
