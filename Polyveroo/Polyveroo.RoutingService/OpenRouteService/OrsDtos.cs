using System.Text.Json.Serialization;

namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsDirectionsResponse
{
    [JsonPropertyName("routes")] public List<OrsDirectionsRoute> Routes { get; set; } = new();
}

public class OrsDirectionsRoute
{
    [JsonPropertyName("summary")] public OrsSummary Summary { get; set; } = new();
}

public class OrsSummary
{
    [JsonPropertyName("distance")] public double Distance { get; set; } // en mètres
    [JsonPropertyName("duration")] public double Duration { get; set; } // en secondes
}

public class OrsOptimizationResponse
{
    [JsonPropertyName("routes")] public List<OrsTour> Routes { get; set; } = new();
    [JsonPropertyName("unassigned")] public List<object> Unassigned { get; set; } = new();
}

public class OrsTour
{
    [JsonPropertyName("distance")] public double Distance { get; set; }
    [JsonPropertyName("duration")] public double Duration { get; set; }
    [JsonPropertyName("steps")] public List<OrsTourStep> Steps { get; set; } = new();
}

public class OrsTourStep
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("id")] public int Id { get; set; }
}
