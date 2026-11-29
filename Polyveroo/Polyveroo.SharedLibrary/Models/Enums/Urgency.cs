using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

// Rôle : niveau d'urgence d'une demande, qui fait varier le prix.
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : DeliveryRequest ; QuoteService (coefficient de prix), QuoteDbContext, JobDbContext (stockage).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Urgency
{
    LOW,
    NORMAL,
    HIGH
}
