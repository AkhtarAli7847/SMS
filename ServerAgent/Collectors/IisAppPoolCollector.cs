using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects IIS Application Pool status via WMI (root\WebAdministration namespace).
/// The root\WebAdministration namespace is only present when IIS is installed.
/// Returns IisInstalled=false and an empty list when IIS is absent or on Linux.
///
/// App pool State values returned by WMI:
///   0 = Starting  1 = Started  2 = Stopping  3 = Stopped  4 = Unknown
///
/// ManagedPipelineMode:
///   0 = Integrated  1 = Classic
/// </summary>
public class IisAppPoolCollector : IMetricsCollector<IisAppPoolMetrics>
{
    private readonly ILogger<IisAppPoolCollector> _logger;

    public IisAppPoolCollector(ILogger<IisAppPoolCollector> logger)
        => _logger = logger;

    // -------------------------------------------------------------------------

    public Task<IisAppPoolMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new IisAppPoolMetrics { CollectedAt = DateTime.UtcNow };

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _logger.LogDebug("IisAppPoolCollector: not running on Windows — skipping");
            return Task.FromResult(metrics);
        }

        CollectWindows(metrics);
        return Task.FromResult(metrics);
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(IisAppPoolMetrics metrics)
    {
        try
        {
#pragma warning disable CA1416
            var scope = new System.Management.ManagementScope(@"root\WebAdministration");

            // If IIS is not installed this Connect() call will throw
            scope.Connect();
            metrics.IisInstalled = true;

            using var searcher = new System.Management.ManagementObjectSearcher(
                scope,
                new System.Management.ObjectQuery(
                    "SELECT Name, ManagedRuntimeVersion, ManagedPipelineMode, " +
                    "Enable32BitAppOnWin64, State FROM ApplicationPool"));

            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                var pool = new IisAppPoolInfo
                {
                    Name                   = mo["Name"]?.ToString()                   ?? string.Empty,
                    ManagedRuntimeVersion  = mo["ManagedRuntimeVersion"]?.ToString()  ?? string.Empty,
                    PipelineMode           = MapPipelineMode(mo["ManagedPipelineMode"]),
                    Enable32BitAppOnWin64  = Convert.ToBoolean(mo["Enable32BitAppOnWin64"] ?? false),
                    State                  = MapPoolState(mo["State"])
                };
                metrics.AppPools.Add(pool);
            }
#pragma warning restore CA1416

            metrics.StartedCount = metrics.AppPools.Count(p => p.State == "Started");
            metrics.StoppedCount = metrics.AppPools.Count(p => p.State == "Stopped");
        }
        catch (System.Management.ManagementException mex)
            when (mex.ErrorCode == System.Management.ManagementStatus.InvalidNamespace)
        {
            // IIS WMI provider not installed — not an error, just not present
            _logger.LogDebug("IIS WMI namespace not found (IIS may not be installed)");
            metrics.IisInstalled = false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query IIS application pools via WMI");
        }
    }

    // ── Mapping helpers ───────────────────────────────────────────────────────

    private static string MapPoolState(object? raw)
    {
        if (raw == null) return "Unknown";
        return Convert.ToUInt32(raw) switch
        {
            0 => "Starting",
            1 => "Started",
            2 => "Stopping",
            3 => "Stopped",
            _ => "Unknown"
        };
    }

    private static string MapPipelineMode(object? raw)
    {
        if (raw == null) return "Unknown";
        return Convert.ToUInt32(raw) switch
        {
            0 => "Integrated",
            1 => "Classic",
            _ => "Unknown"
        };
    }
}
