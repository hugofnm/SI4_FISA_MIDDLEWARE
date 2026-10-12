using System.Text.Json.Serialization;

namespace Polyveroo.JCDecauxProxyService.JCDecaux;

// format brut renvoyé par l'API JCDecaux, converti en Station (SharedLibrary) avant de sortir du service

// GET v1/contracts
public class JCDecauxContract
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("commercial_name")] public string? CommercialName { get; set; }
    [JsonPropertyName("country_code")] public string? CountryCode { get; set; }
    [JsonPropertyName("cities")] public List<string>? Cities { get; set; }
}

// GET v3/stations
public class JCDecauxStation
{
    [JsonPropertyName("number")] public int Number { get; set; }
    [JsonPropertyName("contractName")] public string ContractName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("address")] public string? Address { get; set; }
    [JsonPropertyName("position")] public JCDecauxPosition Position { get; set; } = new();
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("connected")] public bool Connected { get; set; }
    [JsonPropertyName("totalStands")] public JCDecauxStands? TotalStands { get; set; }
}

public class JCDecauxPosition
{
    [JsonPropertyName("latitude")] public double Latitude { get; set; }
    [JsonPropertyName("longitude")] public double Longitude { get; set; }
}

public class JCDecauxStands
{
    [JsonPropertyName("availabilities")] public JCDecauxAvailabilities Availabilities { get; set; } = new();
    [JsonPropertyName("capacity")] public int Capacity { get; set; }
}

public class JCDecauxAvailabilities
{
    [JsonPropertyName("bikes")] public int Bikes { get; set; }
    [JsonPropertyName("stands")] public int Stands { get; set; }
}
