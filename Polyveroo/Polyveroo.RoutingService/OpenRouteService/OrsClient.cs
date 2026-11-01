using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsClient(HttpClient http, IOptions<OrsOptions> options)
{
    private readonly string _profile = options.Value.Profile;

    public async Task<DirectionsSummary> GetDirectionsAsync(IEnumerable<Position> points)
    {
        var body = new
        {
            coordinates = points.Select(ToLonLat),
            preference = "fastest",
            instructions = false,
            geometry = false
        };
        var response = await PostAsync<DirectionsResponse>($"v2/directions/{_profile}", body);

        // si départ == arrivée ORS renvoie un summary vide -> 0 m et 0 s
        return response.Routes.FirstOrDefault()?.Summary ?? new DirectionsSummary();
    }

    public async Task<OptimizationRoute> OptimizeAsync(Position start, List<DeliveryJob> jobs)
    {
        var body = new
        {
            vehicles = new[] { new { id = 0, profile = _profile, start = ToLonLat(start) } },
            shipments = jobs.Select((job, i) => new
            {
                pickup = new { id = i, location = ToLonLat(job.Request.Pickup) },
                delivery = new { id = i, location = ToLonLat(job.Request.Dropoff) }
            }),
            // g = true sinon vroom renvoie pas la distance
            options = new { g = true }
        };
        var response = await PostAsync<OptimizationResponse>("optimization", body);

        if (response.Code != 0)
            throw new OrsException(response.Error ?? $"code {response.Code}");
        if (response.Unassigned.Count > 0 || response.Routes.Count == 0)
            throw new OrsException("tous les jobs n'ont pas pu être placés dans la tournée");
        return response.Routes[0];
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        try
        {
            // StringContent plutôt que PostAsJsonAsync pour avoir un Content-Length (sinon envoyé en chunked)
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(path, content);
            if (!response.IsSuccessStatusCode)
                throw new OrsException(await ReadErrorAsync(response));
            return await response.Content.ReadFromJsonAsync<T>() ?? throw new OrsException("réponse vide");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new OrsException($"appel impossible ({e.Message})", e);
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        var message = raw;
        try
        {
            using var json = JsonDocument.Parse(raw);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error))
                message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m)
                    ? m.ToString()
                    : error.ToString();
        }
        catch (JsonException)
        {
        }
        return $"HTTP {(int)response.StatusCode} {message}";
    }

    private static double[] ToLonLat(Position position) => [position.Longitude, position.Latitude];
}
