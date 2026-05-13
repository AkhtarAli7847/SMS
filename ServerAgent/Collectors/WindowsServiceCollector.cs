using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects Windows Service status via WMI (Win32_Service).
/// Returns an empty result on Linux/macOS with a single log message.
///
/// TrackedServices behaviour:
///   • If the list is empty  → all services are returned.
///   • If the list has items → only those service names are returned
///     (matched case-insensitively on the service Name, not DisplayName).
/// </summary>
public class WindowsServiceCollector : IMetricsCollector<WindowsServiceMetrics>
{
    private readonly ILogger<WindowsServiceCollector> _logger;
    private readonly Phase2Settings _settings;

    public WindowsServiceCollector(ILogger<WindowsServiceCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase2Settings;
    }

    // -------------------------------------------------------------------------

    public Task<WindowsServiceMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new WindowsServiceMetrics { CollectedAt = DateTime.UtcNow };

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _logger.LogDebug("WindowsServiceCollector: not running on Windows — skipping");
            return Task.FromResult(metrics);
        }

        CollectWindows(metrics);
        return Task.FromResult(metrics);
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(WindowsServiceMetrics metrics)
    {
        try
        {
#pragma warning disable CA1416
            // Build optional WHERE clause for tracked services
            string whereClause = BuildWhereClause();
            string query = $"SELECT Name, DisplayName, State, StartMode, PathName, Description FROM Win32_Service{whereClause}";

            using var searcher = new System.Management.ManagementObjectSearcher(query);

            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                var svc = new WindowsServiceInfo
                {
                    Name            = mo["Name"]?.ToString()        ?? string.Empty,
                    DisplayName     = mo["DisplayName"]?.ToString() ?? string.Empty,
                    Status          = MapState(mo["State"]?.ToString()),
                    StartType       = MapStartMode(mo["StartMode"]?.ToString()),
                    ExecutablePath  = mo["PathName"]?.ToString(),
                    Description     = mo["Description"]?.ToString()
                };
                metrics.Services.Add(svc);
            }
#pragma warning restore CA1416

            // Compute summary counts
            metrics.RunningCount  = metrics.Services.Count(s => s.Status == "Running");
            metrics.StoppedCount  = metrics.Services.Count(s => s.Status == "Stopped");
            metrics.DisabledCount = metrics.Services.Count(s => s.StartType == "Disabled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query Windows services via WMI");
        }
    }

    private string BuildWhereClause()
    {
        if (_settings.TrackedServices.Count == 0) return string.Empty;

        // Build: WHERE Name='W3SVC' OR Name='MSSQLSERVER' OR ...
        var conditions = _settings.TrackedServices
            .Select(s => $"Name='{EscapeWmi(s)}'");
        return " WHERE " + string.Join(" OR ", conditions);
    }

    // ── Mapping helpers ───────────────────────────────────────────────────────

    private static string MapState(string? raw) => raw?.Trim() switch
    {
        "Running"          => "Running",
        "Stopped"          => "Stopped",
        "Start Pending"    => "StartPending",
        "Stop Pending"     => "StopPending",
        "Continue Pending" => "ContinuePending",
        "Pause Pending"    => "PausePending",
        "Paused"           => "Paused",
        _                  => "Unknown"
    };

    private static string MapStartMode(string? raw) => raw?.Trim() switch
    {
        "Auto"     => "Automatic",
        "Manual"   => "Manual",
        "Disabled" => "Disabled",
        _          => raw ?? "Unknown"
    };

    private static string EscapeWmi(string value)
        => value.Replace("'", "\\'");
}
