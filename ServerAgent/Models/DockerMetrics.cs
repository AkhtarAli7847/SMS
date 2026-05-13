namespace ServerAgent.Models;

public class DockerMetrics
{
    /// <summary>False when Docker daemon is not reachable or not installed.</summary>
    public bool IsDockerAvailable { get; set; }

    public string? DockerVersion { get; set; }

    public List<DockerContainerInfo> Containers { get; set; } = [];

    public int TotalContainers   { get; set; }
    public int RunningContainers { get; set; }
    public int PausedContainers  { get; set; }
    public int StoppedContainers { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
