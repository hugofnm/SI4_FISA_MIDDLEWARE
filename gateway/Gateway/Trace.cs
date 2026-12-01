using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace Gateway;

// une ligne "TRACE" par appel d'API : page du front -> passerelle -> services appelés
// lue par ./gateway/launch.sh logs --trace
public static class Trace
{
    public const string Marqueur = "TRACE";

    private static readonly AsyncLocal<List<string>?> Appels = new();

    // note un appel à un service (COO, PS7) dans la trace de la requête en cours. Appelée par Ps7Client, CooClient (TraceCoo) et le relais YARP
    public static void Ajouter(string service, string detail)
    {
        var appels = Appels.Value;
        if (appels is null)
            return;
        lock (appels)
            appels.Add($"{service} ({detail})");
    }

    // mesure chaque requête /api, /auth et chaque retour de Keycloak, puis écrit sa ligne TRACE. Branchée en premier dans Program.cs
    public static IApplicationBuilder UseTrace(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var chemin = context.Request.Path;
        if (!(chemin.StartsWithSegments("/api") || chemin.StartsWithSegments("/auth")
              || chemin.StartsWithSegments("/signin-oidc") || chemin.StartsWithSegments("/signout-callback-oidc")))
        {
            await next(context);
            return;
        }

        var appels = new List<string>();
        Appels.Value = appels;
        var chrono = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            chrono.Stop();
            Appels.Value = null;
            Ecrire(context, appels, chrono.ElapsedMilliseconds);
        }
    });

    // écrit la ligne TRACE : d'où vient la requête, quels services ont été appelés, statut et durée. Appelée à la fin de UseTrace
    private static void Ecrire(HttpContext context, List<string> appels, long millisecondes)
    {
        var requete = context.Request;
        var keycloak = context.RequestServices.GetRequiredService<IOptions<GatewayOptions>>().Value.Oidc.Authority;
        var location = context.Response.Headers.Location.ToString();
        if (requete.Path.StartsWithSegments("/signin-oidc"))
            appels.Add("keycloak (code -> jetons)");
        else if (keycloak.Length > 0 && location.StartsWith(new Uri(keycloak).GetLeftPart(UriPartial.Authority)))
            appels.Add("keycloak (redirection)");

        var origine = requete.Path.StartsWithSegments("/api/service")
            ? "coo (service)"
            : Uri.TryCreate(requete.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
                ? $"front ({referer.AbsolutePath})"
                : "navigateur";
        // ps7 (JobService.GetDriverJobs) ×3 plutôt que 3 fois la même chose
        var groupes = appels.GroupBy(appel => appel).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key);
        var suite = appels.Count > 0 ? string.Join(", ", groupes) : "passerelle seule";

        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Trace").LogInformation(
            "{Marqueur} {Origine} -> passerelle ({Methode} {Chemin}) -> {Suite} => {Statut} {Duree} ms",
            Marqueur, origine, requete.Method, requete.Path + requete.QueryString, suite, context.Response.StatusCode, millisecondes);
    }
}

// pour voir les appels HTTP de CooClient dans la trace
public sealed class TraceCoo : DelegatingHandler
{
    // note chaque requête HTTP de CooClient dans la trace avant de l'envoyer. Branché sur le HttpClient de CooClient dans Program.cs
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Trace.Ajouter("coo", $"{request.Method} {request.RequestUri?.PathAndQuery}");
        return base.SendAsync(request, cancellationToken);
    }
}
