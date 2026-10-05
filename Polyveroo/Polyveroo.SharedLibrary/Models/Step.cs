namespace Polyveroo.SharedLibrary.Models;

public class Step
{
    private Guid id;
    private string name;
    private Position position;
    
    public Step(string name, Position position)
    {
        this.id = Guid.NewGuid();
        this.name = name;
        this.position = position;
    }
    
    public Guid Id { get => id; }
    public string Name { get => name; set => name = value; }
    public Position Position { get => position; } // peut on modifier la position d'un step ?
}