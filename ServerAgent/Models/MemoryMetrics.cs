namespace ServerAgent.Models;

public class MemoryMetrics
{
    public double TotalGB { get; set; }
    public double UsedGB { get; set; }
    public double FreeGB { get; set; }

    /// <summary>RAM utilisation as a percentage (0–100).</summary>
    public double UsagePercent { get; set; }

    // Page file (Windows) / virtual memory
    public double PageFileTotalGB { get; set; }
    public double PageFileUsedGB { get; set; }

    // Swap (Linux)
    public double? SwapTotalGB { get; set; }
    public double? SwapUsedGB { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
