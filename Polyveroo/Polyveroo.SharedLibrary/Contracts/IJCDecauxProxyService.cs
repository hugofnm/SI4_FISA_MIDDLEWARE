using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IJCDecauxProxyService
{
    [OperationContract]
    List<Station> GetStations(string city);

    [OperationContract]
    Station? GetClosestStation(Position position, bool needBike);
}
