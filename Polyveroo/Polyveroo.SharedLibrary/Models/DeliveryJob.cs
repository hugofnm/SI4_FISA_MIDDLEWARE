using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class DeliveryJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuoteId { get; set; }
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public JobStatus Status { get; set; } = JobStatus.PENDING;
    public Guid? DriverId { get; set; }
    public Guid? FollowId { get; set; }
}
