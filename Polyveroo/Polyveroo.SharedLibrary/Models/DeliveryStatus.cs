using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class DeliveryStatus
{
    public Guid FollowId { get; set; }
    public JobStatus Status { get; set; }
    public Position Position { get; set; } = new();
    public string? DriverName { get; set; }
}
