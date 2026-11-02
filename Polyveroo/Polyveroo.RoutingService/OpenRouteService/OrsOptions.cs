namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsOptions
{
    public const string Section = "OpenRouteService";

    public string BaseUrl { get; set; } = "https://api.openrouteservice.org/";
    public string ApiKey { get; set; } = "";
    public string Profile { get; set; } = "foot-walking";
    // pour le trajet entre les 2 stations JCDecaux
    public string BikeProfile { get; set; } = "cycling-regular";

    public TimeSpan DirectionsTtl { get; set; } = TimeSpan.FromHours(24);
}
