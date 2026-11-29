using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du proxy JCDecaux (stations Vélo'v d'une ville, station la plus proche).
// Utilise : Station (stations renvoyées), Position (recherche de la station la plus proche).
// Utilisée par : JCDecauxProxyService (implémentation) ; JCDecauxProxyClient [RoutingService] (trouver les Vélo'v d'un trajet).
[ServiceContract]
public interface IJCDecauxProxyService
{
    [OperationContract]
    List<Station> GetStations(string city);

    [OperationContract]
    Station? GetClosestStation(Position position, bool needBike);
}
