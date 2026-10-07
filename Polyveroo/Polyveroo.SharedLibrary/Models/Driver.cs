using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class Driver
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DriverStatus Status { get; set; } = DriverStatus.AVAILABLE; // est ce que le driver à sa création est available?
    public Position Position { get; set; } = new();
}
