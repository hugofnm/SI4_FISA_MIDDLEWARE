using Microsoft.EntityFrameworkCore;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.QuoteService;

// un devis tel qu'on le garde en base : le Quote envoyé au client + ce qui sert à l'acceptation
public class QuoteRecord
{
    public Guid Id { get; set; }
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public TimeSpan EstimatedTime { get; set; }
    public double Distance { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool IsBeingAccepted { get; set; }
    public Guid? JobId { get; set; } // rempli une fois accepté, on garde le devis pour l'historique

    public static QuoteRecord From(Quote quote, DateTime now) => new()
    {
        Id = quote.Id,
        Request = quote.Request,
        Price = quote.Price,
        EstimatedTime = quote.EstimatedTime,
        Distance = quote.Distance,
        CreatedAt = now,
        ExpiresAt = quote.ExpiresAt
    };

    public Quote ToQuote() => new()
    {
        Id = Id,
        Request = new DeliveryRequest
        {
            Pickup = new Position(Request.Pickup.Latitude, Request.Pickup.Longitude, Request.Pickup.Name),
            Dropoff = new Position(Request.Dropoff.Latitude, Request.Dropoff.Longitude, Request.Dropoff.Name),
            ItemCount = Request.ItemCount,
            Weight = Request.Weight,
            Reference = Request.Reference,
            Urgency = Request.Urgency,
            DeliverAt = Request.DeliverAt is { } deliverAt ? DateTime.SpecifyKind(deliverAt, DateTimeKind.Utc) : null
        },
        Price = Price,
        EstimatedTime = EstimatedTime,
        Distance = Distance,
        ExpiresAt = ExpiresAt
    };
}

public class QuoteDbContext : DbContext
{
    public QuoteDbContext(DbContextOptions<QuoteDbContext> options) : base(options)
    {
    }

    public DbSet<QuoteRecord> Quotes => Set<QuoteRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QuoteRecord>(quote =>
        {
            quote.ToTable("quotes");
            quote.HasKey(q => q.Id);
            quote.Property(q => q.Price).HasPrecision(10, 2);
            // deux acceptations en même temps : la 2e ne retrouve plus IsBeingAccepted = false -> erreur
            quote.Property(q => q.IsBeingAccepted).IsConcurrencyToken();
            quote.HasIndex(q => q.ExpiresAt);
            quote.OwnsOne(q => q.Request, request =>
            {
                request.Property(r => r.Urgency).HasConversion<string>().HasMaxLength(10);
                request.Property(r => r.Reference).HasMaxLength(100);
                request.OwnsOne(r => r.Pickup);
                request.OwnsOne(r => r.Dropoff);
                request.Navigation(r => r.Pickup).IsRequired();
                request.Navigation(r => r.Dropoff).IsRequired();
            });
            quote.Navigation(q => q.Request).IsRequired();
        });
    }
}
