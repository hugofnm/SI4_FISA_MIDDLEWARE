using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.EntityFrameworkCore;
using Polyveroo.DriverService;
using Polyveroo.DriverService.Services;
using Polyveroo.DriverService.Storage;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<DriverOptions>(builder.Configuration.GetSection(DriverOptions.Section));

builder.Services.AddDbContextFactory<DriverDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Drivers")));
builder.Services.AddSingleton<DriverStore>();
builder.Services.AddTransient<DriverService>();

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

// crée la base polyveroo_drivers et ses tables au premier lancement (docker compose up -d avant)
CreateDatabase(app);

app.UseServiceModel(serviceBuilder =>
{
    serviceBuilder.AddService<DriverService>();
    serviceBuilder.AddServiceEndpoint<DriverService, IDriverService>(
        new BasicHttpBinding(), "/DriverService.svc");

    var metadata = app.Services.GetRequiredService<ServiceMetadataBehavior>();
    metadata.HttpGetEnabled = true;
});

app.Run();

static void CreateDatabase(WebApplication app)
{
    var logger = app.Services.GetRequiredService<ILogger<DriverDbContext>>();
    // postgres met quelques secondes à démarrer après docker compose up, on réessaie un peu
    for (int attempt = 1; ; attempt++)
    {
        try
        {
            using var db = app.Services.GetRequiredService<IDbContextFactory<DriverDbContext>>().CreateDbContext();
            db.Database.EnsureCreated();
            return;
        }
        catch (Exception e) when (attempt < 10)
        {
            logger.LogWarning("PostgreSQL injoignable ({Message}), docker compose up -d dans Polyveroo ? Nouvel essai dans 2 s", e.Message);
            Thread.Sleep(2000);
        }
    }
}
