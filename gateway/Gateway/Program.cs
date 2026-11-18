using Gateway;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;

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
});
builder.Services.AddSingleton<IPs7Client, Ps7Client>();
builder.Services.AddSingleton<Livreurs>();
builder.Services.AddSingleton<LiensCommandes>();

builder.Services.AddReverseProxy().AddTransforms(GatewayRoutes.Transformations);
builder.Services.AddSingleton<IProxyConfigProvider, GatewayRoutes>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
app.Logger.LogInformation("Passerelle : front {Front}, COO {Coo}, PS7 {Job}, Keycloak {Keycloak}",
    options.FrontUrl, options.CooUrl, options.JobServiceUrl, options.Oidc.Authority);

app.UseVerificationOrigine();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthentification();
app.MapPs7().RequireAuthorization(Acces.Connecte);
app.MapLivreur().RequireAuthorization(Acces.Livreur);
app.MapCampus().RequireAuthorization(Acces.Admin);

// sinon le front renvoie sa 404.html
app.Map("/api/{**reste}", (HttpContext context) =>
    Erreurs.Resultat(StatusCodes.Status404NotFound, $"Aucune route {context.Request.Path}."));

app.MapReverseProxy(proxy =>
{
    proxy.UseMiddleware<ErreursRelais>();
    proxy.UseMiddleware<ControleAcces>();
    proxy.UseLoadBalancing();
});

app.Run();

public partial class Program;
