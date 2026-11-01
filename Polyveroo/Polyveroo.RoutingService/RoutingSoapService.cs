using CoreWCF;
using Polyveroo.RoutingService.OpenRouteService;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.RoutingService;

public class RoutingSoapService(OrsClient ors, ILogger<RoutingSoapService> logger) : IRoutingSoapService
{
    public async Task<Route> ComputeFastestRouteAsync(Position from, Position to)
    {
        ThrowIfInvalid([.. Check(from, nameof(from)), .. Check(to, nameof(to))]);

        var summary = await CallOrs(() => ors.GetDirectionsAsync([from, to]));
        logger.LogInformation("Itinéraire {From} -> {To} : {Distance} m", from, to, summary.Distance);

        return new Route
        {
            Steps = [NewStep("Départ", from), NewStep("Arrivée", to)],
            Distance = summary.Distance,
            Duration = TimeSpan.FromSeconds(summary.Duration)
        };
    }

    public async Task<Route> ComputeGroupedRouteAsync(Position start, List<DeliveryJob> jobs)
    {
        jobs ??= [];
        var errors = Check(start, nameof(start));
        for (var i = 0; i < jobs.Count; i++)
        {
            if (jobs[i]?.Request is null)
            {
                errors.Add($"jobs[{i}].Request est obligatoire.");
                continue;
            }
            errors.AddRange(Check(jobs[i].Request.Pickup, $"jobs[{i}].Pickup"));
            errors.AddRange(Check(jobs[i].Request.Dropoff, $"jobs[{i}].Dropoff"));
        }
        ThrowIfInvalid(errors);

        var route = new Route { Steps = [NewStep("Départ", start)] };
        if (jobs.Count == 0)
            return route;

        // pas de point d'arrivée, la tournée s'arrête au dernier dropoff
        // l'urgence est pas prise en compte dans l'ordre, la priority de vroom sert que quand tout peut pas être assigné
        var optimized = await CallOrs(() => ors.OptimizeAsync(start, jobs));
        foreach (var step in optimized.Steps)
        {
            if (step.Type == "pickup")
                route.Steps.Add(NewStep($"Pickup job {jobs[step.Id].Id}", jobs[step.Id].Request.Pickup));
            else if (step.Type == "delivery")
                route.Steps.Add(NewStep($"Dropoff job {jobs[step.Id].Id}", jobs[step.Id].Request.Dropoff));
        }
        route.Distance = optimized.Distance;
        route.Duration = TimeSpan.FromSeconds(optimized.Duration);
        logger.LogInformation("Tournée de {Count} jobs depuis {Start} : {Distance} m", jobs.Count, start, route.Distance);

        return route;
    }

    private async Task<T> CallOrs<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (OrsException e)
        {
            logger.LogWarning(e, "Erreur ORS");
            throw new FaultException($"OpenRouteService : {e.Message}");
        }
    }

    private static List<string> Check(Position? position, string field)
        => position?.Validate(field) ?? [$"{field} est obligatoire."];

    private static void ThrowIfInvalid(List<string> errors)
    {
        if (errors.Count > 0)
            throw new FaultException(string.Join(" ", errors));
    }

    private static Step NewStep(string name, Position position) => new() { Name = name, Position = position };
}
