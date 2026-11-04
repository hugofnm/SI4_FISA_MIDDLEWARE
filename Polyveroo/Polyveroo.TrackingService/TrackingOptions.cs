namespace Polyveroo.TrackingService;

public sealed class TrackingOptions
{
    public string JobServiceUrl { get; set; } = "http://localhost:5002/JobService.svc";
    public string DriverServiceUrl { get; set; } = "http://localhost:5003/DriverService.svc";
    public string BrokerUrl { get; set; } = "tcp://localhost:61616";
    public string? BrokerUsername { get; set; }
    public string? BrokerPassword { get; set; }
}
