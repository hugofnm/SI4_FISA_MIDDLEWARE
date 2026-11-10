using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.Extensions.Options;
using Polyveroo.RoutingService.Haversine;
using Polyveroo.RoutingService.JCDecauxProxy;
using Polyveroo.RoutingService.OpenRouteService;
using Polyveroo.RoutingService.Services;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<OrsOptions>(builder.Configuration.GetSection(OrsOptions.Section));
builder.Services.AddHttpClient<OrsClient>((sp, http) =>
{
    http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<OrsOptions>>().Value.BaseUrl);
    http.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<Cache<OrsSummary>>();
builder.Services.AddSingleton<HaversineEstimator>();

builder.Services.Configure<JCDecauxProxyOptions>(builder.Configuration.GetSection(JCDecauxProxyOptions.Section));
// singleton pour garder la ChannelFactory, elle coûte cher à créer
builder.Services.AddSingleton<JCDecauxProxyClient>();

builder.Services.AddTransient<RoutingService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<RoutingService>();
    serviceBuilder.AddServiceEndpoint<RoutingService, IRoutingService>(new BasicHttpBinding(), "/RoutingService.svc");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.Run();
