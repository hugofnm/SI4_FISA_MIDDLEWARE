namespace Polyveroo.RoutingService.JCDecauxProxy;

public class JCDecauxProxyOptions
{
    public const string Section = "JCDecauxProxy";

    public string Url { get; set; } = "http://localhost:5034/JCDecauxProxyService.svc";

    // JCDecaux lent ou en panne : on n'attend pas plus, l'itinéraire se fait à pied
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(4);

    // après un échec on ne le rappelle pas pendant ce temps (comme ORS), sinon chaque devis attendrait le timeout
    public TimeSpan PauseAfterError { get; set; } = TimeSpan.FromMinutes(1);
}
