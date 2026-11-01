using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Polyveroo.JCDecauxProxyService.JCDecaux;

// appels HTTP bruts vers l'API JCDecaux, sans cache (le cache est géré par le service)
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

    // sans paramètre contract l'API renvoie les stations de toutes les villes
    public List<JCDecauxStation> GetAllStations() => Get<List<JCDecauxStation>>("v3/stations");

    // le contrat de service est synchrone donc on utilise les versions synchrones de HttpClient
    // (plutôt que .Result sur la version async)
    private T Get<T>(string path)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new InvalidOperationException("JCDecaux:ApiKey n'est pas configurée (dotnet user-secrets set \"JCDecaux:ApiKey\" <clé>).");

        var url = $"{path}?apiKey={Uri.EscapeDataString(_options.ApiKey)}";
        using HttpResponseMessage response = _http.Send(new HttpRequestMessage(HttpMethod.Get, url));
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"JCDecaux a répondu {(int)response.StatusCode} sur {path}.", null, response.StatusCode);

        using var stream = response.Content.ReadAsStream();
        return JsonSerializer.Deserialize<T>(stream)
               ?? throw new InvalidOperationException($"Réponse vide de JCDecaux sur {path}.");
    }
}
