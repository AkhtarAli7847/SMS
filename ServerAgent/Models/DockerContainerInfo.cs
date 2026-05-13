namespace ServerAgent.Models;

public class DockerContainerInfo
{
    /// <summary>Short container ID (first 12 chars).</summary>
    public string Id { get; set; } = string.Empty;

    public string Name  { get; set; } = string.Empty;
    public string Image { get; set; } = string.Empty;

    /// <summary>Machine-readable state: "running" | "paused" | "exited" | "created" | "dead"</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Human-readable status: "Up 2 hours" | "Exited (0) 5 minutes ago"</summary>
    public string Status { get; set; } = string.Empty;

    // Resource usage (populated only when State == "running")
    public double CpuPercent      { get; set; }
    public double MemoryUsedMB    { get; set; }
    public double MemoryLimitMB   { get; set; }
    public double MemoryPercent   { get; set; }
    public double NetworkInMB     { get; set; }
    public double NetworkOutMB    { get; set; }
    public double BlockReadMB     { get; set; }
    public double BlockWriteMB    { get; set; }

    /// <summary>Published port mappings, e.g. ["0.0.0.0:80->80/tcp", "443/tcp"].</summary>
    public List<string> Ports { get; set; } = [];

    public DateTime? StartedAt { get; set; }
}
