using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace Gateway;

// qui peut appeler une route (politiques d'autorisation, "Anonymous" est la valeur réservée de YARP)
public static class Acces
{
    public const string Public = "Anonymous";
    public const string Connecte = "connecte";
    public const string Restaurateur = "restaurateur";
    public const string Admin = "admin";
}

// contrôles faits par ControleAcces avant de relayer, selon la métadonnée "Controle" de la route
public static class Controles
{
    public const string Cle = "Controle";
    public const string Aucun = "";
    public const string Utilisateur = "utilisateur";
    public const string CreationCommande = "creation-commande";
    public const string Commande = "commande";
    public const string Restaurant = "restaurant";
}

// routes YARP construites en code depuis GatewayOptions, pour ne pas répéter les URL dans appsettings.json
public sealed class GatewayRoutes : IProxyConfigProvider
{
    public const string Front = "front";
    public const string Coo = "coo";
    private const string PrefixeCoo = "/api/coo";

    private record RouteCoo(string Id, string Methodes, string Chemin, string Acces, string Controle = Controles.Aucun);

    // liste blanche : seules ces routes du COO sont joignables depuis le navigateur.
    // POST /api/deliveries/{orderId}/status n'y est pas : c'est PS7 qui l'appelle, de serveur à serveur
    private static readonly RouteCoo[] RoutesCoo =
    [
        new("restaurants", "GET", "/restaurants", Acces.Public),
        new("restaurant", "GET", "/restaurants/{restaurantId}", Acces.Public),
        new("carte", "GET", "/restaurants/{restaurantId}/menu", Acces.Public),
        new("horaires", "GET,PUT", "/restaurants/{restaurantId}/schedules/{date}", Acces.Restaurateur, Controles.Restaurant),

        new("utilisateurs", "GET,POST", "/users", Acces.Admin),
        new("commandes-utilisateur", "GET", "/users/{userId}/orders", Acces.Connecte, Controles.Utilisateur),

        new("creation-commande", "POST", "/orders", Acces.Connecte, Controles.CreationCommande),
        new("commande", "GET", "/orders/{orderId}", Acces.Connecte, Controles.Commande),
        new("ajout-plat", "POST", "/orders/{orderId}/dishes", Acces.Connecte, Controles.Commande),
        new("retrait-plat", "DELETE", "/orders/{orderId}/dishes/{dishId}", Acces.Connecte, Controles.Commande),
        new("lieu-livraison", "PUT", "/orders/{orderId}/delivery-location", Acces.Connecte, Controles.Commande),
        new("heures-livraison", "GET", "/orders/{orderId}/delivery-times", Acces.Connecte, Controles.Commande),
        new("heure-livraison", "PUT", "/orders/{orderId}/delivery-time", Acces.Connecte, Controles.Commande),
        new("validation", "POST", "/orders/{orderId}/validation", Acces.Connecte, Controles.Commande),
        new("paiement", "POST", "/orders/{orderId}/payment", Acces.Connecte, Controles.Commande),
        new("suivi-livraison", "GET", "/orders/{orderId}/delivery", Acces.Connecte, Controles.Commande),

        new("alertes", "GET", "/admin/alerts", Acces.Admin),
        new("seuils", "GET,PUT", "/admin/monitoring/thresholds", Acces.Admin),
    ];

    private readonly InMemoryConfigProvider _config;

    public GatewayRoutes(IOptions<GatewayOptions> options)
    {
        var settings = options.Value;

        var routes = RoutesCoo.Select(route => new RouteConfig
        {
            RouteId = $"coo-{route.Id}",
            ClusterId = Coo,
            Match = new RouteMatch { Path = PrefixeCoo + route.Chemin, Methods = route.Methodes.Split(',') },
            AuthorizationPolicy = route.Acces,
            Metadata = new Dictionary<string, string> { [Controles.Cle] = route.Controle },
        }).ToList();

        // tout ce qui n'est pas sous /api ni /auth : pages, CSS, JS et images du front
        routes.Add(new RouteConfig
        {
            RouteId = Front,
            ClusterId = Front,
            Order = int.MaxValue,
            Match = new RouteMatch { Path = "/{**reste}" },
            AuthorizationPolicy = Acces.Public,
        });

        _config = new InMemoryConfigProvider(routes, [Cluster(Front, settings.FrontUrl), Cluster(Coo, settings.CooUrl)]);
    }

    public IProxyConfig GetConfig() => _config.GetConfig();

    public static void Transformations(TransformBuilderContext context)
    {
        // la session de la passerelle et les en-têtes d'identité envoyés par le client ne sortent pas
        context.AddRequestHeaderRemove("Cookie");
        context.AddRequestHeaderRemove("Authorization");
        context.AddRequestTransform(transform =>
        {
            var aRetirer = transform.ProxyRequest.Headers
                .Select(header => header.Key)
                .Where(nom => nom.StartsWith("X-User-", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var nom in aRetirer)
                transform.ProxyRequest.Headers.Remove(nom);

            // identité vérifiée par la passerelle (compte COO trouvé par ControleAcces), ignorée par le COO pour l'instant
            if (transform.HttpContext.Items[ControleAcces.CleCompte] is CompteCoo compte)
            {
                var user = transform.HttpContext.User;
                var roles = user.FindAll(Authentification.ClaimRoles).Select(claim => claim.Value);
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Id", compte.Id.ToString());
                // un en-tête HTTP doit rester en ASCII
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Name", Uri.EscapeDataString(compte.Username));
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Roles", string.Join(',', roles));
            }
            return ValueTask.CompletedTask;
        });

        if (context.Route.ClusterId == Coo)
        {
            // /api/coo/restaurants -> /api/restaurants, la query string est gardée telle quelle
            context.AddRequestTransform(transform =>
            {
                transform.Path = "/api" + transform.Path.Value![PrefixeCoo.Length..];
                return ValueTask.CompletedTask;
            });
        }
    }

    private static ClusterConfig Cluster(string id, string url) => new()
    {
        ClusterId = id,
        Destinations = new Dictionary<string, DestinationConfig> { [id] = new() { Address = url } },
        HttpRequest = new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromSeconds(10) },
    };
}

// YARP répond 502 ou 504 sans corps quand un backend ne répond pas : on ajoute le JSON lu par client.js
public sealed class ErreursRelais(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (context.GetForwarderErrorFeature() is null || context.Response.HasStarted)
            return;
        if (context.Response.StatusCode is not (StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable
            or StatusCodes.Status504GatewayTimeout))
            return;

        var service = context.GetReverseProxyFeature().Route.Config.ClusterId == GatewayRoutes.Coo
            ? "Le service de commande"
            : "Le site";
        if (context.Response.StatusCode == StatusCodes.Status504GatewayTimeout)
            await Erreurs.Ecrire(context, StatusCodes.Status504GatewayTimeout, $"{service} n'a pas répondu à temps.");
        else
            await Erreurs.Ecrire(context, StatusCodes.Status502BadGateway, $"{service} est injoignable.");
    }
}
