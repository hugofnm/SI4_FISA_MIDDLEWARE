namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsOptions
{
    public const string Section = "OpenRouteService";

    public string BaseUrl { get; set; } = "https://api.openrouteservice.org/";
    // jamais dans appsettings.json (il est commit), la clé passe par dotnet user-secrets
    public string ApiKey { get; set; } = "";
    // que la marche pour l'instant, les vélos JCDecaux seront branchés plus tard
    public string Profile { get; set; } = "foot-walking";
}
