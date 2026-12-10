using Microsoft.Extensions.Options;

namespace Gateway;

public class GatewayOptions
{
    public const string Section = "Gateway";

    public string FrontUrl { get; set; } = "";
    public string CooUrl { get; set; } = "";

    public string QuoteServiceUrl { get; set; } = "";
    public string JobServiceUrl { get; set; } = "";
    public string DriverServiceUrl { get; set; } = "";
    public string TrackingServiceUrl { get; set; } = "";
    // tracé restaurant -> client affiché au client sur la page de suivi
    public string RoutingServiceUrl { get; set; } = "http://localhost:5081/RoutingService.svc";

    // broker ActiveMQ : la passerelle s'y abonne (compte en lecture seule) pour relayer le suivi au navigateur.
    // Le mot de passe est dans les user-secrets ou Gateway__BrokerPassword (launch.py)
    public string BrokerUrl { get; set; } = "tcp://localhost:61616";
    public string BrokerUsername { get; set; } = "lecteur";
    public string BrokerPassword { get; set; } = "";
    // commentaire SSE envoyé régulièrement pour garder la connexion ouverte et détecter un navigateur parti
    public TimeSpan SuiviBattement { get; set; } = TimeSpan.FromSeconds(15);

    // taille maximale du corps d'une requête : nos API n'échangent que de petits JSON
    public long TailleMaxCorps { get; set; } = 64 * 1024;

    public LimitesOptions Limites { get; set; } = new();

    // démo sans espace livreur : un livreur automatique accepte et livre chaque mission (Gateway__LivreurAuto=true)
    public bool LivreurAuto { get; set; }
    public TimeSpan LivreurAutoPause { get; set; } = TimeSpan.FromSeconds(2);

    public OidcOptions Oidc { get; set; } = new();
}

// limitation de débit (voir Limites.cs). Les valeurs par défaut laissent passer un usage normal du site
public class LimitesOptions
{
    // toutes les requêtes /api et /auth, par utilisateur connecté (sinon par adresse IP) : seau de jetons
    public int ApiRafale { get; set; } = 200;
    public int ApiParSeconde { get; set; } = 10;
    // /auth/login et /auth/register, par adresse IP
    public int ConnexionParMinute { get; set; } = 10;
    // /api/service/ps7, par client de service (COO)
    public int ServiceRafale { get; set; } = 60;
    public int ServiceParSeconde { get; set; } = 5;
    // positions envoyées par un livreur (une toutes les 150 ms environ pendant un trajet)
    public int PositionsRafale { get; set; } = 20;
    public int PositionsParSeconde { get; set; } = 10;
    // flux de suivi ouverts en même temps par un utilisateur
    public int SuivisSimultanes { get; set; } = 3;
}

public class OidcOptions
{
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    // dans les user-secrets
    public string ClientSecret { get; set; } = "";
    // audience exigée dans le jeton client_credentials du COO (mapper « audience » du client polymiam-coo)
    public string AudienceService { get; set; } = "polymiam-gateway";
}

public class GatewayOptionsValidator : IValidateOptions<GatewayOptions>
{
    // vérifie la configuration au démarrage (adresses des services, client Keycloak) : la passerelle refuse de démarrer s'il manque quelque chose. Appelée par ValidateOnStart dans Program.cs
    public ValidateOptionsResult Validate(string? name, GatewayOptions options)
    {
        var errors = new List<string>();
        Check(errors, nameof(options.FrontUrl), options.FrontUrl);
        Check(errors, nameof(options.CooUrl), options.CooUrl);
        Check(errors, nameof(options.QuoteServiceUrl), options.QuoteServiceUrl);
        Check(errors, nameof(options.JobServiceUrl), options.JobServiceUrl);
        Check(errors, nameof(options.DriverServiceUrl), options.DriverServiceUrl);
        Check(errors, nameof(options.TrackingServiceUrl), options.TrackingServiceUrl);
        if (!Uri.TryCreate(options.BrokerUrl, UriKind.Absolute, out _))
            errors.Add($"{GatewayOptions.Section}:BrokerUrl doit être une adresse de broker (ex. tcp://localhost:61616).");
        if (options.TailleMaxCorps <= 0)
            errors.Add($"{GatewayOptions.Section}:TailleMaxCorps doit être positive.");

        var oidc = options.Oidc ?? new OidcOptions();
        Check(errors, "Oidc:Authority", oidc.Authority);
        if (string.IsNullOrWhiteSpace(oidc.ClientId))
            errors.Add($"{GatewayOptions.Section}:Oidc:ClientId est obligatoire (client Keycloak de la passerelle).");
        if (string.IsNullOrWhiteSpace(oidc.ClientSecret))
            errors.Add($"{GatewayOptions.Section}:Oidc:ClientSecret manque : "
                       + "dotnet user-secrets set \"Gateway:Oidc:ClientSecret\" \"<secret du client Keycloak>\" --project gateway/Gateway");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    // ajoute une erreur si l'adresse n'est pas une URL http(s) complète. Utilisée par Validate
    private static void Check(List<string> errors, string key, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            errors.Add($"{GatewayOptions.Section}:{key} doit être une adresse http(s) complète (valeur actuelle : \"{url}\").");
    }
}
