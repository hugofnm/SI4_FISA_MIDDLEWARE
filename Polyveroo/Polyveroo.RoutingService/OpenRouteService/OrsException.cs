namespace Polyveroo.RoutingService.OpenRouteService;

// unavailable = ORS a pas pu répondre (timeout, quota, panne), on peut retomber sur le vol d'oiseau
public class OrsException(string message, Exception? inner = null, bool unavailable = false) : Exception(message, inner)
{
    public bool Unavailable { get; } = unavailable;
}
