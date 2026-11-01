namespace Polyveroo.JCDecauxProxyService.JCDecaux;

public class JCDecauxOptions
{
    public const string Section = "JCDecaux";

    public string BaseUrl { get; set; } = "https://api.jcdecaux.com/vls/";

    // via dotnet user-secrets, jamais commitée
    public string ApiKey { get; set; } = "";

    public TimeSpan ContractsTtl { get; set; } = TimeSpan.FromHours(24);

    public TimeSpan StationsTtl { get; set; } = TimeSpan.FromSeconds(60);
}
