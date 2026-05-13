namespace ServerAgent.Configuration;

public class AgentSettings
{
    public const string SectionName = "AgentSettings";

    /// <summary>Unique identifier for this agent instance. Auto-generated from hostname if empty.</summary>
    public string AgentId { get; set; } = string.Empty;

    /// <summary>How often to collect and send metrics, in seconds.</summary>
    public int CollectionIntervalSeconds { get; set; } = 30;

    public ApiSettings ApiSettings { get; set; } = new();
    public MetricsSettings MetricsSettings { get; set; } = new();
    public Phase2Settings Phase2Settings { get; set; } = new();
    public Phase3Settings Phase3Settings { get; set; } = new();
}

public class ApiSettings
{
    /// <summary>Base URL of the metrics receiver API (e.g. https://my-dashboard.com).</summary>
    public string BaseUrl { get; set; } = "http://localhost:5000";

    /// <summary>Endpoint path to POST metrics to.</summary>
    public string MetricsEndpoint { get; set; } = "/api/metrics";

    /// <summary>Optional API key sent as X-Api-Key header.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;
    public int RetryCount { get; set; } = 3;
}

public class MetricsSettings
{
    public bool EnableCpu { get; set; } = true;
    public bool EnableMemory { get; set; } = true;
    public bool EnableDisk { get; set; } = true;
    public bool EnableNetwork { get; set; } = true;
    public bool EnableSystem { get; set; } = true;

    /// <summary>Hosts to ping for latency / packet-loss measurement.</summary>
    public List<string> PingTargets { get; set; } = ["8.8.8.8", "1.1.1.1"];

    /// <summary>Milliseconds to wait between two samples when computing rates (CPU %, network speed, disk I/O).</summary>
    public int SampleIntervalMs { get; set; } = 1000;
}

public class Phase2Settings
{
    public bool EnableProcessMonitoring { get; set; } = true;
    public bool EnableWindowsServices   { get; set; } = true;
    public bool EnableIisAppPools       { get; set; } = true;
    public bool EnableScheduledTasks    { get; set; } = true;

    /// <summary>How many processes to include in each top-N ranking list.</summary>
    public int TopProcessCount { get; set; } = 10;

    /// <summary>
    /// Process names (without .exe) that are always reported regardless of ranking.
    /// e.g. ["nginx", "w3wp", "sqlservr", "node"]
    /// </summary>
    public List<string> TrackedProcesses { get; set; } = [];

    /// <summary>
    /// Windows service names to report. If empty, all services are returned.
    /// e.g. ["W3SVC", "MSSQLSERVER", "wuauserv"]
    /// </summary>
    public List<string> TrackedServices { get; set; } = [];

    /// <summary>
    /// Scheduled task folder paths to enumerate. Use "\\" for root (all tasks).
    /// e.g. ["\\", "\\MyApp\\"]
    /// </summary>
    public List<string> ScheduledTaskPaths { get; set; } = ["\\"];
}

// ── Phase 3 ──────────────────────────────────────────────────────────────────

public class Phase3Settings
{
    public bool EnableEventLogs          { get; set; } = true;
    public bool EnableNetworkConnections { get; set; } = true;
    public bool EnableUserSessions       { get; set; } = true;
    public bool EnableDocker             { get; set; } = false;  // off by default; requires Docker
    public bool EnableSslMonitoring      { get; set; } = true;
    public bool EnableEndpointMonitoring { get; set; } = true;

    public EventLogSettings        EventLog           { get; set; } = new();
    public NetworkConnectionSettings NetworkConnections { get; set; } = new();
    public DockerSettings          Docker             { get; set; } = new();

    /// <summary>HTTPS URLs whose TLS certificates should be monitored for expiry.</summary>
    public List<SslEndpointConfig> SslEndpoints { get; set; } = [];

    /// <summary>HTTP/HTTPS endpoints to probe for uptime and response time.</summary>
    public List<EndpointConfig> MonitoredEndpoints { get; set; } = [];
}

public class EventLogSettings
{
    /// <summary>How far back to look for events.</summary>
    public int LookbackHours { get; set; } = 24;

    /// <summary>Maximum number of entries returned per severity level.</summary>
    public int MaxEntriesPerLevel { get; set; } = 20;

    /// <summary>Windows Event Log names to read. Security log requires elevation.</summary>
    public List<string> Logs { get; set; } = ["Application", "System", "Security"];
}

public class NetworkConnectionSettings
{
    public bool IncludeEstablished { get; set; } = true;
    public bool IncludeListening   { get; set; } = true;

    /// <summary>Cap on the number of established connections returned.</summary>
    public int MaxConnections { get; set; } = 200;
}

public class DockerSettings
{
    /// <summary>Unix domain socket path (Linux/macOS).</summary>
    public string UnixSocketPath { get; set; } = "/var/run/docker.sock";

    /// <summary>Named pipe name (Windows).</summary>
    public string WindowsPipeName { get; set; } = "docker_engine";

    /// <summary>When true, stopped/exited containers are also reported.</summary>
    public bool IncludeStoppedContainers { get; set; } = false;
}

public class SslEndpointConfig
{
    /// <summary>Full HTTPS URL, e.g. "https://example.com".</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Report the cert as expiring-soon when fewer than this many days remain.</summary>
    public int WarnDaysBeforeExpiry { get; set; } = 30;

    public int TimeoutSeconds { get; set; } = 10;
}

public class EndpointConfig
{
    /// <summary>Friendly label shown on the dashboard.</summary>
    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    /// <summary>HTTP method to use. Defaults to GET.</summary>
    public string Method { get; set; } = "GET";

    /// <summary>HTTP status code that means "up". Defaults to 200.</summary>
    public int ExpectedStatusCode { get; set; } = 200;

    public int TimeoutSeconds { get; set; } = 10;
}
