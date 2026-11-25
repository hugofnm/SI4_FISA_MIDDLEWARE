using Microsoft.EntityFrameworkCore;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JobService;

public class JobDbContext : DbContext
{
    public JobDbContext(DbContextOptions<JobDbContext> options) : base(options)
    {
    }

    public DbSet<DeliveryJob> Jobs => Set<DeliveryJob>();
    public DbSet<PendingJobEvent> PendingEvents => Set<PendingJobEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeliveryJob>(job =>
        {
            job.ToTable("jobs");
            job.HasKey(j => j.Id);
            job.Property(j => j.Price).HasPrecision(10, 2);
            // enums en texte, c'est plus lisible quand on regarde la base
            job.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);
            // si deux livreurs acceptent en même temps, le 2e UPDATE ne trouve plus le statut d'origine -> erreur
            job.Property(j => j.Status).IsConcurrencyToken();
            job.HasIndex(j => j.Status);
            job.HasIndex(j => j.DriverId);
            job.HasIndex(j => j.FollowId).IsUnique();
            // un devis ne donne qu'une mission (CreateJob rejoué)
            job.HasIndex(j => j.QuoteId);
            job.Property(j => j.FailureReason).HasConversion<string>().HasMaxLength(30);
            // la demande et ses positions sont des colonnes de la table jobs, pas des tables à part
            job.OwnsOne(j => j.Request, request =>
            {
                request.Property(r => r.Urgency).HasConversion<string>().HasMaxLength(10);
                request.Property(r => r.Reference).HasMaxLength(100);
                request.OwnsOne(r => r.Pickup);
                request.OwnsOne(r => r.Dropoff);
                request.Navigation(r => r.Pickup).IsRequired();
                request.Navigation(r => r.Dropoff).IsRequired();
            });
            job.Navigation(j => j.Request).IsRequired();
        });

        modelBuilder.Entity<PendingJobEvent>(jobEvent =>
        {
            jobEvent.ToTable("pending_events");
            jobEvent.HasKey(e => e.Sequence);
            jobEvent.Property(e => e.Sequence).ValueGeneratedOnAdd();
        });
    }
}
