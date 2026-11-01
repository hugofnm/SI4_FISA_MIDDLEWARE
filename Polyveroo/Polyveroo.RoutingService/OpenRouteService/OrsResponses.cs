using System.Text.Json;

namespace Polyveroo.RoutingService.OpenRouteService;

public class DirectionsResponse
{
    public List<DirectionsRoute> Routes { get; set; } = [];
}

public class DirectionsRoute
{
    public DirectionsSummary Summary { get; set; } = new();
}

public class DirectionsSummary
{
    public double Distance { get; set; }
    public double Duration { get; set; }
}

public class OptimizationResponse
{
    public int Code { get; set; }
    public string? Error { get; set; }
    public List<OptimizationRoute> Routes { get; set; } = [];
    public List<JsonElement> Unassigned { get; set; } = [];
}

public class OptimizationRoute
{
    public double Distance { get; set; }
    public double Duration { get; set; }
    public List<OptimizationStep> Steps { get; set; } = [];
}

public class OptimizationStep
{
    public string Type { get; set; } = "";
    public int Id { get; set; }
}
