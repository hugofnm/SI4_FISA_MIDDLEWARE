namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsOptions
{
    public const string Section = "OpenRouteService";

    public string BaseUrl { get; set; } = "https://api.openrouteservice.org/";
    public string ApiKey { get; set; } = "";
    // que la marche pour l'instant, les vélos JCDecaux viendront après
    public string Profile { get; set; } = "foot-walking";
}
