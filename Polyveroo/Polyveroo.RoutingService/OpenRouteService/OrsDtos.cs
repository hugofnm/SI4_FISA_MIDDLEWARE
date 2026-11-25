using System.Text.Json.Serialization;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService.OpenRouteService;

// réponse de openrouteservice/v2/directions/{profile}/geojson : une feature avec le tracé et le résumé
public class OrsGeoJsonResponse
{
    [JsonPropertyName("features")] public List<OrsFeature> Features { get; set; } = new();
}

public class OrsFeature
{
    [JsonPropertyName("geometry")] public OrsLineString Geometry { get; set; } = new();
    [JsonPropertyName("properties")] public OrsProperties Properties { get; set; } = new();
}

public class OrsLineString
{
    [JsonPropertyName("coordinates")] public List<double[]> Coordinates { get; set; } = new(); // [lon, lat]
}

public class OrsProperties
{
    [JsonPropertyName("summary")] public OrsSummary Summary { get; set; } = new();
}

public class OrsSummary
{
    [JsonPropertyName("distance")] public double Distance { get; set; } // en mètres
    [JsonPropertyName("duration")] public double Duration { get; set; } // en secondes
    // rempli par OrsClient, vide pour une estimation à vol d'oiseau
    [JsonIgnore] public List<Position> Path { get; set; } = new();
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
    // polyline encodée (précision 5), seulement avec options.g = true
    [JsonPropertyName("geometry")] public string? Geometry { get; set; }
}

public class OrsTourStep
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("id")] public int Id { get; set; }
}
