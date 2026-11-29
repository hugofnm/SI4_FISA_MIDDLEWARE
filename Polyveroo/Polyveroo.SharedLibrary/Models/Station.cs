namespace Polyveroo.SharedLibrary.Models;

// Rôle : une station Vélo'v JCDecaux (emplacement, ouverture, vélos et places libres).
// Utilise : Position (emplacement de la station).
// Utilisée par : IJCDecauxProxyService ; JCDecauxProxyService (conversion de l'API JCDecaux),
// JCDecauxProxyClient [RoutingService] (choisir les stations Vélo'v).
// à voir sur l'api jdecaux ce quon recoit
public class Station
{
    public int Number { get; set; }
    public string City { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public Position Position { get; set; } = new();
    public bool IsOpen { get; set; }
    public int AvailableBikes { get; set; }
    public int AvailableBikeStands { get; set; }
}
