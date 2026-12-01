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

    // clé que le COO envoie (en-tête X-Service-Key) pour appeler PS7 par /api/service/ps7 ; dans les user-secrets
    // ou Gateway__CleServiceCoo (launch.py). Vide : le COO ne peut pas joindre PS7
    public string CleServiceCoo { get; set; } = "";

    // démo sans espace livreur : un livreur automatique accepte et livre chaque mission (Gateway__LivreurAuto=true)
    public bool LivreurAuto { get; set; }
    public TimeSpan LivreurAutoPause { get; set; } = TimeSpan.FromSeconds(2);

    public OidcOptions Oidc { get; set; } = new();
}

public class OidcOptions
{
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    // dans les user-secrets
    public string ClientSecret { get; set; } = "";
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
