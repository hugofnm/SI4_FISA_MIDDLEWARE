namespace Polyveroo.QuoteService;

public sealed class QuoteOptions
{
    public const string Section = "Quote";

    public string RoutingServiceUrl { get; set; } = "http://localhost:5081/RoutingService.svc";
    public string DriverServiceUrl { get; set; } = "http://localhost:5003/DriverService.svc";
    public string JobServiceUrl { get; set; } = "http://localhost:5002/JobService.svc";
    public TimeSpan Validity { get; set; } = TimeSpan.FromMinutes(15);
    public decimal BasePrice { get; set; } = 3m;
    public decimal PricePerKilometer { get; set; } = 1.20m;
    public decimal PricePerItem { get; set; } = 0.75m;
    public decimal PricePerKilogram { get; set; } = 1.00m;
}
