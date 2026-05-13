namespace ServerAgent.Models;

public class WindowsServiceMetrics
{
    public List<WindowsServiceInfo> Services { get; set; } = [];

    public int RunningCount  { get; set; }
    public int StoppedCount  { get; set; }
    public int DisabledCount { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
