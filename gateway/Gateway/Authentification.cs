using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Gateway;

public static class Authentification
{
    public const string Oidc = "oidc";
    // jeton client_credentials du COO (Authorization: Bearer) sur /api/service/ps7
    public const string Service = "service";
    public const string ClaimNom = "preferred_username";
    public const string ClaimRoles = "roles";
    public const string ClaimStatutCampus = "campus_status";
    public const string ClaimRestaurant = "restaurant_id";

    // configure la connexion Keycloak : cookie de session polymiam.session, OpenID Connect (code + PKCE) et politiques de rôles. Appelée une fois au démarrage dans Program.cs
    public static IServiceCollection AddAuthentificationKeycloak(this IServiceCollection services, IHostEnvironment environment)
    {
        // en local tout est en http
        var local = environment.IsDevelopment();

        // challenge sur le cookie : 401 en JSON au lieu d'une redirection vers Keycloak
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.Cookie.Name = "polymiam.session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = true;
                options.Events.OnRedirectToLogin = context =>
                    Erreurs.Ecrire(context.HttpContext, StatusCodes.Status401Unauthorized, "Connectez-vous pour continuer.");
                options.Events.OnRedirectToAccessDenied = context =>
                    Erreurs.Ecrire(context.HttpContext, StatusCodes.Status403Forbidden, "Vous n'avez pas accès à cette ressource.");
                // à chaque requête : renouvelle les jetons Keycloak quand ils expirent, et ferme la session si Keycloak refuse
                // (compte désactivé, session révoquée). Les rôles sont relus à chaque renouvellement
                options.Events.OnValidatePrincipal = RenouvellementJetons.ValiderSession;
            })
            .AddOpenIdConnect(Oidc, _ => { })
            .AddJwtBearer(Service, _ => { });

        services.AddHttpClient<RenouvellementJetons>(http => http.Timeout = TimeSpan.FromSeconds(10));

        // validation du jeton du COO : signature avec la clé publique de Keycloak (JWKS), émetteur, audience, expiration
        services.AddOptions<JwtBearerOptions>(Service).Configure<IOptions<GatewayOptions>>((options, gateway) =>
        {
            var oidc = gateway.Value.Oidc;
            options.Authority = oidc.Authority;
            options.Audience = oidc.AudienceService;
            options.RequireHttpsMetadata = !local;
            options.MapInboundClaims = false;
            options.TokenValidationParameters.ValidateIssuer = true;
            options.TokenValidationParameters.ValidateAudience = true;
            options.TokenValidationParameters.ValidateLifetime = true;
            options.TokenValidationParameters.RequireExpirationTime = true;
            options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
            options.TokenValidationParameters.RoleClaimType = ClaimRoles;
            options.TokenValidationParameters.NameClaimType = "azp";
            options.Events = new JwtBearerEvents
            {
                // même format d'erreur JSON que le reste de la passerelle
                OnChallenge = context =>
                {
                    context.HandleResponse();
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    return Erreurs.Ecrire(context.HttpContext, StatusCodes.Status401Unauthorized,
                        context.AuthenticateFailure is null ? "Jeton de service absent." : "Jeton de service invalide ou expiré.");
                },
                OnForbidden = context => Erreurs.Ecrire(context.HttpContext, StatusCodes.Status403Forbidden,
                    "Ce client de service n'a pas le droit d'appeler PS7."),
            };
        });

        services.AddOptions<OpenIdConnectOptions>(Oidc).Configure<IOptions<GatewayOptions>>((options, gateway) =>
        {
            var oidc = gateway.Value.Oidc;
            options.Authority = oidc.Authority;
            options.ClientId = oidc.ClientId;
            options.ClientSecret = oidc.ClientSecret;
            options.RequireHttpsMetadata = !local;

            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            // pour id_token_hint au logout
            options.SaveTokens = true;

            options.MapInboundClaims = false;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.TokenValidationParameters.NameClaimType = ClaimNom;
            options.TokenValidationParameters.RoleClaimType = ClaimRoles;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");

            // sinon "Correlation failed" en http
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            if (local)
            {
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            }

            // connexion annulée ou refusée sur Keycloak : retour sur la page de connexion du front avec un message d'erreur
            options.Events.OnRemoteFailure = context =>
            {
                context.Response.Redirect("/pages/connexion/?erreur=connexion");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });

        services.AddAuthorizationBuilder()
            .AddPolicy(Acces.Connecte, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(Acces.Restaurateur, policy => policy.RequireRole(Acces.Restaurateur, Acces.Admin))
            .AddPolicy(Acces.Livreur, policy => policy.RequireRole(Acces.Livreur, Acces.Admin))
            .AddPolicy(Acces.Admin, policy => policy.RequireRole(Acces.Admin))
            // seulement le jeton Bearer : une session navigateur ne suffit pas
            .AddPolicy(Acces.ServiceCoo, policy => policy
                .AddAuthenticationSchemes(Service)
                .RequireAuthenticatedUser()
                .RequireRole(Acces.RoleServiceCoo));

        return services;
    }

    // déclare les routes /auth/* et /api/me. Appelée une fois au démarrage dans Program.cs
    public static void MapAuthentification(this IEndpointRouteBuilder app)
    {
        // bouton « Se connecter » de la page connexion, ou 401 reçue par client.js : envoie vers la page de login Keycloak
        app.MapGet("/auth/login", (string? returnUrl, HttpContext context, ILoggerFactory loggers) =>
            Connecter(context, returnUrl, inscription: false, loggers)).RequireRateLimiting(Limites.Connexion);

        // « Créer un compte » sur la page connexion : ouvre directement l'inscription Keycloak
        app.MapGet("/auth/register", (string? returnUrl, HttpContext context, ILoggerFactory loggers) =>
            Connecter(context, returnUrl, inscription: true, loggers)).RequireRateLimiting(Limites.Connexion);

        // « Modifier mes informations » sur la page profil : renvoie vers la page de compte Keycloak
        app.MapGet("/auth/compte", (IOptions<GatewayOptions> options) =>
            Results.Redirect(options.Value.Oidc.Authority.TrimEnd('/') + "/account"));

        // « Se déconnecter » (pages profil et connexion) : efface le cookie puis ferme aussi la session Keycloak
        app.MapPost("/auth/logout", (HttpContext context) =>
        {
            if (context.User.Identity?.IsAuthenticated != true)
                return Results.Redirect("/");
            return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" },
                [CookieAuthenticationDefaults.AuthenticationScheme, Oidc]);
        });

        // compte de l'utilisateur connecté (id COO, nom, rôles), 401 sinon. Appelée par compte.js : en-tête de chaque page, connexion, profil, commandes, devis
        app.MapGet("/api/me", async (HttpContext context, CooClient coo) =>
        {
            CompteCoo compte;
            try
            {
                compte = await coo.CompteAsync(context.User, context.RequestAborted);
            }
            catch (Exception e) when (CooClient.EstPanne(e, context))
            {
                return CooClient.Erreur(e);
            }

            return Results.Ok(new
            {
                id = compte.Id,
                username = compte.Username,
                campusStatus = compte.CampusStatus,
                name = context.User.FindFirst("name")?.Value,
                email = context.User.FindFirst("email")?.Value,
                roles = context.User.FindAll(ClaimRoles).Select(claim => claim.Value).ToArray(),
            });
        }).RequireAuthorization(Acces.Connecte);
    }

    // lance la connexion OIDC vers Keycloak, ou redirige tout de suite si l'utilisateur est déjà connecté. Utilisée par /auth/login et /auth/register
    private static async Task Connecter(HttpContext context, string? returnUrl, bool inscription, ILoggerFactory loggers)
    {
        var retour = CheminLocal(returnUrl);
        if (context.User.Identity?.IsAuthenticated == true)
        {
            context.Response.Redirect(retour);
            return;
        }

        var proprietes = new OpenIdConnectChallengeProperties { RedirectUri = retour };
        if (inscription)
            proprietes.Prompt = "create";
        try
        {
            await context.ChallengeAsync(Oidc, proprietes);
        }
        catch (InvalidOperationException e) when (!context.Response.HasStarted)
        {
            // Keycloak pas lancé
            loggers.CreateLogger("Gateway.Authentification").LogWarning("Keycloak injoignable : {Message}", e.Message);
            context.Response.Redirect("/pages/connexion/?erreur=keycloak");
        }
    }

    // ne garde qu'un chemin de notre site (/pages/...), pour ne jamais renvoyer vers un autre site après la connexion. Utilisée par Connecter
    public static string CheminLocal(string? chemin)
    {
        if (string.IsNullOrEmpty(chemin) || chemin[0] != '/')
            return "/";
        if (chemin.Length > 1 && chemin[1] is '/' or '\\')
            return "/";
        return chemin;
    }

    // anti CSRF en plus du SameSite : refuse les POST/PUT/DELETE/PATCH sur /api et /auth envoyés depuis un autre site. Branchée sur chaque requête dans Program.cs
    public static IApplicationBuilder UseVerificationOrigine(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var requete = context.Request;
        var modifie = HttpMethods.IsPost(requete.Method) || HttpMethods.IsPut(requete.Method)
                      || HttpMethods.IsDelete(requete.Method) || HttpMethods.IsPatch(requete.Method);
        var protege = requete.Path.StartsWithSegments("/api") || requete.Path.StartsWithSegments("/auth");
        var origine = requete.Headers.Origin.ToString();

        if (modifie && protege && origine.Length > 0
            && !string.Equals(origine, $"{requete.Scheme}://{requete.Host}", StringComparison.OrdinalIgnoreCase))
        {
            await Erreurs.Ecrire(context, StatusCodes.Status403Forbidden, "Requête refusée : elle ne vient pas du site PolyMiam.");
            return;
        }
        await next(context);
    });
}
