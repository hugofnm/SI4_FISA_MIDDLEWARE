using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IDriverService
{
    [OperationContract]
    Driver CreateDriver(Driver driver);

    [OperationContract]
    Driver GetDriver(Guid driverId);

    [OperationContract]
    List<Driver> GetDrivers();

    [OperationContract]
    Driver UpdateDriver(Driver driver);

    [OperationContract]
    void DeleteDriver(Guid driverId);

    [OperationContract]
    List<Driver> GetAvailableDrivers(Position position);

    [OperationContract]
    void SetStatus(Guid driverId, DriverStatus status);

    [OperationContract]
    void UpdatePosition(Guid driverId, Position position);
}
