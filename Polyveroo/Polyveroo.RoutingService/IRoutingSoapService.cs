using CoreWCF;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService;

[ServiceContract]
public interface IRoutingSoapService
{
    [OperationContract]
    Task<Route> ComputeFastestRouteAsync(Position from, Position to);

    [OperationContract]
    Task<Route> ComputeGroupedRouteAsync(Position start, List<DeliveryJob> jobs);
}
