namespace Polyveroo.SharedLibrary.Models;

public class Step
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public Position Position { get; set; } = new();
}
