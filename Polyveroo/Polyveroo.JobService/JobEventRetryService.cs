namespace Polyveroo.JobService;

public sealed class JobEventRetryService(JobService jobs, ILogger<JobEventRetryService> logger) : BackgroundService
{
    // boucle lancée au démarrage de JobService : toutes les 5 s, republie les événements ActiveMQ qui n'ont pas pu partir
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { jobs.FlushPendingEvents(); }
            catch (Exception exception)
            {
                logger.LogError(exception, "Impossible de sauvegarder l'état des événements ; nouvelle tentative dans cinq secondes");
            }
        }
    }
}
