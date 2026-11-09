using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.Extensions.Options;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<JobOptions>(builder.Configuration.GetSection(JobOptions.Section));
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IJobStore>(sp => new FileJobStore(Path.GetFullPath(
    sp.GetRequiredService<IOptions<JobOptions>>().Value.StoragePath, builder.Environment.ContentRootPath)));
builder.Services.AddSingleton<IJobEventPublisher, ActiveMqJobEventPublisher>();
builder.Services.AddSingleton<IJobDependencies, JobDependencies>();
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
