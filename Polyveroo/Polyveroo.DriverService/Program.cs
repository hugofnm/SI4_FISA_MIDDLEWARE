using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Polyveroo.DriverService;
using Polyveroo.DriverService.Services;
using Polyveroo.DriverService.Storage;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<DriverOptions>(builder.Configuration.GetSection(DriverOptions.Section));

builder.Services.AddSingleton<DriverStore>();
builder.Services.AddTransient<DriverService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<DriverService>();
    serviceBuilder.AddServiceEndpoint<DriverService, IDriverService>(
        new BasicHttpBinding(), "/DriverService.svc");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.Run();
