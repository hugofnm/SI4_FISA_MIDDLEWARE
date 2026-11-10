using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus
{
    PENDING,
    ACCEPTED,
    PICKED_UP,
    DELIVERED,
    CANCELLED,
}