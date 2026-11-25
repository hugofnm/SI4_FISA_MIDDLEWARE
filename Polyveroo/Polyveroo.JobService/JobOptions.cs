namespace Polyveroo.JobService;

public sealed class JobOptions
{
    public const string Section = "Job";

    public string BrokerUrl { get; set; } = "tcp://localhost:61616";
    public string? BrokerUsername { get; set; }
    public string? BrokerPassword { get; set; }
    public string DriverServiceUrl { get; set; } = "http://localhost:5003/DriverService.svc";
    public string RoutingServiceUrl { get; set; } = "http://localhost:5081/RoutingService.svc";

    // regroupement : on ne propose que les missions dont le pickup est à moins de 1 km de celui de la mission consultée
    public double GroupingRadiusMeters { get; set; } = 1000;
    public int MaxGroupedJobs { get; set; } = 2;

    // une livraison programmée n'est proposée aux livreurs qu'à partir de 1 h 30 avant l'heure promise
    // (plus tôt si le délai estimé du devis est plus long) : pas de mission prise des heures à l'avance
    public TimeSpan OfferWindow { get; set; } = TimeSpan.FromMinutes(90);
}
