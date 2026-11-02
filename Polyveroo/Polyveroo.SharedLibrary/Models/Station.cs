namespace Polyveroo.SharedLibrary.Models;

// à voir sur l'api jdecaux ce quon recoit
public class Station
{
    public int Number { get; set; }
    public string City { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public Position Position { get; set; } = new();
    public bool IsOpen { get; set; }
    public int AvailableBikes { get; set; }
    public int AvailableBikeStands { get; set; }
}
