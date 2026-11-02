using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IDriverService
{
    [OperationContract]
    List<Driver> GetAvailableDrivers(Position position);
    [OperationContract]
    void SetStatus(Guid driverId, DriverStatus status);
}
