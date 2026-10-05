namespace Polyveroo.SharedLibrary.Models;

public class Position
{
    private Guid id;
    private string name;
    private string latitude;
    private string longitude;

    public Position(string name, string latitude, string longitude)
    {
        this.id = Guid.NewGuid();
        this.name = name;
        this.latitude = latitude;
        this.longitude = longitude;
    }
    
    public Guid Id { get => id; set => id = value; }
    public string Name { get => name; set => name = value; }
    public string Latitude { get => latitude; set => latitude = value; }
    public string Longitude { get => longitude; set => longitude = value; }
}