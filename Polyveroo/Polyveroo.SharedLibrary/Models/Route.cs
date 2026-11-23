namespace Polyveroo.SharedLibrary.Models;

// attention dans un projet web ça rentre en conflit avec Microsoft.AspNetCore.Routing.Route
// -> mettre global using Route = Polyveroo.SharedLibrary.Models.Route; (ou on renomme la classe ?)
public class Route
{
    public List<Step> Steps { get; set; } = new();
    // tracé qui suit les rues (ORS) pour l'afficher sur une carte, vide si c'est une estimation à vol d'oiseau
    public List<Position> Path { get; set; } = new();
    public double Distance { get; set; } // en mètres
    public TimeSpan Duration { get; set; }
}
