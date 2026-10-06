using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

public interface IJCDecauxProxyService
{
    List<Station> GetStations(string city);
    Station? GetClosestStation(Position position, bool needBike);
}
