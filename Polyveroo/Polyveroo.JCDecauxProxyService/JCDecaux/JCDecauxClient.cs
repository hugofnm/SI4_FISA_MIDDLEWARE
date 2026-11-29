using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Polyveroo.JCDecauxProxyService.JCDecaux;

public class JCDecauxClient
{
    private readonly HttpClient _http;
    private readonly JCDecauxOptions _options;

    public JCDecauxClient(HttpClient http, IOptions<JCDecauxOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public List<JCDecauxContract> GetContracts() => Get<List<JCDecauxContract>>("v1/contracts");

    // les stations d'un seul contrat (ex. "lyon"), pas toute l'Europe
    public List<JCDecauxStation> GetStations(string contract) =>
        Get<List<JCDecauxStation>>("v1/stations", $"contract={Uri.EscapeDataString(contract)}&");

    private T Get<T>(string path, string query = "")
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new InvalidOperationException("JCDecaux:ApiKey n'est pas configurée (dotnet user-secrets set \"JCDecaux:ApiKey\" <clé>).");

        var url = $"{path}?{query}apiKey={Uri.EscapeDataString(_options.ApiKey)}";
        using HttpResponseMessage response = _http.Send(new HttpRequestMessage(HttpMethod.Get, url));
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"JCDecaux a répondu {(int)response.StatusCode} sur {path}.", null, response.StatusCode);

        using var stream = response.Content.ReadAsStream();
        return JsonSerializer.Deserialize<T>(stream)
               ?? throw new InvalidOperationException($"Réponse vide de JCDecaux sur {path}.");
    }
}
