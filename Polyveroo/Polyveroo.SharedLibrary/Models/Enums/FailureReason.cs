using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

// pourquoi le livreur n'a pas pu livrer : le client de PS7 en tire ses propres conséquences (remboursement...)
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FailureReason
{
    CUSTOMER_UNAVAILABLE, // personne pour récupérer le colis
    DROPOFF_INACCESSIBLE, // lieu de livraison fermé ou inaccessible
    DRIVER_UNABLE,        // problème du livreur (vélo, accident, colis abîmé...)
}
