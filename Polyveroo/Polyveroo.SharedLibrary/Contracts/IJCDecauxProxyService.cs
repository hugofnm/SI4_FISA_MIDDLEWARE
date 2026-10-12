using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

// attributs System.ServiceModel : reconnus par CoreWCF côté serveur et par ChannelFactory côté client
[ServiceContract]
public interface IJCDecauxProxyService
{
    // city = nom de ville ou de contrat JCDecaux ("Lyon", "Villeurbanne", "lyon"...), liste vide si inconnue
    [OperationContract]
    List<Station> GetStations(string city);

    // station ouverte la plus proche (vol d'oiseau) avec un vélo dispo (needBike) ou une place libre (!needBike)
    [OperationContract]
    Station? GetClosestStation(Position position, bool needBike);
}
