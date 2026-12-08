using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Gateway;

// limitation de débit : un même utilisateur (ou une même adresse IP s'il n'est pas connecté) ne peut pas saturer la passerelle
// ni les services derrière. Au-delà : 429 en JSON avec Retry-After. Valeurs dans Gateway:Limites (GatewayOptions)
public static class Limites
{
    public const string Connexion = "connexion";
    public const string Service = "service";
    public const string Positions = "positions";
    public const string Suivi = "suivi";

    // déclare la limite globale (/api et /auth) et les politiques plus strictes. Appelée une fois au démarrage dans Program.cs
    public static IServiceCollection AddLimitesDebit(this IServiceCollection services)
    {
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<GatewayOptions>>((options, gateway) =>
        {
            var limites = gateway.Value.Limites;
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var attente))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Max(1, (int)Math.Ceiling(attente.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Limites")
                    .LogWarning("429 pour {Client} sur {Chemin}", Client(context.HttpContext), context.HttpContext.Request.Path);
                await Erreurs.Ecrire(context.HttpContext, StatusCodes.Status429TooManyRequests,
                    "Trop de requêtes, réessayez dans quelques secondes.");
            };

            // le site (pages, scripts, images du front) n'est pas compté, seulement les API et la connexion
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/auth")
                    ? RateLimitPartition.GetTokenBucketLimiter(Client(context), _ =>
                        SeauDeJetons(limites.ApiRafale, limites.ApiParSeconde))
                    : RateLimitPartition.GetNoLimiter(""));

            // essais de connexion / inscription : par adresse IP, fenêtre d'une minute
            options.AddPolicy(Connexion, context => RateLimitPartition.GetFixedWindowLimiter(Ip(context), _ =>
                new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limites.ConnexionParMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            // COO : par client de service (claim azp du jeton)
            options.AddPolicy(Service, context => RateLimitPartition.GetTokenBucketLimiter(Client(context), _ =>
                SeauDeJetons(limites.ServiceRafale, limites.ServiceParSeconde)));

            // positions d'un livreur pendant un trajet
            options.AddPolicy(Positions, context => RateLimitPartition.GetTokenBucketLimiter(Client(context), _ =>
                SeauDeJetons(limites.PositionsRafale, limites.PositionsParSeconde)));

            // flux de suivi ouverts en même temps (chacun garde un abonnement au broker)
            options.AddPolicy(Suivi, context => RateLimitPartition.GetConcurrencyLimiter(Client(context), _ =>
                new ConcurrencyLimiterOptions { PermitLimit = limites.SuivisSimultanes, QueueLimit = 0 }));
        });
        return services;
    }

    private static TokenBucketRateLimiterOptions SeauDeJetons(int rafale, int parSeconde) => new()
    {
        TokenLimit = rafale,
        TokensPerPeriod = parSeconde,
        ReplenishmentPeriod = TimeSpan.FromSeconds(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    // utilisateur connecté (session ou client de service), sinon adresse IP
    private static string Client(HttpContext context) =>
        context.User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } nom } ? "u:" + nom : Ip(context);

    private static string Ip(HttpContext context) => "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "inconnue");
}
