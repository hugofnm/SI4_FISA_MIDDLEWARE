using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.TrackingService;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<TrackingOptions>(builder.Configuration.GetSection("Tracking"));
builder.Services.AddSingleton<ITrackingDependencies, TrackingDependencies>();
builder.Services.AddSingleton<ITrackingEventPublisher, ActiveMqEventPublisher>();
builder.Services.AddSingleton<TrackingService>();
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();
var app = builder.Build();
app.UseServiceModel(services =>
{
    services.AddService<TrackingService>();
    services.AddServiceEndpoint<TrackingService, ITrackingService>(new BasicHttpBinding(), "/TrackingService.svc");
    app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;
});
app.Run();
