using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du calcul d'itinéraires (trajet le plus rapide, tournée groupée, estimation).
// Utilise : Route (itinéraire calculé), Position (départ / arrivée), DeliveryJob (arrêts d'une tournée groupée).
// Utilisée par : RoutingService (implémentation) ; QuoteDependencies (distance / durée pour le prix),
// JobDependencies (trajets et tournée des JobDetails) ; Ps7Client [passerelle].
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
