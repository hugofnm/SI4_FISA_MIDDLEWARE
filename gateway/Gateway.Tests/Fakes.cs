using System.Collections.Concurrent;
using System.Security.Claims;
using System.ServiceModel;
using System.Text.Encodings.Web;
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

// un vrai petit serveur HTTP sur un port libre : YARP doit relayer par le réseau, comme vers le vrai COO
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

// COO en mémoire : alice et bob, une commande chacun
public static class FauxCoo
{
    public static readonly Guid Alice = Guid.Parse("6f1d3b2a-8c4e-4a7f-9b10-2e5c7d9a1a11");
    public static readonly Guid Bob = Guid.Parse("0c8e5f47-1d2b-4e93-a6c8-7b4f2e9d0b22");
    public static readonly Guid CommandeAlice = Guid.Parse("3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841");
    public static readonly Guid CommandeBob = Guid.Parse("a91d4e07-2c6b-4f18-8e3a-c5f9b2d12842");

    public static void Routes(WebApplication app)
    {
        var comptes = new ConcurrentDictionary<string, object>
        {
            ["alice"] = new { id = Alice, username = "alice", campusStatus = "STUDENT" },
            ["bob"] = new { id = Bob, username = "bob", campusStatus = "STAFF" },
        };
        var commandes = new Dictionary<Guid, Guid> { [CommandeAlice] = Alice, [CommandeBob] = Bob };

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
        // HttpRequest et pas HttpContext : sinon le lambda est pris comme RequestDelegate et le résultat est perdu
        app.MapPost("/api/orders", async (HttpRequest request) =>
            Results.Json(await request.ReadFromJsonAsync<Dictionary<string, object>>(), statusCode: StatusCodes.Status201Created));
        app.MapGet("/api/orders/{orderId}", (string orderId) =>
            Guid.TryParse(orderId, out var id) && commandes.TryGetValue(id, out var proprietaire)
                ? Results.Ok(new { id, userId = proprietaire, status = "DRAFT" })
                : Results.Json(new { status = 404, message = "commande inconnue" }, statusCode: StatusCodes.Status404NotFound));
        app.MapPost("/api/orders/{orderId}/payment", () => Results.Ok(new { paid = true }));
        app.MapGet("/api/admin/alerts", () => Array.Empty<object>());
        app.MapGet("/api/restaurants/{restaurantId}/schedules/{date}", (string restaurantId, string date) =>
            Results.Ok(new { restaurantId, date }));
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

    // exception levée par tous les appels, pour simuler un service arrêté ou trop lent
    public Exception? Panne { get; set; }

    public DeliveryJob GetJob(Guid jobId)
    {
        if (Panne is not null)
            throw Panne;
        if (jobId != JobConnu)
            throw new FaultException($"La mission {jobId} est introuvable.");
        return Mission(jobId);
    }

    public DeliveryStatus GetDeliveryStatus(Guid followId) =>
        new() { FollowId = followId, Status = JobStatus.PICKED_UP, Position = new Position(48.8446, 2.3481) };

    public Driver GetDriver(Guid driverId) =>
        new() { Id = driverId, Name = "Tom", Status = DriverStatus.DELIVERING, Position = new Position(48.8446, 2.3481) };

    public Quote RequestQuote(DeliveryRequest request)
    {
        var erreurs = request.Validate();
        if (erreurs.Count > 0)
            throw new FaultException(string.Join(" ", erreurs));
        return new Quote { Request = request, Price = 7.45m, EstimatedTime = TimeSpan.FromMinutes(25), Distance = 1830.5 };
    }

    public DeliveryJob AcceptQuote(Guid quoteId)
    {
        if (quoteId != QuoteConnu)
            throw new FaultException("Devis introuvable ou déjà accepté.");
        return Mission(Guid.NewGuid());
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
        // comme après un aller-retour SOAP : l'heure est en UTC mais le Kind est perdu
        Deadline = new DateTime(2026, 11, 18, 12, 41, 0, DateTimeKind.Unspecified),
        Status = JobStatus.ACCEPTED,
        DriverId = Guid.NewGuid(),
        FollowId = Guid.NewGuid(),
    };
}

// remplace la session Keycloak dans les tests : l'utilisateur est donné par des en-têtes de test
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
