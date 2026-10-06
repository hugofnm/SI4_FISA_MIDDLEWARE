using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus
{
    PENDING,
    ACCEPTED,
    // pour l'instant rien dans le diagramme ne met PICKED_UP ou CANCELLED, à voir qui s'en occupe
    PICKED_UP,
    DELIVERED,
    CANCELED,
}