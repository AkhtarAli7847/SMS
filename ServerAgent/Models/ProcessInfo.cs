namespace ServerAgent.Models;

public class ProcessInfo
{
    public int Pid { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>CPU utilisation as a % of total system capacity (all cores combined = 100%).</summary>
    public double CpuPercent { get; set; }

    /// <summary>Physical memory currently in use (Working Set) in MB.</summary>
    public double MemoryWorkingSetMB { get; set; }

    /// <summary>Private bytes committed by this process in MB.</summary>
    public double MemoryPrivateMB { get; set; }

    public int ThreadCount { get; set; }

    /// <summary>Handle count (Windows only; null on Linux).</summary>
    public int? HandleCount { get; set; }

    /// <summary>"Running", "Sleeping", "Stopped", etc.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>UTC time the process was created. Null when access is denied.</summary>
    public DateTime? StartTime { get; set; }
}
