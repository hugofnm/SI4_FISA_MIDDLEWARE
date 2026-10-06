namespace Polyveroo.SharedLibrary.Models;

public class Position
{
    // en double et pas en string comme sur le diagramme, sinon faut parser à chaque calcul de distance
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Name { get; set; }

    public Position() { }

    public Position(double latitude, double longitude, string? name = null)
    {
        Latitude = latitude;
        Longitude = longitude;
        Name = name;
    }

    public List<string> Validate(string field = nameof(Position))
    {
        var errors = new List<string>();

        if (Latitude is not (>= -90 and <= 90))
            errors.Add($"{field}.Latitude doit être comprise entre -90 et 90.");
        if (Longitude is not (>= -180 and <= 180))
            errors.Add($"{field}.Longitude doit être comprise entre -180 et 180.");
        // (0, 0) c'est la valeur par défaut donc ça veut dire que la position a pas été remplie
        if (Latitude == 0 && Longitude == 0)
            errors.Add($"{field} n'est pas renseignée.");

        return errors;
    }

    public override string ToString() => FormattableString.Invariant($"({Latitude}, {Longitude})");
}
