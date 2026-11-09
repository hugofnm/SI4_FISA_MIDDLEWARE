using Microsoft.EntityFrameworkCore;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.DriverService.Storage;

// avant c'était un dictionnaire en mémoire, maintenant la table drivers de PostgreSQL.
// mêmes méthodes qu'avant, DriverService n'a pas changé
public class DriverStore
{
    private readonly IDbContextFactory<DriverDbContext> _dbFactory;

    public DriverStore(IDbContextFactory<DriverDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public Driver Add(Driver driver)
    {
        using var db = _dbFactory.CreateDbContext();
        db.Drivers.Add(driver);
        db.SaveChanges();
        return driver;
    }

    public Driver? Get(Guid id)
    {
        using var db = _dbFactory.CreateDbContext();
        return db.Drivers.AsNoTracking().FirstOrDefault(d => d.Id == id);
    }

    public List<Driver> GetAll()
    {
        using var db = _dbFactory.CreateDbContext();
        return db.Drivers.AsNoTracking().OrderBy(d => d.Name).ToList();
    }

    public Driver? Update(Guid id, Action<Driver> change)
    {
        using var db = _dbFactory.CreateDbContext();
        var driver = db.Drivers.FirstOrDefault(d => d.Id == id);
        if (driver == null)
            return null;

        change(driver);
        db.SaveChanges();
        return driver;
    }

    public bool Remove(Guid id, Action<Driver> guard)
    {
        using var db = _dbFactory.CreateDbContext();
        var driver = db.Drivers.FirstOrDefault(d => d.Id == id);
        if (driver == null)
            return false;

        guard(driver);
        db.Drivers.Remove(driver);
        db.SaveChanges();
        return true;
    }
}
