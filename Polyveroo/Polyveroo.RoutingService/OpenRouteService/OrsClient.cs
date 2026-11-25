using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.RoutingService.OpenRouteService;

public class OrsClient
{
    private static DateTime _pausedUntil = DateTime.MinValue;

    private readonly HttpClient _http;
    private readonly Cache<OrsSummary> _directionsCache;
    private readonly OrsOptions _options;

    public OrsClient(HttpClient http, Cache<OrsSummary> directionsCache, IOptions<OrsOptions> options)
    {
        _http = http;
        _directionsCache = directionsCache;
        _options = options.Value;
    }

    public OrsSummary GetDirections(Position from, Position to)
    {
        return GetDirections(from, to, _options.Profile);
    }

    public OrsSummary GetBikeDirections(Position from, Position to)
    {
        return GetDirections(from, to, _options.BikeProfile);
    }

    private OrsSummary GetDirections(Position from, Position to, string profile)
    {
        var key = $"{profile}|{from}|{to}";
        return _directionsCache.Get(key, _options.DirectionsTtl, () => RequestDirections(from, to, profile));
    }

    private OrsSummary RequestDirections(Position from, Position to, string profile)
    {
        var body = new
        {
            coordinates = new[] { ToLonLat(from), ToLonLat(to) },
            preference = "fastest",
            instructions = false
        };
        // en geojson pour avoir le tracé en clair, sans décoder de polyline
        var response = Post<OrsGeoJsonResponse>($"openrouteservice/v2/directions/{profile}/geojson", body);

        // si départ == arrivée ORS renvoie un summary vide {}, du coup Distance et Duration restent à 0
        if (response.Features.Count == 0)
            return new OrsSummary();
        var feature = response.Features[0];
        var summary = feature.Properties.Summary;
        summary.Path = feature.Geometry.Coordinates
            .Where(c => c.Length >= 2)
            .Select(c => new Position(c[1], c[0]))
            .ToList();
        return summary;
    }

    public OrsTour Optimize(Position start, List<DeliveryJob> jobs)
    {
        // chaque job = un shipment (pickup puis delivery), l'index du job sert d'id
        // sauf si le colis est déjà récupéré : il reste juste le dropoff, donc un "job" vroom simple
        var shipments = new List<object>();
        var dropoffsOnly = new List<object>();
        for (int i = 0; i < jobs.Count; i++)
        {
            if (jobs[i].Status == JobStatus.PICKED_UP)
            {
                dropoffsOnly.Add(new { id = i, location = ToLonLat(jobs[i].Request.Dropoff) });
                continue;
            }
            shipments.Add(new
            {
                pickup = new { id = i, location = ToLonLat(jobs[i].Request.Pickup) },
                delivery = new { id = i, location = ToLonLat(jobs[i].Request.Dropoff) }
            });
        }

        var body = new Dictionary<string, object>();
        body["vehicles"] = new[] { new { id = 0, profile = _options.Profile, start = ToLonLat(start) } };
        // on n'envoie pas de liste vide à vroom
        if (shipments.Count > 0)
            body["shipments"] = shipments;
        if (dropoffsOnly.Count > 0)
            body["jobs"] = dropoffsOnly;
        body["options"] = new { g = true }; // sinon vroom renvoie pas la distance
        var response = Post<OrsOptimizationResponse>("vroom/v0", body);

        if (response.Unassigned.Count > 0 || response.Routes.Count == 0)
            throw new OrsException("ORS n'a pas réussi à placer tous les jobs dans la tournée.");
        return response.Routes[0];
    }

    private T Post<T>(string path, object body)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            // pas de clé : on se rabat sur le vol d'oiseau comme pour une panne
            throw new OrsException("OpenRouteService:ApiKey n'est pas configurée (dotnet user-secrets set \"OpenRouteService:ApiKey\" <clé>).",
                unavailable: true);

        if (DateTime.UtcNow < _pausedUntil)
            throw new OrsException("ORS en pause après une erreur", unavailable: true);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.TryAddWithoutValidation("Authorization", _options.ApiKey);
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using HttpResponseMessage response = _http.Send(request);
            using var reader = new StreamReader(response.Content.ReadAsStream());
            var json = reader.ReadToEnd();

            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var unavailable = status == 403 || status == 410 || status == 429 || status >= 500;
                if (unavailable)
                    _pausedUntil = DateTime.UtcNow + _options.PauseAfterError;
                throw new OrsException($"HTTP {status} {ReadError(json)}", null, unavailable);
            }

            return JsonSerializer.Deserialize<T>(json)
                   ?? throw new OrsException($"Réponse vide de ORS sur {path}.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            _pausedUntil = DateTime.UtcNow + _options.PauseAfterError;
            throw new OrsException($"ORS ne répond pas ({e.Message})", e, unavailable: true);
        }
        catch (JsonException e)
        {
            throw new OrsException($"réponse illisible ({e.Message})", e);
        }
    }

    // ORS renvoie soit {"error": {"code": 2010, "message": "..."}} soit {"error": "..."} (clé invalide, optimization)
    private static string ReadError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var error = doc.RootElement.GetProperty("error");
            if (error.ValueKind == JsonValueKind.Object)
                return error.GetProperty("message").GetString() ?? json;
            return error.GetString() ?? json;
        }
        catch (Exception)
        {
            return json; // pas le format attendu, on renvoie la réponse brute
        }
    }

    // polyline encodée de Google (celle de vroom), précision 5 : https://developers.google.com/maps/documentation/utilities/polylinealgorithm
    public static List<Position> DecodePolyline(string? encoded)
    {
        var points = new List<Position>();
        if (string.IsNullOrEmpty(encoded))
            return points;
        int index = 0, lat = 0, lon = 0;
        while (index < encoded.Length)
        {
            lat += NextValue(encoded, ref index);
            lon += NextValue(encoded, ref index);
            points.Add(new Position(lat / 1e5, lon / 1e5));
        }
        return points;
    }

    private static int NextValue(string encoded, ref int index)
    {
        int result = 0, shift = 0, b;
        do
        {
            b = encoded[index++] - 63;
            result |= (b & 0x1f) << shift;
            shift += 5;
        } while (b >= 0x20 && index < encoded.Length);
        return (result & 1) != 0 ? ~(result >> 1) : result >> 1;
    }

    // attention ORS veut [longitude, latitude], pas l'inverse
    private static double[] ToLonLat(Position position)
    {
        return new[] { position.Longitude, position.Latitude };
    }
}
