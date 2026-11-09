using System.Text.Json;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.JobService;

public sealed class JobState
{
    public List<DeliveryJob> Jobs { get; set; } = [];
    public List<PendingJobEvent> PendingEvents { get; set; } = [];
}

public sealed class PendingJobEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Payload { get; set; } = "";
}

public interface IJobStore
{
    JobState Load();
    void Save(JobState state);
}

public sealed class FileJobStore(string path) : IJobStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public JobState Load() => File.Exists(path)
        ? JsonSerializer.Deserialize<JobState>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Le fichier des missions est vide.")
        : new JobState();

    public void Save(JobState state)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
