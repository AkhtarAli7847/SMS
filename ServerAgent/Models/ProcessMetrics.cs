namespace ServerAgent.Models;

public class ProcessMetrics
{
    /// <summary>Top N processes ranked by CPU utilisation (descending).</summary>
    public List<ProcessInfo> TopByCpu { get; set; } = [];

    /// <summary>Top N processes ranked by Working Set memory (descending).</summary>
    public List<ProcessInfo> TopByMemory { get; set; } = [];

    /// <summary>
    /// User-defined processes that are always reported regardless of rank.
    /// Empty entry means the process was not found running.
    /// </summary>
    public List<ProcessInfo> TrackedProcesses { get; set; } = [];

    /// <summary>Snapshot of processes that were not found from TrackedProcesses list.</summary>
    public List<string> MissingTrackedProcesses { get; set; } = [];

    public int TotalProcessCount { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
