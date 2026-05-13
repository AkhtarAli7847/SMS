using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects Windows Scheduled Task status via WMI
/// (root\Microsoft\Windows\TaskScheduler — MSFT_ScheduledTask class).
///
/// This namespace requires Windows 8 / Server 2012 or later.
/// Returns an empty result on Linux/macOS or pre-2012 Windows.
///
/// Task State values (MSFT_ScheduledTask.State):
///   0 = Unknown  1 = Disabled  2 = Queued  3 = Ready  4 = Running
///
/// LastRunTime and NextRunTime are read from a secondary
/// MSFT_TaskLastRunInfo / MSFT_TaskNextRunInfo association query.
/// If that secondary query fails the times remain null — this is expected
/// on non-admin accounts.
///
/// ScheduledTaskPaths config controls which task folders are enumerated.
/// "\\" = root (all tasks across all folders).
/// </summary>
public class ScheduledTaskCollector : IMetricsCollector<ScheduledTaskMetrics>
{
    private readonly ILogger<ScheduledTaskCollector> _logger;
    private readonly Phase2Settings _settings;

    // WMI date-time format: "yyyyMMddHHmmss.ffffff+UUU"
    private const string WmiDtFormat = "yyyyMMddHHmmss.ffffff";

    public ScheduledTaskCollector(ILogger<ScheduledTaskCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase2Settings;
    }

    // -------------------------------------------------------------------------

    public Task<ScheduledTaskMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new ScheduledTaskMetrics { CollectedAt = DateTime.UtcNow };

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _logger.LogDebug("ScheduledTaskCollector: not running on Windows — skipping");
            return Task.FromResult(metrics);
        }

        CollectWindows(metrics);
        return Task.FromResult(metrics);
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(ScheduledTaskMetrics metrics)
    {
        try
        {
#pragma warning disable CA1416
            var scope = new System.Management.ManagementScope(
                @"root\Microsoft\Windows\TaskScheduler");
            scope.Connect();

            // ── Primary query: task name, path, state ─────────────────────────

            using var searcher = new System.Management.ManagementObjectSearcher(
                scope,
                new System.Management.ObjectQuery(
                    "SELECT TaskName, TaskPath, State FROM MSFT_ScheduledTask"));

            var tasks = new List<ScheduledTaskInfo>();

            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                var taskName = mo["TaskName"]?.ToString() ?? string.Empty;
                var taskPath = mo["TaskPath"]?.ToString() ?? string.Empty;
                var state    = Convert.ToUInt32(mo["State"] ?? 0u);

                // Filter by configured paths (if any, default = "\\" = all)
                if (!IsInConfiguredPath(taskPath)) continue;

                tasks.Add(new ScheduledTaskInfo
                {
                    Name    = taskName,
                    Path    = taskPath,
                    Status  = MapTaskState(state),
                    Enabled = state != 1   // 1 = Disabled
                });
            }

            // ── Secondary query: LastRunTime, NextRunTime, LastResult ──────────

            TryEnrichWithRunInfo(scope, tasks);

            metrics.Tasks        = tasks;
            metrics.ReadyCount   = tasks.Count(t => t.Status == "Ready");
            metrics.RunningCount = tasks.Count(t => t.Status == "Running");
            metrics.DisabledCount = tasks.Count(t => t.Status == "Disabled");
#pragma warning restore CA1416
        }
        catch (System.Management.ManagementException mex)
            when (mex.ErrorCode == System.Management.ManagementStatus.InvalidNamespace)
        {
            _logger.LogDebug(
                "TaskScheduler WMI namespace not found (requires Windows 8+ / Server 2012+)");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query scheduled tasks via WMI");
        }
    }

    [SupportedOSPlatform("windows")]
    private void TryEnrichWithRunInfo(
        System.Management.ManagementScope scope,
        List<ScheduledTaskInfo> tasks)
    {
        // Build a lookup by full path (\FolderName\TaskName)
        var lookup = tasks.ToDictionary(
            t => (t.Path + t.Name).Replace("\\\\", "\\"),
            StringComparer.OrdinalIgnoreCase);

        if (lookup.Count == 0) return;

        try
        {
#pragma warning disable CA1416
            // MSFT_TaskLastRunInfo associates LastRunTime + LastRunResult to a task
            using var searcher = new System.Management.ManagementObjectSearcher(
                scope,
                new System.Management.ObjectQuery(
                    "SELECT TaskName, TaskPath, LastRunTime, LastRunResult, NextRunTime " +
                    "FROM MSFT_ScheduledTask"));

            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                var taskName = mo["TaskName"]?.ToString() ?? string.Empty;
                var taskPath = mo["TaskPath"]?.ToString() ?? string.Empty;
                var key      = (taskPath + taskName).Replace("\\\\", "\\");

                if (!lookup.TryGetValue(key, out var info)) continue;

                info.LastRunTime  = ParseWmiDate(mo["LastRunTime"]?.ToString());
                info.NextRunTime  = ParseWmiDate(mo["NextRunTime"]?.ToString());
                info.LastRunResult = TryParseInt(mo["LastRunResult"]);
            }
#pragma warning restore CA1416
        }
        catch (Exception ex)
        {
            // Non-fatal — run info is optional
            _logger.LogDebug(ex, "Could not enrich tasks with LastRunTime/NextRunTime");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private bool IsInConfiguredPath(string taskPath)
    {
        // "\\" in config means root = include everything
        if (_settings.ScheduledTaskPaths.Contains("\\")) return true;

        return _settings.ScheduledTaskPaths.Any(p =>
            taskPath.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string MapTaskState(uint state) => state switch
    {
        0 => "Unknown",
        1 => "Disabled",
        2 => "Queued",
        3 => "Ready",
        4 => "Running",
        _ => "Unknown"
    };

    /// <summary>
    /// Parses a WMI DATETIME string ("yyyyMMddHHmmss.ffffff+UUU") into UTC DateTime.
    /// Returns null for sentinel values like "00000000000000.000000+000" (never run).
    /// </summary>
    private static DateTime? ParseWmiDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        // Sentinel: task never ran / no next run
        if (raw.StartsWith("00000000")) return null;

        try
        {
            // Strip the "+UUU" UTC-offset suffix if present
            var dtPart = raw.Contains('+') ? raw[..raw.IndexOf('+')] : raw;
            dtPart = dtPart.Contains('-') ? raw[..raw.LastIndexOf('-')] : dtPart;

            if (dtPart.Length > WmiDtFormat.Length)
                dtPart = dtPart[..WmiDtFormat.Length];

            if (DateTime.TryParseExact(dtPart, WmiDtFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var dt))
                return dt;
        }
        catch { }
        return null;
    }

    private static int? TryParseInt(object? raw)
    {
        if (raw == null) return null;
        try { return Convert.ToInt32(raw); }
        catch { return null; }
    }
}
