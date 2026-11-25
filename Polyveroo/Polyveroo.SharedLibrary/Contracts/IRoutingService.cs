using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IRoutingService
{
    [OperationContract]
    Route ComputeFastestRoute(Position from, Position to);

    // ordre optimisé des arrêts, chaque étape à pied ou en Vélo'v selon le plus rapide
    [OperationContract]
    Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs);

    [OperationContract]
    Route EstimateRoute(Position from, Position to);
}
