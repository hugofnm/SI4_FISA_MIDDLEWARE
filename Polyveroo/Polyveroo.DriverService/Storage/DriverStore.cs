using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.DriverService.Storage;

public class DriverStore
{
    private readonly Dictionary<Guid, Driver> _drivers = new();
    private readonly Lock _lock = new();

    public Driver Add(Driver driver)
    {
        lock (_lock)
        {
            _drivers.Add(driver.Id, Copy(driver));
            return Copy(driver);
        }
    }

    public Driver? Get(Guid id)
    {
        lock (_lock)
            return _drivers.TryGetValue(id, out var driver) ? Copy(driver) : null;
    }

    public List<Driver> GetAll()
    {
        lock (_lock)
            return _drivers.Values.Select(Copy).ToList();
    }

    public Driver? Update(Guid id, Action<Driver> change)
    {
        lock (_lock)
        {
            if (!_drivers.TryGetValue(id, out var driver))
                return null;

            change(driver);
            return Copy(driver);
        }
    }

    public bool Remove(Guid id, Action<Driver> guard)
    {
        lock (_lock)
        {
            if (!_drivers.TryGetValue(id, out var driver))
                return false;

            guard(driver);
            return _drivers.Remove(id);
        }
    }

    private static Driver Copy(Driver d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Status = d.Status,
        Position = new Position(d.Position.Latitude, d.Position.Longitude, d.Position.Name)
    };
}
