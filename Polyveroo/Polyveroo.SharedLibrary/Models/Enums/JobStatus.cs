using System.Text.Json.Serialization;

namespace Polyveroo.SharedLibrary.Models.Enums;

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