using Gateway;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();
builder.Services.AddOptions<GatewayOptions>()
    .Bind(builder.Configuration.GetSection(GatewayOptions.Section))
    .ValidateOnStart();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
app.Logger.LogInformation("Passerelle : front {Front}, COO {Coo}, PS7 {Job}, Keycloak {Keycloak}",
    options.FrontUrl, options.CooUrl, options.JobServiceUrl, options.Oidc.Authority);

app.Run(context =>
{
    context.Response.StatusCode = StatusCodes.Status404NotFound;
    return context.Response.WriteAsJsonAsync(new { error = "Aucune route n'est encore configurée." });
});

app.Run();
