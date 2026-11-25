using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IRoutingService
{
    [OperationContract]
    Route ComputeFastestRoute(Position from, Position to);

    [OperationContract]
    Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs);

    [OperationContract]
    Route EstimateRoute(Position from, Position to);

    // à pied par les rues (ORS), sans vélo JCDecaux : le livreur qui rejoint le restaurant vient avec ses moyens
    [OperationContract]
    Route ComputeWalkingRoute(Position from, Position to);
}
