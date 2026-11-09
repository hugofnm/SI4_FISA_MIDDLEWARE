namespace Polyveroo.JobService;

public sealed class JobOptions
{
    public const string Section = "Job";

    public string StoragePath { get; set; } = "data/jobs.json";
    public string BrokerUrl { get; set; } = "tcp://localhost:61616";
    public string? BrokerUsername { get; set; }
    public string? BrokerPassword { get; set; }
    public string DriverServiceUrl { get; set; } = "http://localhost:5003/DriverService.svc";
    public string RoutingServiceUrl { get; set; } = "http://localhost:5081/RoutingService.svc";

    // regroupement : on ne propose que les missions dont le pickup est à moins de 1 km de celui de la mission consultée
    public double GroupingRadiusMeters { get; set; } = 1000;
    public int MaxGroupedJobs { get; set; } = 2;
}
