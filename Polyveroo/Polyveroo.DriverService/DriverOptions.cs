namespace Polyveroo.DriverService;

public class DriverOptions
{
    public const string Section = "Drivers";

    public double SearchRadiusMeters { get; set; } = 10_000;
}
