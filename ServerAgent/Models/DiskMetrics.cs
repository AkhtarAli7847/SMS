namespace ServerAgent.Models;

public class DiskMetrics
{
    public List<DiskDriveMetrics> Drives { get; set; } = [];
    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
