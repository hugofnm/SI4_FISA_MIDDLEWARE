namespace Polyveroo.SharedLibrary.Models;

public class Quote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public TimeSpan EstimatedTime { get; set; }
}
