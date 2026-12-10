using System.Collections.Concurrent;
using System.Security.Claims;
using System.ServiceModel;
using System.Text.Encodings.Web;
using System.Threading.Channels;
using Gateway;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Gateway.Tests;

public record RequeteRecue(string Methode, string CheminEtQuery, Dictionary<string, string> EnTetes, string Corps);

// vrai serveur sur un port libre pour que YARP passe par le réseau
public sealed class FauxServeur : IAsyncDisposable
{
    private readonly WebApplication _app;

    public ConcurrentQueue<RequeteRecue> Requetes { get; } = new();
    public string Url { get; private set; } = "";

    private FauxServeur(WebApplication app) => _app = app;

    public static async Task<FauxServeur> DemarrerAsync(Action<WebApplication> routes)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var serveur = new FauxServeur(app);

        app.Use(async (context, next) =>
        {
            context.Request.EnableBuffering();
            var corps = await new StreamReader(context.Request.Body).ReadToEndAsync();
            context.Request.Body.Position = 0;
            serveur.Requetes.Enqueue(new RequeteRecue(context.Request.Method,
                context.Request.Path + context.Request.QueryString,
                context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
                corps));
            await next(context);
        });
        routes(app);

        await app.StartAsync();
        serveur.Url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return serveur;
    }

    public RequeteRecue? Derniere(string chemin) =>
        Requetes.LastOrDefault(r => r.CheminEtQuery.StartsWith(chemin, StringComparison.Ordinal));

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

public static class FauxCoo
{
    public static readonly Guid Alice = Guid.Parse("6f1d3b2a-8c4e-4a7f-9b10-2e5c7d9a1a11");
    public static readonly Guid Bob = Guid.Parse("0c8e5f47-1d2b-4e93-a6c8-7b4f2e9d0b22");
    public static readonly Guid CommandeAlice = Guid.Parse("3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841");
    public static readonly Guid CommandeBob = Guid.Parse("a91d4e07-2c6b-4f18-8e3a-c5f9b2d12842");
    public static readonly Guid CommandeAliceEnCours = Guid.Parse("5b7c9d1e-3f2a-4b6c-8d0e-1f2a3b4c5d6e");
    // suivi de CommandeAliceEnCours (un livreur l'a acceptée) ; CommandeAlice n'a pas encore de livreur
    public static readonly Guid SuiviAliceEnCours = Guid.Parse("9e8d7c6b-5a49-4382-a716-f5e4d3c2b1a0");

    public static void Routes(WebApplication app)
    {
        var comptes = new ConcurrentDictionary<string, object>
        {
            ["alice"] = new { id = Alice, username = "alice", campusStatus = "STUDENT" },
            ["bob"] = new { id = Bob, username = "bob", campusStatus = "STAFF" },
        };
        var commandes = new Dictionary<Guid, Guid> { [CommandeAlice] = Alice, [CommandeBob] = Bob, [CommandeAliceEnCours] = Alice };

        app.MapGet("/api/users", () => comptes.Values);
        app.MapPost("/api/users", async (HttpContext context) =>
        {
            var demande = await context.Request.ReadFromJsonAsync<Dictionary<string, string>>();
            var compte = new { id = Guid.NewGuid(), username = demande!["username"], campusStatus = demande["campusStatus"] };
            comptes[compte.username] = compte;
            return Results.Created($"/api/users/{compte.id}", compte);
        });
        app.MapGet("/api/users/{userId}/orders", () => Array.Empty<object>());
        app.MapGet("/api/restaurants", () => new[] { new { id = "la-tavola", name = "La Tavola" } });
        app.MapGet("/api/restaurants/{restaurantId}/image", () => Results.Bytes([0xFF, 0xD8, 0xFF], "image/jpeg"));
        app.MapGet("/api/dishes/{dishId}/image", () => Results.Bytes([0xFF, 0xD8, 0xFF], "image/jpeg"));
        // HttpRequest et pas HttpContext sinon c'est pris pour un RequestDelegate
        app.MapPost("/api/orders", async (HttpRequest request) =>
            Results.Json(await request.ReadFromJsonAsync<Dictionary<string, object>>(), statusCode: StatusCodes.Status201Created));
        app.MapGet("/api/orders/{orderId}", (string orderId) =>
            Guid.TryParse(orderId, out var id) && commandes.TryGetValue(id, out var proprietaire)
                ? Results.Ok(new { id, userId = proprietaire, status = "REGISTERED" })
                : Results.Json(new { status = 404, message = "commande inconnue" }, statusCode: StatusCodes.Status404NotFound));
        app.MapPost("/api/orders/{orderId}/payment", () => Results.Ok(new { paid = true }));
        app.MapGet("/api/orders/{orderId}/delivery", (Guid orderId) =>
            orderId == CommandeAliceEnCours ? Results.Ok(new { orderId, status = "ASSIGNED", followId = SuiviAliceEnCours })
            : orderId == CommandeAlice ? Results.Ok(new { orderId, status = "ACCEPTED", followId = (Guid?)null })
            : Results.Json(new { status = 404, message = "aucune livraison" }, statusCode: StatusCodes.Status404NotFound));
        app.MapPost("/api/orders/{orderId}/delivery-quote", () => Results.Ok(new { quoteReference = "q-1", price = 4.5 }));
        app.MapGet("/api/orders/{orderId}/suggestions", () => new[] { new { id = "mochi", name = "Mochi" } });
        app.MapPost("/api/orders/{orderId}/cancellation", (Guid orderId) => Results.Ok(new { id = orderId, status = "CANCELLED" }));
        app.MapGet("/api/admin/alerts", () => Array.Empty<object>());
        app.MapGet("/api/admin/monitoring/statistics", () => new { totalOrders = 0, failedOrders = 0, failureRate = 0.0 });
        app.MapGet("/api/restaurants/{restaurantId}/schedules/{date}", (string restaurantId, string date) =>
            Results.Ok(new { restaurantId, date }));
        // renvoient le corps reçu, pour vérifier qu'il est relayé tel quel
        app.MapPost("/api/restaurants", async (HttpRequest request) =>
            Results.Json(await request.ReadFromJsonAsync<Dictionary<string, object>>(), statusCode: StatusCodes.Status201Created));
        app.MapPost("/api/restaurants/{restaurantId}/dishes", async (HttpRequest request) =>
            Results.Json(await request.ReadFromJsonAsync<Dictionary<string, object>>(), statusCode: StatusCodes.Status201Created));
    }
}

public static class FauxFront
{
    public static void Routes(WebApplication app)
    {
        app.MapGet("/", () => Results.Content("<!doctype html><title>accueil</title>", "text/html"));
        app.MapFallback(() => Results.Content("<!doctype html><title>404</title>", "text/html", statusCode: 404));
    }
}

public sealed class FauxPs7 : IPs7Client
{
    public static readonly Guid JobConnu = Guid.Parse("6f1c2a3b-0000-4000-8000-000000000001");
    public static readonly Guid QuoteConnu = Guid.Parse("a2b4c6d8-0000-4000-8000-000000000002");

    public Exception? Panne { get; set; }

    public DeliveryJob GetJob(Guid jobId)
    {
        if (Panne is not null)
            throw Panne;
        if (Missions.TryGetValue(jobId, out var mission))
            return mission;
        if (jobId != JobConnu)
            throw new FaultException($"La mission {jobId} est introuvable.");
        return Mission(jobId);
    }

    public Polyveroo.SharedLibrary.Models.Route ComputeFastestRoute(Position from, Position to) => new()
    {
        Distance = 1200,
        Duration = TimeSpan.FromMinutes(6),
        Path = [from, new Position((from.Latitude + to.Latitude) / 2, from.Longitude, null), to],
    };

    public void CancelJob(Guid jobId)
    {
        var mission = Missions[jobId];
        if (mission.Status == JobStatus.PICKED_UP)
            throw new FaultException("Le livreur a déjà récupéré le repas, la livraison ne peut plus être annulée.");
        mission.Status = JobStatus.CANCELLED;
    }

    public DeliveryStatus GetDeliveryStatus(Guid followId) =>
        new() { FollowId = followId, Status = JobStatus.PICKED_UP, Position = new Position(48.8446, 2.3481), DriverName = "Tom" };

    public Driver GetDriver(Guid driverId) => Livreurs.TryGetValue(driverId, out var livreur)
        ? livreur
        : new() { Id = driverId, Name = "Tom", Status = DriverStatus.DELIVERING, Position = new Position(48.8446, 2.3481) };

    public Quote RequestQuote(DeliveryRequest request)
    {
        var erreurs = request.Validate();
        if (erreurs.Count > 0)
            throw new FaultException(string.Join(" ", erreurs));
        DernierDevis = request;
        return new Quote
        {
            Id = QuoteConnu, Request = request, Price = 7.45m, EstimatedTime = TimeSpan.FromMinutes(25), Distance = 1830.5,
            // Kind perdu comme après SOAP
            ExpiresAt = new DateTime(2026, 11, 18, 12, 31, 0, DateTimeKind.Unspecified)
        };
    }

    public DeliveryJob AcceptQuote(Guid quoteId)
    {
        if (quoteId != QuoteConnu)
            throw new FaultException("Devis introuvable.");
        var mission = Mission(Guid.NewGuid());
        // comme PS7 : la mission garde la demande du devis (et sa référence)
        if (DernierDevis is not null)
            mission.Request = DernierDevis;
        mission.Status = JobStatus.PENDING;
        mission.DriverId = null;
        mission.FollowId = null;
        Missions[mission.Id] = mission;
        return mission;
    }

    public DeliveryRequest? DernierDevis { get; set; }

    // livreurs et missions en mémoire
    public ConcurrentDictionary<Guid, Driver> Livreurs { get; } = new();
    public ConcurrentDictionary<Guid, DeliveryJob> Missions { get; } = new();

    public List<Driver> GetDrivers() => Livreurs.Values.ToList();

    public Driver CreateDriver(Driver driver)
    {
        var cree = new Driver { Name = driver.Name, Position = driver.Position };
        Livreurs[cree.Id] = cree;
        return cree;
    }

    public void SetDriverStatus(Guid driverId, DriverStatus status) => Livreurs[driverId].Status = status;

    public void UpdateDriverPosition(Guid driverId, Position position) => Livreurs[driverId].Position = position;

    public List<DeliveryJob> GetPendingJobs() => Missions.Values.Where(j => j.Status == JobStatus.PENDING).ToList();

    public List<DeliveryJob> GetDriverJobs(Guid driverId) =>
        Missions.Values.Where(j => j.DriverId == driverId && j.Status is JobStatus.ACCEPTED or JobStatus.PICKED_UP).ToList();

    public JobDetails GetJobDetails(Guid jobId, Guid driverId) => new() { Job = Missions[jobId], DeadlinesRespected = true };

    public Route GetDriverTour(Guid driverId) => new();

    public Guid AcceptJob(Guid jobId, Guid driverId)
    {
        var mission = Missions[jobId];
        if (mission.Status != JobStatus.PENDING)
            throw new FaultException($"La mission {jobId} n'est plus disponible.");
        mission.Status = JobStatus.ACCEPTED;
        mission.DriverId = driverId;
        mission.FollowId = Guid.NewGuid();
        return mission.FollowId.Value;
    }

    public DeliveryJob GetJobByFollowId(Guid followId) =>
        Missions.Values.FirstOrDefault(j => j.FollowId == followId) ?? throw new FaultException($"Suivi {followId} introuvable.");

    public void UpdateTrackingPosition(Guid followId, Position position) =>
        Livreurs[GetJobByFollowId(followId).DriverId!.Value].Position = position;

    public void ConfirmPickup(Guid followId) => GetJobByFollowId(followId).Status = JobStatus.PICKED_UP;

    public void CompleteDelivery(Guid followId) => GetJobByFollowId(followId).Status = JobStatus.DELIVERED;

    public void ReportFailure(Guid followId, FailureReason reason)
    {
        var mission = GetJobByFollowId(followId);
        mission.Status = JobStatus.FAILED;
        mission.FailureReason = reason;
    }

    private static DeliveryJob Mission(Guid id) => new()
    {
        Id = id,
        Request = new DeliveryRequest
        {
            Pickup = new Position(48.8428, 2.3496, "La Tavola"),
            Dropoff = new Position(48.8483, 2.3448, "12 rue des Écoles"),
            ItemCount = 2,
        },
        Price = 7.45m,
        Distance = 1830.5,
        // Kind perdu comme après SOAP
        Deadline = new DateTime(2026, 11, 18, 12, 41, 0, DateTimeKind.Unspecified),
        Status = JobStatus.ACCEPTED,
        DriverId = Guid.NewGuid(),
        FollowId = Guid.NewGuid(),
    };
}

// user donné par les headers X-Test-*
public sealed class AuthTest(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Schema = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var nom = Request.Headers["X-Test-User"].ToString();
        if (nom.Length == 0)
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim>
        {
            new(Authentification.ClaimNom, nom),
            new("name", nom),
            new("email", $"{nom}@polymiam.test"),
        };
        foreach (var role in Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries))
            claims.Add(new Claim(Authentification.ClaimRoles, role));
        var restaurant = Request.Headers["X-Test-Restaurant"].ToString();
        if (restaurant.Length > 0)
            claims.Add(new Claim(Authentification.ClaimRestaurant, restaurant));

        var identite = new ClaimsIdentity(claims, Schema, Authentification.ClaimNom, Authentification.ClaimRoles);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identite), Schema)));
    }
}

// broker de test : les abonnements de la passerelle, et des messages publiés à la main
public sealed class FauxBroker : ISuiviBroker
{
    public bool Indisponible { get; set; }
    public ConcurrentDictionary<Guid, Abonnement> Abonnements { get; } = new();

    public IAbonnementSuivi Abonner(Guid followId)
    {
        if (Indisponible)
            throw new BrokerIndisponible("Le suivi en direct est indisponible.");
        var abonnement = new Abonnement(this, followId);
        Abonnements[followId] = abonnement;
        return abonnement;
    }

    // attend que la passerelle soit abonnée au suivi, puis publie un message comme PS7
    public async Task PublierAsync(Guid followId, string type, object evenement)
    {
        for (var i = 0; i < 100 && !Abonnements.ContainsKey(followId); i++)
            await Task.Delay(50);
        Abonnements[followId].Canal.Writer.TryWrite(new MessageSuivi(type, System.Text.Json.JsonSerializer.Serialize(evenement)));
    }

    public sealed class Abonnement(FauxBroker broker, Guid followId) : IAbonnementSuivi
    {
        public Channel<MessageSuivi> Canal { get; } = Channel.CreateUnbounded<MessageSuivi>();
        public bool Ferme { get; private set; }
        public ChannelReader<MessageSuivi> Messages => Canal.Reader;

        public void Dispose()
        {
            Ferme = true;
            Canal.Writer.TryComplete();
            broker.Abonnements.TryRemove(new KeyValuePair<Guid, Abonnement>(followId, this));
        }
    }
}
