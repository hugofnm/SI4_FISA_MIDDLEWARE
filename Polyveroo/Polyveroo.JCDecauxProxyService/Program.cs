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
    http.Timeout = TimeSpan.FromSeconds(10);
});

// caches en singleton pour survivre entre les requêtes, le service lui est recréé à chaque appel
builder.Services.AddSingleton<Cache<List<JCDecauxContract>>>();
builder.Services.AddSingleton<Cache<List<Station>>>();
builder.Services.AddTransient<JCDecauxProxyService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
// le WSDL utilise l'hôte de la requête (localhost, IP...) plutôt que le nom de la machine
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<JCDecauxProxyService>();
    serviceBuilder.AddServiceEndpoint<JCDecauxProxyService, IJCDecauxProxyService>(
        new BasicHttpBinding(), "/JCDecauxProxyService.svc");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true; // WSDL sur /JCDecauxProxyService.svc?wsdl
});

app.Run();
