namespace ServerAgent.Models;

public class EndpointMetrics
{
    public List<EndpointCheckInfo> Checks { get; set; } = [];

    public int UpCount      { get; set; }
    public int DownCount    { get; set; }
    public int TotalChecked { get; set; }

    /// <summary>Average response time across all "Up" endpoints, in ms.</summary>
    public double AverageResponseTimeMs { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
