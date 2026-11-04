using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IJobStore>(_ => new FileJobStore(Path.GetFullPath(
    builder.Configuration["Job:StoragePath"] ?? "data/jobs.json", builder.Environment.ContentRootPath)));
builder.Services.AddSingleton<IJobEventPublisher, ActiveMqJobEventPublisher>();
builder.Services.AddSingleton<Polyveroo.JobService.JobService>();
builder.Services.AddHostedService<JobEventRetryService>();

var app = builder.Build();

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<Polyveroo.JobService.JobService>();
    serviceBuilder.AddServiceEndpoint<Polyveroo.JobService.JobService, IJobService>(
        new BasicHttpBinding(), "/JobService.svc");

    // expose le WSDL sur /JobService.svc?wsdl
    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.Run();
