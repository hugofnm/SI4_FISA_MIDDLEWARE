using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DriverStatus
{
    AVAILABLE,
    DELIVERING,
    OFFLINE
}
