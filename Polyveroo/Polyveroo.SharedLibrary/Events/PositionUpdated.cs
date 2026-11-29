using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Events;

// Utilise : Position (nouvelle position du livreur).
// Utilisée par : TrackingService (publié à chaque mise à jour de position).
public record PositionUpdated
{
    public Guid FollowId { get; init; }
    public Position Position { get; init; } = new();
}
