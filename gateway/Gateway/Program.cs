using Gateway;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();
builder.Services.AddOptions<GatewayOptions>()
    .Bind(builder.Configuration.GetSection(GatewayOptions.Section))
    .ValidateOnStart();

builder.Services.AddSingleton<IPs7Client, Ps7Client>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
app.Logger.LogInformation("Passerelle : front {Front}, COO {Coo}, PS7 {Job}, Keycloak {Keycloak}",
    options.FrontUrl, options.CooUrl, options.JobServiceUrl, options.Oidc.Authority);

app.MapPs7();

// le reste arrive avec le relais du front
app.MapFallback((HttpContext context) =>
    Erreurs.Resultat(StatusCodes.Status404NotFound, $"Aucune route {context.Request.Path}."));

app.Run();

public partial class Program;
