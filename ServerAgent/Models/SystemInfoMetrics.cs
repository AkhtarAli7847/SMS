namespace ServerAgent.Models;

public class SystemInfoMetrics
{
    public string Hostname { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public string OsPlatform { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public string Timezone { get; set; } = string.Empty;

    /// <summary>How long the OS has been running.</summary>
    public TimeSpan Uptime { get; set; }

    public DateTime LastRebootTime { get; set; }

    /// <summary>All non-loopback IPv4 and IPv6 addresses on this host.</summary>
    public List<string> IpAddresses { get; set; } = [];

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
