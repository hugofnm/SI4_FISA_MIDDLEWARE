using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.EntityFrameworkCore;
using Polyveroo.JobService;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<JobOptions>(builder.Configuration.GetSection(JobOptions.Section));
// une factory plutôt qu'un DbContext : JobService est un singleton, il ouvre un contexte par opération
builder.Services.AddDbContextFactory<JobDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Jobs")));
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IJobEventPublisher, ActiveMqJobEventPublisher>();
builder.Services.AddSingleton<IJobDependencies, JobDependencies>();
builder.Services.AddSingleton<Polyveroo.JobService.JobService>();
builder.Services.AddHostedService<JobEventRetryService>();

var app = builder.Build();

// crée la base polyveroo_jobs et ses tables au premier lancement (docker compose up -d avant)
CreateDatabase(app);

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

static void CreateDatabase(WebApplication app)
{
    var logger = app.Services.GetRequiredService<ILogger<JobDbContext>>();
    // postgres met quelques secondes à démarrer après docker compose up, on réessaie un peu
    for (int attempt = 1; ; attempt++)
    {
        try
        {
            using var db = app.Services.GetRequiredService<IDbContextFactory<JobDbContext>>().CreateDbContext();
            db.Database.EnsureCreated();
            // bases créées avant l'heure promise et les échecs (pas de migrations) : colonnes ajoutées si besoin
            db.Database.ExecuteSqlRaw("""
                ALTER TABLE jobs ADD COLUMN IF NOT EXISTS "AvailableFrom" timestamp with time zone NOT NULL DEFAULT now();
                ALTER TABLE jobs ADD COLUMN IF NOT EXISTS "FailureReason" character varying(30);
                ALTER TABLE jobs ADD COLUMN IF NOT EXISTS "Request_DeliverAt" timestamp with time zone;
                """);
            return;
        }
        catch (Exception e) when (attempt < 10)
        {
            logger.LogWarning("PostgreSQL injoignable ({Message}), docker compose up -d dans Polyveroo ? Nouvel essai dans 2 s", e.Message);
            Thread.Sleep(2000);
        }
    }
}
