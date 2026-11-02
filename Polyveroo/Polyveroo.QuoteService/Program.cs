using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Polyveroo.QuoteService;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<QuoteOptions>(builder.Configuration.GetSection(QuoteOptions.Section));
builder.Services.AddSingleton<IQuoteDependencies, QuoteDependencies>();
builder.Services.AddSingleton<QuoteService>();
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();
app.UseServiceModel(services =>
{
    services.AddService<QuoteService>();
    services.AddServiceEndpoint<QuoteService, IQuoteService>(new BasicHttpBinding(), "/QuoteService.svc");
    app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;
});

app.Run();
