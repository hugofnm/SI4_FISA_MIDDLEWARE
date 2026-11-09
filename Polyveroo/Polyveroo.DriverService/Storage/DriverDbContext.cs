using Microsoft.EntityFrameworkCore;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.DriverService.Storage;

public class DriverDbContext : DbContext
{
    public DriverDbContext(DbContextOptions<DriverDbContext> options) : base(options)
    {
    }

    public DbSet<Driver> Drivers => Set<Driver>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Driver>(driver =>
        {
            driver.ToTable("drivers");
            driver.HasKey(d => d.Id);
            driver.Property(d => d.Name).HasMaxLength(200);
            driver.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            driver.HasIndex(d => d.Status);
            // la position est dans la table drivers (Position_Latitude, Position_Longitude, Position_Name)
            driver.OwnsOne(d => d.Position);
            driver.Navigation(d => d.Position).IsRequired();
        });
    }
}
