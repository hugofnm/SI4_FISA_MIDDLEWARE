using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

// Rôle : disponibilité d'un livreur (disponible, en livraison, hors ligne).
// Utilise : aucune classe de SharedLibrary.
// Utilisée par : Driver, IDriverService ; DriverService (filtrer les disponibles), JobService (DELIVERING à l'acceptation,
// refus si OFFLINE) ; passerelle : LivreurEndpoints, LivreurAuto, Ps7Client.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DriverStatus
{
    AVAILABLE,
    DELIVERING,
    OFFLINE
}
