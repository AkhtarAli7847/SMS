namespace ServerAgent.Models;

/// <summary>Root object POSTed to the metrics API on each collection cycle.</summary>
public class ServerMetricsPayload
{
    /// <summary>Unique identifier for this agent instance (configured or derived from hostname).</summary>
    public string AgentId { get; set; } = string.Empty;

    public string Hostname { get; set; } = string.Empty;

    /// <summary>UTC timestamp when the collection cycle started.</summary>
    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;

    // ── Phase 1 ───────────────────────────────────────────────────────────────
    public CpuMetrics? Cpu { get; set; }
    public MemoryMetrics? Memory { get; set; }
    public DiskMetrics? Disk { get; set; }
    public NetworkMetrics? Network { get; set; }
    public SystemInfoMetrics? System { get; set; }

    // ── Phase 2 ───────────────────────────────────────────────────────────────
    public ProcessMetrics? Processes { get; set; }
    public WindowsServiceMetrics? WindowsServices { get; set; }
    public IisAppPoolMetrics? IisAppPools { get; set; }
    public ScheduledTaskMetrics? ScheduledTasks { get; set; }

    // ── Phase 3 ───────────────────────────────────────────────────────────────
    public EventLogMetrics? EventLogs { get; set; }
    public NetworkConnectionMetrics? NetworkConnections { get; set; }
    public UserSessionMetrics? UserSessions { get; set; }
    public DockerMetrics? Docker { get; set; }
    public SslCertificateMetrics? SslCertificates { get; set; }
    public EndpointMetrics? Endpoints { get; set; }
}
