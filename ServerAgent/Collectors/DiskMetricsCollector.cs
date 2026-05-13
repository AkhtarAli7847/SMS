using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects disk metrics cross-platform.
/// Space stats via DriveInfo (all platforms).
/// I/O rates:
///   Windows — PerformanceCounter LogicalDisk category (read/write bytes/sec, IOPS, queue length).
///   Linux   — /proc/diskstats sampled over SampleIntervalMs.
/// </summary>
public class DiskMetricsCollector : IMetricsCollector<DiskMetrics>
{
    private readonly ILogger<DiskMetricsCollector> _logger;
    private readonly MetricsSettings _settings;

    // Linux: previous /proc/diskstats snapshot  key = device name
    private Dictionary<string, DiskStatSnapshot> _prevDiskStats = [];
    private DateTime _prevDiskStatsTime = DateTime.MinValue;

    // Windows: PerformanceCounters per logical drive
    private bool _windowsCountersReady;
#pragma warning disable CA1416
    private readonly Dictionary<string, (
        PerformanceCounter readBytes,
        PerformanceCounter writeBytes,
        PerformanceCounter readOps,
        PerformanceCounter writeOps,
        PerformanceCounter queue)> _winCounters = [];
#pragma warning restore CA1416

    public DiskMetricsCollector(ILogger<DiskMetricsCollector> logger, AgentSettings settings)
    {
        _logger = logger;
        _settings = settings.MetricsSettings;
    }

    // -------------------------------------------------------------------------

    public async Task<DiskMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new DiskMetrics { CollectedAt = DateTime.UtcNow };

        // Space stats (cross-platform)
        var drives = BuildDriveList();
        metrics.Drives = drives;

        // I/O stats
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                await CollectWindowsIo(metrics, cancellationToken);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                await CollectLinuxIo(metrics, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect disk I/O metrics");
        }

        return metrics;
    }

    // ── Space stats (cross-platform) ─────────────────────────────────────────

    private List<DiskDriveMetrics> BuildDriveList()
    {
        var result = new List<DiskDriveMetrics>();
        foreach (var di in DriveInfo.GetDrives())
        {
            if (!di.IsReady) continue;
            try
            {
                double totalGb = di.TotalSize / (1024.0 * 1024.0 * 1024.0);
                double freeGb  = di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                double usedGb  = totalGb - freeGb;

                result.Add(new DiskDriveMetrics
                {
                    Name        = di.Name,
                    DriveType   = di.DriveType.ToString(),
                    FileSystem  = di.DriveFormat ?? string.Empty,
                    TotalGB     = Math.Round(totalGb, 2),
                    UsedGB      = Math.Round(usedGb, 2),
                    FreeGB      = Math.Round(freeGb, 2),
                    UsagePercent = totalGb > 0 ? Math.Round(usedGb / totalGb * 100.0, 2) : 0,
                    SmartStatus = "Unknown"
                });
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read drive {drive}", di.Name);
            }
        }
        return result;
    }

    // ── Windows I/O ──────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private async Task CollectWindowsIo(DiskMetrics metrics, CancellationToken ct)
    {
#pragma warning disable CA1416
        if (!_windowsCountersReady)
        {
            try
            {
                var category = new PerformanceCounterCategory("LogicalDisk");
                foreach (var instance in category.GetInstanceNames()
                             .Where(n => n != "_Total" && n.Length == 2 && n[1] == ':'))
                {
                    var rb = new PerformanceCounter("LogicalDisk", "Disk Read Bytes/sec", instance, true);
                    var wb = new PerformanceCounter("LogicalDisk", "Disk Write Bytes/sec", instance, true);
                    var ro = new PerformanceCounter("LogicalDisk", "Disk Reads/sec", instance, true);
                    var wo = new PerformanceCounter("LogicalDisk", "Disk Writes/sec", instance, true);
                    var q  = new PerformanceCounter("LogicalDisk", "Current Disk Queue Length", instance, true);

                    // Prime
                    rb.NextValue(); wb.NextValue(); ro.NextValue(); wo.NextValue(); q.NextValue();
                    _winCounters[instance] = (rb, wb, ro, wo, q);
                }
                _windowsCountersReady = true;
                await Task.Delay(_settings.SampleIntervalMs, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to initialise disk PerformanceCounters");
                return;
            }
        }

        foreach (var drive in metrics.Drives)
        {
            // "C:\" → "C:"
            var key = drive.Name.TrimEnd('\\', '/');
            if (!_winCounters.TryGetValue(key, out var ctrs)) continue;

            drive.ReadSpeedMBps  = Math.Round(ctrs.readBytes.NextValue()  / (1024.0 * 1024.0), 2);
            drive.WriteSpeedMBps = Math.Round(ctrs.writeBytes.NextValue() / (1024.0 * 1024.0), 2);
            drive.ReadIOPS       = (long)ctrs.readOps.NextValue();
            drive.WriteIOPS      = (long)ctrs.writeOps.NextValue();
            drive.QueueLength    = Math.Round(ctrs.queue.NextValue(), 2);
        }
#pragma warning restore CA1416
    }

    // ── Linux I/O ─────────────────────────────────────────────────────────────

    private async Task CollectLinuxIo(DiskMetrics metrics, CancellationToken ct)
    {
        var before = ReadDiskStats();
        var beforeTime = DateTime.UtcNow;

        await Task.Delay(_settings.SampleIntervalMs, ct);

        var after = ReadDiskStats();
        var elapsed = (DateTime.UtcNow - beforeTime).TotalSeconds;
        if (elapsed <= 0) return;

        // Build device → mount-point map from /proc/mounts
        var mountMap = BuildLinuxMountMap();

        foreach (var (dev, afterSnap) in after)
        {
            if (!before.TryGetValue(dev, out var beforeSnap)) continue;

            // Match to a DiskDriveMetrics entry by mount point
            if (!mountMap.TryGetValue(dev, out var mountPoint)) continue;

            var drive = metrics.Drives.FirstOrDefault(d =>
                string.Equals(d.Name.TrimEnd('/'), mountPoint.TrimEnd('/'),
                              StringComparison.OrdinalIgnoreCase));
            if (drive == null) continue;

            long deltaReads   = afterSnap.ReadsCompleted  - beforeSnap.ReadsCompleted;
            long deltaWrites  = afterSnap.WritesCompleted - beforeSnap.WritesCompleted;
            long deltaReadSec = afterSnap.SectorsRead     - beforeSnap.SectorsRead;
            long deltaWrtSec  = afterSnap.SectorsWritten  - beforeSnap.SectorsWritten;

            const double sectorBytes = 512.0;
            drive.ReadSpeedMBps  = Math.Round(deltaReadSec * sectorBytes / elapsed / (1024.0 * 1024.0), 2);
            drive.WriteSpeedMBps = Math.Round(deltaWrtSec  * sectorBytes / elapsed / (1024.0 * 1024.0), 2);
            drive.ReadIOPS       = (long)Math.Round(deltaReads  / elapsed);
            drive.WriteIOPS      = (long)Math.Round(deltaWrites / elapsed);
        }
    }

    private static Dictionary<string, DiskStatSnapshot> ReadDiskStats()
    {
        var result = new Dictionary<string, DiskStatSnapshot>();
        try
        {
            foreach (var line in File.ReadLines("/proc/diskstats"))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 14) continue;
                // Ignore partition entries (sda1, sda2 etc.) — only keep whole disks
                var dev = parts[2];
                if (dev.Length > 3 && char.IsDigit(dev[^1])) continue;

                result[dev] = new DiskStatSnapshot
                {
                    ReadsCompleted  = long.Parse(parts[3]),
                    SectorsRead     = long.Parse(parts[5]),
                    WritesCompleted = long.Parse(parts[7]),
                    SectorsWritten  = long.Parse(parts[9])
                };
            }
        }
        catch { /* /proc/diskstats unavailable */ }
        return result;
    }

    private static Dictionary<string, string> BuildLinuxMountMap()
    {
        // Returns: device-name (e.g. "sda") → mount point (e.g. "/")
        var result = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadLines("/proc/mounts"))
            {
                var parts = line.Split(' ');
                if (parts.Length < 2) continue;
                var devPath = parts[0];
                var mount   = parts[1];
                if (!devPath.StartsWith("/dev/")) continue;
                var dev = Path.GetFileName(devPath);
                // Trim partition number for whole-disk matching
                var diskDev = dev.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                result.TryAdd(diskDev, mount);
            }
        }
        catch { /* /proc/mounts unavailable */ }
        return result;
    }

    private record DiskStatSnapshot
    {
        public long ReadsCompleted  { get; init; }
        public long SectorsRead     { get; init; }
        public long WritesCompleted { get; init; }
        public long SectorsWritten  { get; init; }
    }
}
