namespace ServerAgent.Models;

public class DiskDriveMetrics
{
    /// <summary>Drive letter (Windows: "C:\") or mount point (Linux: "/", "/home").</summary>
    public string Name { get; set; } = string.Empty;

    public string DriveType { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;

    public double TotalGB { get; set; }
    public double UsedGB { get; set; }
    public double FreeGB { get; set; }
    public double UsagePercent { get; set; }

    /// <summary>Sequential read throughput in MB/s over the sample interval.</summary>
    public double ReadSpeedMBps { get; set; }

    /// <summary>Sequential write throughput in MB/s over the sample interval.</summary>
    public double WriteSpeedMBps { get; set; }

    public long ReadIOPS { get; set; }
    public long WriteIOPS { get; set; }

    /// <summary>Average number of I/O requests waiting in the queue.</summary>
    public double QueueLength { get; set; }

    /// <summary>"OK", "Warning", "Failed", or "Unknown".</summary>
    public string SmartStatus { get; set; } = "Unknown";
}
