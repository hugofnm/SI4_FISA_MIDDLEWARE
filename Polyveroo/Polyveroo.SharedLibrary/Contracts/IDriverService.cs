using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

public interface IDriverService
{
    List<Driver> GetAvailableDrivers(Position position);
    void SetStatus(Guid driverId, DriverStatus status);
}
