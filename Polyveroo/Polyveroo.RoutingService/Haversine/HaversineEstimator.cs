using Polyveroo.RoutingService.OpenRouteService;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.RoutingService.Haversine;

// version simple sans API : vol d'oiseau * un coef de détour, à vitesse moyenne
public class HaversineEstimator
{
    private const double DetourFactor = 1.3;
    private const double WalkSpeed = 5 / 3.6;
    private const double BikeSpeed = 15 / 3.6;

    public OrsSummary Walk(Position from, Position to)
    {
        return Estimate(from, to, WalkSpeed);
    }

    public OrsSummary Bike(Position from, Position to)
    {
        return Estimate(from, to, BikeSpeed);
    }

    // plus proche voisin : on va toujours au point le plus proche parmi les pickups pas encore faits
    // et les dropoffs des colis qu'on a déjà
    public OrsTour Tour(Position start, List<DeliveryJob> jobs)
    {
        var tour = new OrsTour();
        var pickedUp = new bool[jobs.Count];
        var delivered = new bool[jobs.Count];
        var current = start;

        // un colis déjà récupéré (PICKED_UP) n'a plus que son dropoff
        int stops = 0;
        for (int i = 0; i < jobs.Count; i++)
        {
            pickedUp[i] = jobs[i].Status == JobStatus.PICKED_UP;
            stops += pickedUp[i] ? 1 : 2;
        }

        for (int n = 0; n < stops; n++)
        {
            int bestJob = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < jobs.Count; i++)
            {
                if (delivered[i])
                    continue;
                var next = pickedUp[i] ? jobs[i].Request.Dropoff : jobs[i].Request.Pickup;
                var distance = current.DistanceTo(next);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestJob = i;
                }
            }

            Position target;
            if (pickedUp[bestJob])
            {
                target = jobs[bestJob].Request.Dropoff;
                delivered[bestJob] = true;
                tour.Steps.Add(new OrsTourStep { Type = "delivery", Id = bestJob });
            }
            else
            {
                target = jobs[bestJob].Request.Pickup;
                pickedUp[bestJob] = true;
                tour.Steps.Add(new OrsTourStep { Type = "pickup", Id = bestJob });
            }

            var leg = Walk(current, target);
            tour.Distance += leg.Distance;
            tour.Duration += leg.Duration;
            current = target;
        }
        return tour;
    }

    private static OrsSummary Estimate(Position from, Position to, double speed)
    {
        var distance = from.DistanceTo(to) * DetourFactor;
        return new OrsSummary { Distance = Math.Round(distance, 1), Duration = Math.Round(distance / speed) };
    }
}
