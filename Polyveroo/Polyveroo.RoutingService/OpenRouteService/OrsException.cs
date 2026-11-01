namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsException(string message, Exception? inner = null) : Exception(message, inner);
