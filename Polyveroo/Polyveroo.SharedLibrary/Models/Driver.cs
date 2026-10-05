using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class Driver
{
    private Guid id;
    private string name;
    private DriverStatus status;
    private Position position;

    public Driver(string name, Position position)
    {
        this.id = Guid.NewGuid();
        this.name = name;
        this.status = DriverStatus.AVAILABLE; // est ce que le driver à sa création est available?
        this.position = position;
    }
    
    public Guid Id { get => id; set => id = value; }
    public string Name { get => name; set => name = value; }
    public DriverStatus Status { get => status; set => status = value; }
    public Position Position { get => position; set => position = value; }
}