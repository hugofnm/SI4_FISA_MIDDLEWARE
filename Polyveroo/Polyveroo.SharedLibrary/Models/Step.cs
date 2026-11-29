namespace Polyveroo.SharedLibrary.Models;

// Rôle : une étape nommée d'un itinéraire (pickup, station Vélo'v, dropoff...).
// Utilise : Position (lieu de l'étape).
// Utilisée par : Route (liste des étapes) ; RoutingService (crée les étapes pickup, station, dropoff).
public class Step
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public Position Position { get; set; } = new();
}
