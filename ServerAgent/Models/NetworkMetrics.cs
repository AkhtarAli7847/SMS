namespace ServerAgent.Models;

public class NetworkMetrics
{
    public List<NetworkAdapterMetrics> Adapters { get; set; } = [];

    public double TotalUploadSpeedMbps { get; set; }
    public double TotalDownloadSpeedMbps { get; set; }
    public long TotalBytesSent { get; set; }
    public long TotalBytesReceived { get; set; }

    /// <summary>Packet loss percentage across all configured ping targets. Null if ping failed.</summary>
    public double? PacketLossPercent { get; set; }

    /// <summary>Average round-trip latency in milliseconds. Null if ping failed.</summary>
    public double? LatencyMs { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
