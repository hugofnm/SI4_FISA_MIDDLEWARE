using Gateway;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Model;

var builder = WebApplication.CreateBuilder(args);

// pas d'en-tête Server (on ne donne pas la techno utilisée)
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.Services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();
builder.Services.AddOptions<GatewayOptions>()
    .Bind(builder.Configuration.GetSection(GatewayOptions.Section))
    .ValidateOnStart();

builder.Services.AddAuthentificationKeycloak(builder.Environment);
builder.Services.AddLimitesDebit();
if (!builder.Environment.IsDevelopment())
    builder.Services.AddHsts(hsts => hsts.MaxAge = TimeSpan.FromDays(365));

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<CooClient>((services, http) =>
{
    http.BaseAddress = new Uri(services.GetRequiredService<IOptions<GatewayOptions>>().Value.CooUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler(() => new TraceCoo());
builder.Services.AddSingleton<IPs7Client, Ps7Client>();
builder.Services.AddSingleton<Livreurs>();
builder.Services.AddSingleton<ISuiviBroker, SuiviActiveMq>();
builder.Services.AddHostedService<LivreurAuto>();

builder.Services.AddReverseProxy().AddTransforms(GatewayRoutes.Transformations);
builder.Services.AddSingleton<IProxyConfigProvider, GatewayRoutes>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
app.Logger.LogInformation("Passerelle : front {Front}, COO {Coo}, PS7 {Job}, Keycloak {Keycloak}",
    options.FrontUrl, options.CooUrl, options.JobServiceUrl, options.Oidc.Authority);
if (string.IsNullOrEmpty(options.BrokerPassword))
    app.Logger.LogWarning("Gateway:BrokerPassword vide : connexion anonyme au broker, refusée si le broker est protégé (suivi en direct indisponible)");

// HTTPS hors développement : redirection et HSTS (terminaison TLS sur la passerelle)
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseEnTetesSecurite();
app.UseTrace();
app.UseLimiteCorps();
app.UseVerificationOrigine();
app.UseAuthentication();
app.UseAuthorization();
// après l'autorisation : l'utilisateur (session ou client de service) est connu pour compter ses requêtes
app.UseRateLimiter();

app.MapAuthentification();
app.MapPs7().RequireAuthorization(Acces.Connecte);
app.MapSuivi().RequireAuthorization(Acces.Connecte).RequireRateLimiting(Limites.Suivi);
app.MapServicePs7();
app.MapLivreur().RequireAuthorization(Acces.Livreur);
app.MapCampus().RequireAuthorization(Acces.Admin);

// sinon le front renvoie sa 404.html
app.Map("/api/{**reste}", (HttpContext context) =>
    Erreurs.Resultat(StatusCodes.Status404NotFound, $"Aucune route {context.Request.Path}."));

app.MapReverseProxy(proxy =>
{
    proxy.UseMiddleware<ErreursRelais>();
    proxy.UseMiddleware<ControleAcces>();
    // ajoute chaque appel au COO dans la trace (./gateway/launch.py trace)
    proxy.Use((context, next) =>
    {
        if (context.GetReverseProxyFeature().Route.Config.ClusterId == GatewayRoutes.Coo)
            Trace.Ajouter("coo", $"{context.Request.Method} {GatewayRoutes.CheminCoo(context.Request.Path)}");
        return next(context);
    });
    proxy.UseLoadBalancing();
});

app.Run();

public partial class Program;
