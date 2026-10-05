namespace Polyveroo.SharedLibrary.Models;

public class Route
{
    private Guid id;
    private List<Step> steps;
    private double distance;
    private TimeSpan duration;

    public Route()
    {
        this.id = Guid.NewGuid();
        this.steps = new List<Step>();
        this.distance = 0.0;
        this.duration = TimeSpan.Zero;
    }

    public void AddStep(Step step)
    {
        steps.Add(step);
    }
    
    public void RemoveStep(Step step)
    {
        steps.Remove(step);
    }
    
    // à ajouter : calculate duration ...
}