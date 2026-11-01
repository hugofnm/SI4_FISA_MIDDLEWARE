using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.Extensions.Options;
using Polyveroo.RoutingService;
using Polyveroo.RoutingService.OpenRouteService;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddServiceModelServices()
    .AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

builder.Services.Configure<OrsOptions>(builder.Configuration.GetSection(OrsOptions.Section));
builder.Services.AddHttpClient<OrsClient>((services, client) =>
{
    var ors = services.GetRequiredService<IOptions<OrsOptions>>().Value;
    client.BaseAddress = new Uri(ors.BaseUrl);
    client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", ors.ApiKey);
});
builder.Services.AddTransient<RoutingSoapService>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder
        .AddService<RoutingSoapService>()
        .AddServiceEndpoint<RoutingSoapService, IRoutingSoapService>(new BasicHttpBinding(), "/RoutingService.svc");
});

app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;

if (string.IsNullOrWhiteSpace(app.Services.GetRequiredService<IOptions<OrsOptions>>().Value.ApiKey))
    app.Logger.LogWarning("Pas de clé ORS, à mettre avec : dotnet user-secrets set \"OpenRouteService:ApiKey\" \"<clé>\"");

app.Run();
