using System.Text.Json.Serialization;

namespace Polyveroo.JCDecauxProxyService.JCDecaux;

public class JCDecauxContract
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("commercial_name")] public string? CommercialName { get; set; }
    [JsonPropertyName("country_code")] public string? CountryCode { get; set; }
    [JsonPropertyName("cities")] public List<string>? Cities { get; set; }
}

// format v1 : bien plus léger que la v3, une ville se télécharge en quelques secondes même sur un réseau lent
public class JCDecauxStation
{
    [JsonPropertyName("number")] public int Number { get; set; }
    [JsonPropertyName("contract_name")] public string ContractName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("address")] public string? Address { get; set; }
    [JsonPropertyName("position")] public JCDecauxPosition Position { get; set; } = new();
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("available_bikes")] public int AvailableBikes { get; set; }
    [JsonPropertyName("available_bike_stands")] public int AvailableBikeStands { get; set; }
}

public class JCDecauxPosition
{
    [JsonPropertyName("lat")] public double Latitude { get; set; }
    [JsonPropertyName("lng")] public double Longitude { get; set; }
}
