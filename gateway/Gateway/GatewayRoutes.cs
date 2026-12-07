using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace Gateway;

public static class Acces
{
    public const string Public = "Anonymous";
    public const string Connecte = "connecte";
    public const string Restaurateur = "restaurateur";
    public const string Livreur = "livreur";
    public const string Admin = "admin";
    // COO appelant PS7 par /api/service/ps7 : jeton client_credentials avec le rôle ps7-client
    public const string ServiceCoo = "service-coo";
    public const string RoleServiceCoo = "ps7-client";
}

public static class Controles
{
    public const string Cle = "Controle";
    public const string Aucun = "";
    public const string Utilisateur = "utilisateur";
    public const string CreationCommande = "creation-commande";
    public const string Commande = "commande";
    public const string Restaurant = "restaurant";
}

public sealed class GatewayRoutes : IProxyConfigProvider
{
    public const string Front = "front";
    public const string Coo = "coo";
    private const string PrefixeCoo = "/api/coo";

    private record RouteCoo(string Id, string Methodes, string Chemin, string Acces, string Controle = Controles.Aucun);

    // routes du COO autorisées depuis le navigateur
    private static readonly RouteCoo[] RoutesCoo =
    [
        new("restaurants", "GET", "/restaurants", Acces.Public),
        new("creation-restaurant", "POST", "/restaurants", Acces.Admin),
        new("restaurant", "GET", "/restaurants/{restaurantId}", Acces.Public),
        new("carte", "GET", "/restaurants/{restaurantId}/menu", Acces.Public),
        new("creation-plat", "POST", "/restaurants/{restaurantId}/dishes", Acces.Restaurateur, Controles.Restaurant),
        new("photo-restaurant", "GET", "/restaurants/{restaurantId}/image", Acces.Public),
        new("photo-plat", "GET", "/dishes/{dishId}/image", Acces.Public),
        new("horaires", "GET,PUT", "/restaurants/{restaurantId}/schedules/{date}", Acces.Restaurateur, Controles.Restaurant),

        new("utilisateurs", "GET,POST", "/users", Acces.Admin),
        new("commandes-utilisateur", "GET", "/users/{userId}/orders", Acces.Connecte, Controles.Utilisateur),

        new("creation-commande", "POST", "/orders", Acces.Connecte, Controles.CreationCommande),
        new("commande", "GET", "/orders/{orderId}", Acces.Connecte, Controles.Commande),
        new("ajout-plat", "POST", "/orders/{orderId}/dishes", Acces.Connecte, Controles.Commande),
        new("retrait-plat", "DELETE", "/orders/{orderId}/dishes/{dishId}", Acces.Connecte, Controles.Commande),
        new("suggestions", "GET", "/orders/{orderId}/suggestions", Acces.Connecte, Controles.Commande),
        new("lieu-livraison", "PUT", "/orders/{orderId}/delivery-location", Acces.Connecte, Controles.Commande),
        new("heures-livraison", "GET", "/orders/{orderId}/delivery-times", Acces.Connecte, Controles.Commande),
        new("heure-livraison", "PUT", "/orders/{orderId}/delivery-time", Acces.Connecte, Controles.Commande),
        // le COO demande lui-même le devis à PS7 (et l'accepte au paiement)
        new("devis-livraison", "POST", "/orders/{orderId}/delivery-quote", Acces.Connecte, Controles.Commande),
        new("validation", "POST", "/orders/{orderId}/validation", Acces.Connecte, Controles.Commande),
        new("paiement", "POST", "/orders/{orderId}/payment", Acces.Connecte, Controles.Commande),
        new("suivi-livraison", "GET", "/orders/{orderId}/delivery", Acces.Connecte, Controles.Commande),
        new("annulation", "POST", "/orders/{orderId}/cancellation", Acces.Connecte, Controles.Commande),

        new("alertes", "GET", "/admin/alerts", Acces.Admin),
        new("seuils", "GET,PUT", "/admin/monitoring/thresholds", Acces.Admin),
        new("statistiques", "GET", "/admin/monitoring/statistics", Acces.Admin),
    ];

    private readonly InMemoryConfigProvider _config;

    // construit les routes du relais YARP : une par route COO de la liste (/api/coo/...), plus une dernière qui envoie tout le reste au front. Créé une fois au démarrage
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

    // donne ces routes à YARP. Appelée par YARP au démarrage
    public IProxyConfig GetConfig() => _config.GetConfig();

    // modifie chaque requête relayée : retire Cookie, Authorization et les X-User-* du navigateur, ajoute les X-User-* de l'utilisateur connecté et, pour le COO, réécrit le chemin. Branchée dans Program.cs (AddTransforms)
    public static void Transformations(TransformBuilderContext context)
    {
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

            if (transform.HttpContext.Items[ControleAcces.CleCompte] is CompteCoo compte)
            {
                var user = transform.HttpContext.User;
                var roles = user.FindAll(Authentification.ClaimRoles).Select(claim => claim.Value);
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Id", compte.Id.ToString());
                // header en ASCII
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Name", Uri.EscapeDataString(compte.Username));
                transform.ProxyRequest.Headers.TryAddWithoutValidation("X-User-Roles", string.Join(',', roles));
            }
            return ValueTask.CompletedTask;
        });

        if (context.Route.ClusterId == Coo)
        {
            context.AddRequestTransform(transform =>
            {
                transform.Path = CheminCoo(transform.Path);
                return ValueTask.CompletedTask;
            });
        }
    }

    // /api/coo/xxx -> /api/xxx, le chemin attendu par le COO. Utilisée par Transformations et par la trace
    public static string CheminCoo(PathString chemin) => "/api" + chemin.Value![PrefixeCoo.Length..];

    // décrit un service de destination (front ou COO) avec son adresse et 10 s de délai max. Utilisée par le constructeur
    private static ClusterConfig Cluster(string id, string url) => new()
    {
        ClusterId = id,
        Destinations = new Dictionary<string, DestinationConfig> { [id] = new() { Address = url } },
        HttpRequest = new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromSeconds(10) },
    };
}

// YARP renvoie 502/504 sans corps, on ajoute le json
public sealed class ErreursRelais(RequestDelegate next)
{
    // après chaque requête relayée : si le front ou le COO est éteint ou trop lent, écrit un message d'erreur JSON lisible. Branché dans Program.cs (MapReverseProxy)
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
