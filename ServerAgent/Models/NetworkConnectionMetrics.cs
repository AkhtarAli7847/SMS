namespace ServerAgent.Models;

public class NetworkConnectionMetrics
{
    /// <summary>Active established TCP connections (capped by MaxConnections config).</summary>
    public List<NetworkConnectionInfo> Established { get; set; } = [];

    /// <summary>All TCP and UDP listening endpoints (open ports).</summary>
    public List<NetworkConnectionInfo> Listeners { get; set; } = [];

    public int TotalEstablished { get; set; }
    public int TotalListeners   { get; set; }
    public int TotalUdpListeners { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
