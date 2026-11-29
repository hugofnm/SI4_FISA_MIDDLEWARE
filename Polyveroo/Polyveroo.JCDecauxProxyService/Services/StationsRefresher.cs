using Microsoft.Extensions.Options;
using Polyveroo.JCDecauxProxyService.JCDecaux;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JCDecauxProxyService.Services;

// les stations du contrat configuré (Lyon), rechargées en tâche de fond : l'API JCDecaux met parfois une minute
// à répondre, comme ça un calcul de trajet ne l'attend jamais et prend la dernière liste reçue
public class StationsRefresher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly JCDecauxOptions _options;
    private readonly ILogger<StationsRefresher> _logger;

    public StationsRefresher(IServiceScopeFactory scopes, IOptions<JCDecauxOptions> options, ILogger<StationsRefresher> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    // null tant que le premier chargement n'a pas réussi
    public List<Station>? Stations { get; private set; }

    // boucle lancée au démarrage du proxy : recharge les stations régulièrement, garde l'ancienne liste en cas d'erreur
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var client = scope.ServiceProvider.GetRequiredService<JCDecauxClient>();
                Stations = (await Task.Run(() => client.GetStations(_options.Contract), stoppingToken)).Select(JCDecauxProxyService.ToStation).ToList();
                _logger.LogInformation("{Count} stations JCDecaux chargées", Stations.Count);
            }
            catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // on garde l'ancienne liste, les vélos dispo sont juste un peu moins à jour
                _logger.LogWarning("Stations JCDecaux pas rechargées ({Message}), on garde la liste d'avant", e.Message);
            }
            await Task.Delay(_options.StationsTtl, stoppingToken);
        }
    }
}
