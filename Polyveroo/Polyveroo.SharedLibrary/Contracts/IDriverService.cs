using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du service des livreurs (création, consultation, statut, position).
// Utilise : Driver (CRUD des livreurs), Position (livreurs proches, mise à jour de position), DriverStatus (changement de statut).
// Utilisée par : DriverService (implémentation) ; JobDependencies, QuoteDependencies, TrackingDependencies (appels WCF aux livreurs) ;
// Ps7Client [passerelle] (exposer les livreurs).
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
