namespace ServerAgent.Models;

public class IisAppPoolMetrics
{
    public bool IisInstalled { get; set; }
    public List<IisAppPoolInfo> AppPools { get; set; } = [];

    public int StartedCount { get; set; }
    public int StoppedCount { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
