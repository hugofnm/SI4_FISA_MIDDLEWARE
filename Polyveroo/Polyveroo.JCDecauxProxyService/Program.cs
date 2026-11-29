using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.Extensions.Options;
using Polyveroo.JCDecauxProxyService.JCDecaux;
using Polyveroo.JCDecauxProxyService.Services;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<JCDecauxOptions>(builder.Configuration.GetSection(JCDecauxOptions.Section));
builder.Services.AddHttpClient<JCDecauxClient>((sp, http) =>
{
    http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<JCDecauxOptions>>().Value.BaseUrl);
    // les stations sont chargées en tâche de fond (StationsRefresher), on peut attendre un réseau lent
    http.Timeout = TimeSpan.FromSeconds(60);
});

// singleton pour que le cache survive entre les requêtes
builder.Services.AddSingleton<Cache<List<JCDecauxContract>>>();
builder.Services.AddSingleton<StationsRefresher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<StationsRefresher>());
builder.Services.AddTransient<JCDecauxProxyService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<JCDecauxProxyService>();
    serviceBuilder.AddServiceEndpoint<JCDecauxProxyService, IJCDecauxProxyService>(
        new BasicHttpBinding(), "/JCDecauxProxyService.svc");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.Run();
