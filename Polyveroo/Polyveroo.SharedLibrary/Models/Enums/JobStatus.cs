using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

// Rôle : étapes du cycle de vie d'une mission.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : DeliveryJob, DeliveryStatus ; JobService (transitions de statut), TrackingService (contrôle des actions),
// RoutingService / OrsClient / HaversineEstimator (pas de détour par le pickup si PICKED_UP).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus
{
    PENDING,
    ACCEPTED,
    PICKED_UP,
    DELIVERED,
    // le livreur n'a pas pu livrer, le motif est dans DeliveryJob.FailureReason
    FAILED,
    CANCELLED,
}