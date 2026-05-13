using System.Diagnostics;
using System.Runtime.InteropServices;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects process metrics cross-platform.
/// CPU % is computed by diffing Process.TotalProcessorTime across SampleIntervalMs.
/// Top-N lists are built for CPU and memory separately.
/// User-defined TrackedProcesses are always reported (marked missing if not running).
/// </summary>
public class ProcessMetricsCollector : IMetricsCollector<ProcessMetrics>
{
    private readonly ILogger<ProcessMetricsCollector> _logger;
    private readonly Phase2Settings _settings;

    public ProcessMetricsCollector(ILogger<ProcessMetricsCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase2Settings;
    }

    // -------------------------------------------------------------------------

    public async Task<ProcessMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new ProcessMetrics { CollectedAt = DateTime.UtcNow };

        try
        {
            // ── Snapshot 1 ────────────────────────────────────────────────────

            var snap1 = TakeSnapshot();
            var t1    = DateTime.UtcNow;

            await Task.Delay(_settings is { } s
                    ? 1000   // default — Phase2Settings doesn't own SampleIntervalMs
                    : 1000,
                cancellationToken);

            // ── Snapshot 2 ────────────────────────────────────────────────────

            var snap2    = TakeSnapshot();
            var elapsed  = (DateTime.UtcNow - t1).TotalSeconds;
            int cpuCount = Environment.ProcessorCount;

            metrics.TotalProcessCount = snap2.Count;

            // ── Build full process list with CPU % ────────────────────────────

            var allProcesses = new List<ProcessInfo>(snap2.Count);

            foreach (var (pid, s2) in snap2)
            {
                double cpuPct = 0;
                if (snap1.TryGetValue(pid, out var s1) && elapsed > 0)
                {
                    var deltaCpu = s2.CpuTime - s1.CpuTime;
                    cpuPct = deltaCpu.TotalSeconds / (elapsed * cpuCount) * 100.0;
                    cpuPct = Math.Max(0, Math.Round(cpuPct, 2));
                }

                allProcesses.Add(new ProcessInfo
                {
                    Pid                  = pid,
                    Name                 = s2.Name,
                    CpuPercent           = cpuPct,
                    MemoryWorkingSetMB   = Math.Round(s2.WorkingSet   / (1024.0 * 1024.0), 2),
                    MemoryPrivateMB      = Math.Round(s2.PrivateBytes / (1024.0 * 1024.0), 2),
                    ThreadCount          = s2.Threads,
                    HandleCount          = s2.HandleCount,
                    Status               = s2.Status,
                    StartTime            = s2.StartTime
                });
            }

            int topN = _settings.TopProcessCount;

            // ── Top N by CPU ──────────────────────────────────────────────────

            metrics.TopByCpu = allProcesses
                .OrderByDescending(p => p.CpuPercent)
                .ThenByDescending(p => p.MemoryWorkingSetMB)
                .Take(topN)
                .ToList();

            // ── Top N by Memory ───────────────────────────────────────────────

            metrics.TopByMemory = allProcesses
                .OrderByDescending(p => p.MemoryWorkingSetMB)
                .ThenByDescending(p => p.CpuPercent)
                .Take(topN)
                .ToList();

            // ── Tracked processes ─────────────────────────────────────────────

            foreach (var tracked in _settings.TrackedProcesses)
            {
                var match = allProcesses.FirstOrDefault(p =>
                    string.Equals(p.Name, tracked, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                    metrics.TrackedProcesses.Add(match);
                else
                    metrics.MissingTrackedProcesses.Add(tracked);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect process metrics");
        }

        return metrics;
    }

    // ── Private snapshot helpers ──────────────────────────────────────────────

    private Dictionary<int, ProcessSnapshot> TakeSnapshot()
    {
        var result = new Dictionary<int, ProcessSnapshot>();
        Process[] all;
        try { all = Process.GetProcesses(); }
        catch (Exception ex) { _logger.LogWarning(ex, "Process.GetProcesses() failed"); return result; }

        foreach (var p in all)
        {
            try
            {
                var snap = BuildSnapshot(p);
                if (snap != null) result[snap.Pid] = snap;
            }
            catch { /* skip inaccessible process */ }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }
        return result;
    }

    private ProcessSnapshot? BuildSnapshot(Process p)
    {
        try
        {
            TimeSpan cpuTime;
            try { cpuTime = p.TotalProcessorTime; }
            catch { cpuTime = TimeSpan.Zero; }

            long workingSet;
            try { workingSet = p.WorkingSet64; }
            catch { workingSet = 0; }

            long privateBytes;
            try { privateBytes = p.PrivateMemorySize64; }
            catch { privateBytes = 0; }

            int threads;
            try { threads = p.Threads.Count; }
            catch { threads = 0; }

            int? handles = null;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                try { handles = p.HandleCount; }
                catch { handles = null; }
            }

            DateTime? startTime = null;
            try { startTime = p.StartTime.ToUniversalTime(); }
            catch { }

            string status = "Running";
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    var statPath = $"/proc/{p.Id}/status";
                    if (File.Exists(statPath))
                    {
                        var stateLine = File.ReadLines(statPath)
                            .FirstOrDefault(l => l.StartsWith("State:"));
                        if (stateLine != null)
                        {
                            var code = stateLine.Split(':')[1].Trim()[0];
                            status = code switch
                            {
                                'R' => "Running",
                                'S' => "Sleeping",
                                'D' => "DiskSleep",
                                'Z' => "Zombie",
                                'T' => "Stopped",
                                _   => "Unknown"
                            };
                        }
                    }
                }
            }
            catch { }

            return new ProcessSnapshot
            {
                Pid          = p.Id,
                Name         = p.ProcessName,
                CpuTime      = cpuTime,
                WorkingSet   = workingSet,
                PrivateBytes = privateBytes,
                Threads      = threads,
                HandleCount  = handles,
                Status       = status,
                StartTime    = startTime
            };
        }
        catch { return null; }
    }

    private sealed class ProcessSnapshot
    {
        public int       Pid          { get; init; }
        public string    Name         { get; init; } = string.Empty;
        public TimeSpan  CpuTime      { get; init; }
        public long      WorkingSet   { get; init; }
        public long      PrivateBytes { get; init; }
        public int       Threads      { get; init; }
        public int?      HandleCount  { get; init; }
        public string    Status       { get; init; } = string.Empty;
        public DateTime? StartTime    { get; init; }
    }
}
