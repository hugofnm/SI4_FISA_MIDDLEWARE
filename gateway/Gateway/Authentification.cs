using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Gateway;

public static class Authentification
{
    public const string Oidc = "oidc";
    public const string ClaimNom = "preferred_username";
    public const string ClaimRoles = "roles";
    public const string ClaimStatutCampus = "campus_status";
    public const string ClaimRestaurant = "restaurant_id";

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
            })
            .AddOpenIdConnect(Oidc, _ => { });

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
            .AddPolicy(Acces.Admin, policy => policy.RequireRole(Acces.Admin));

        return services;
    }

    public static void MapAuthentification(this IEndpointRouteBuilder app)
    {
        app.MapGet("/auth/login", (string? returnUrl, HttpContext context, ILoggerFactory loggers) =>
            Connecter(context, returnUrl, inscription: false, loggers));

        app.MapGet("/auth/register", (string? returnUrl, HttpContext context, ILoggerFactory loggers) =>
            Connecter(context, returnUrl, inscription: true, loggers));

        app.MapGet("/auth/compte", (IOptions<GatewayOptions> options) =>
            Results.Redirect(options.Value.Oidc.Authority.TrimEnd('/') + "/account"));

        app.MapPost("/auth/logout", (HttpContext context) =>
        {
            if (context.User.Identity?.IsAuthenticated != true)
                return Results.Redirect("/");
            return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" },
                [CookieAuthenticationDefaults.AuthenticationScheme, Oidc]);
        });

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

    public static string CheminLocal(string? chemin)
    {
        if (string.IsNullOrEmpty(chemin) || chemin[0] != '/')
            return "/";
        if (chemin.Length > 1 && chemin[1] is '/' or '\\')
            return "/";
        return chemin;
    }

    // anti CSRF en plus du SameSite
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
