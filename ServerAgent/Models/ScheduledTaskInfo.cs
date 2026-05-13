namespace ServerAgent.Models;

public class ScheduledTaskInfo
{
    /// <summary>Task name without folder path (e.g. "BackupDatabase").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Full task path including folder (e.g. "\MyApp\BackupDatabase").</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Ready | Running | Disabled | Queued | Unknown</summary>
    public string Status { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    /// <summary>UTC time of the last run. Null if never run or unavailable.</summary>
    public DateTime? LastRunTime { get; set; }

    /// <summary>UTC time of the next scheduled run. Null if disabled or unavailable.</summary>
    public DateTime? NextRunTime { get; set; }

    /// <summary>Exit code of the last run (0 = success). Null if never run.</summary>
    public int? LastRunResult { get; set; }
}
