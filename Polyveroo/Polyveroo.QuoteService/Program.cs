using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.EntityFrameworkCore;
using Polyveroo.QuoteService;
using Polyveroo.SharedLibrary.Contracts;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<QuoteOptions>(builder.Configuration.GetSection(QuoteOptions.Section));
builder.Services.AddDbContextFactory<QuoteDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Quotes")));
builder.Services.AddSingleton<IQuoteDependencies, QuoteDependencies>();
builder.Services.AddSingleton<QuoteService>();
builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

var app = builder.Build();

// crée la base polyveroo_quotes et ses tables au premier lancement (docker compose up -d avant)
CreateDatabase(app);
app.UseServiceModel(services =>
{
    services.AddService<QuoteService>();
    services.AddServiceEndpoint<QuoteService, IQuoteService>(new BasicHttpBinding(), "/QuoteService.svc");
    app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;
});

app.Run();

static void CreateDatabase(WebApplication app)
{
    var logger = app.Services.GetRequiredService<ILogger<QuoteDbContext>>();
    // postgres met quelques secondes à démarrer après docker compose up, on réessaie un peu
    for (int attempt = 1; ; attempt++)
    {
        try
        {
            using var db = app.Services.GetRequiredService<IDbContextFactory<QuoteDbContext>>().CreateDbContext();
            db.Database.EnsureCreated();
            // bases créées avant l'heure promise (pas de migrations) : colonne ajoutée si besoin
            db.Database.ExecuteSqlRaw("""ALTER TABLE quotes ADD COLUMN IF NOT EXISTS "Request_DeliverAt" timestamp with time zone""");
            return;
        }
        catch (Exception e) when (attempt < 10)
        {
            logger.LogWarning("PostgreSQL injoignable ({Message}), docker compose up -d dans Polyveroo ? Nouvel essai dans 2 s", e.Message);
            Thread.Sleep(2000);
        }
    }
}
