namespace ServerAgent.Models;

public class ScheduledTaskMetrics
{
    public List<ScheduledTaskInfo> Tasks { get; set; } = [];

    public int ReadyCount    { get; set; }
    public int RunningCount  { get; set; }
    public int DisabledCount { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
