namespace Polyveroo.JCDecauxProxyService.JCDecaux;

// section "JCDecaux" de appsettings.json
public class JCDecauxOptions
{
    public const string Section = "JCDecaux";

    public string BaseUrl { get; set; } = "https://api.jcdecaux.com/vls/";

    // clé perso sur https://developer.jcdecaux.com, à ne pas commit -> dotnet user-secrets
    public string ApiKey { get; set; } = "";

    // les contrats (villes couvertes) ne changent quasiment jamais
    public TimeSpan ContractsTtl { get; set; } = TimeSpan.FromHours(24);

    // vélos / places dispo changent en continu, JCDecaux rafraîchit ses données environ toutes les minutes
    public TimeSpan StationsTtl { get; set; } = TimeSpan.FromSeconds(60);
}
