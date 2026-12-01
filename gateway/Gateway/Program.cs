using Gateway;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Model;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();
builder.Services.AddOptions<GatewayOptions>()
    .Bind(builder.Configuration.GetSection(GatewayOptions.Section))
    .ValidateOnStart();

builder.Services.AddAuthentificationKeycloak(builder.Environment);

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<CooClient>((services, http) =>
{
    http.BaseAddress = new Uri(services.GetRequiredService<IOptions<GatewayOptions>>().Value.CooUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
}).AddHttpMessageHandler(() => new TraceCoo());
builder.Services.AddSingleton<IPs7Client, Ps7Client>();
builder.Services.AddSingleton<Livreurs>();
builder.Services.AddHostedService<LivreurAuto>();

builder.Services.AddReverseProxy().AddTransforms(GatewayRoutes.Transformations);
builder.Services.AddSingleton<IProxyConfigProvider, GatewayRoutes>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
app.Logger.LogInformation("Passerelle : front {Front}, COO {Coo}, PS7 {Job}, Keycloak {Keycloak}",
    options.FrontUrl, options.CooUrl, options.JobServiceUrl, options.Oidc.Authority);
if (string.IsNullOrEmpty(options.CleServiceCoo))
    app.Logger.LogWarning("Gateway:CleServiceCoo vide : le COO ne pourra pas demander de devis ni de livraison à PS7");

app.UseTrace();
app.UseVerificationOrigine();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthentification();
app.MapPs7().RequireAuthorization(Acces.Connecte);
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
    // ajoute chaque appel au COO dans la trace (./gateway/launch.sh logs --trace)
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
