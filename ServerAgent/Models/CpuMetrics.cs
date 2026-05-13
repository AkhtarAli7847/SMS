namespace ServerAgent.Models;

public class CpuMetrics
{
    public string Model { get; set; } = string.Empty;
    public int PhysicalCores { get; set; }
    public int LogicalCores { get; set; }
    public double MaxClockSpeedMhz { get; set; }

    /// <summary>Overall CPU utilisation across all cores (0–100).</summary>
    public double TotalUsagePercent { get; set; }

    /// <summary>Per-logical-core utilisation (0–100 each).</summary>
    public List<double> PerCoreUsagePercent { get; set; } = [];

    /// <summary>CPU package temperature in °C. Null if unavailable.</summary>
    public double? TemperatureCelsius { get; set; }

    public int ProcessCount { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
