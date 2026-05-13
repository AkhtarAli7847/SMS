using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects CPU metrics cross-platform.
///   Windows — PerformanceCounter for live usage, Registry + WMI for specs.
///   Linux   — /proc/stat for live usage, /proc/cpuinfo for specs.
/// Registers as singleton so PerformanceCounter instances persist between cycles,
/// giving average usage over the full collection interval rather than just 1 second.
/// </summary>
public class CpuMetricsCollector : IMetricsCollector<CpuMetrics>
{
    private readonly ILogger<CpuMetricsCollector> _logger;
    private readonly MetricsSettings _settings;

    // Windows PerformanceCounter state (initialised lazily)
    private bool _windowsCountersReady;
#pragma warning disable CA1416
    private PerformanceCounter? _totalCpuCounter;
    private List<PerformanceCounter> _perCoreCpuCounters = [];
#pragma warning restore CA1416

    // Linux state: previous /proc/stat readings for delta calculation
    private List<(long idle, long total)> _prevLinuxCpuTimes = [];

    public CpuMetricsCollector(ILogger<CpuMetricsCollector> logger, AgentSettings settings)
    {
        _logger = logger;
        _settings = settings.MetricsSettings;
    }

    // -------------------------------------------------------------------------
    public async Task<CpuMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new CpuMetrics
        {
            LogicalCores = Environment.ProcessorCount,
            ProcessCount = Process.GetProcesses().Length,
            CollectedAt = DateTime.UtcNow
        };

        try { PopulateStaticInfo(metrics); }
        catch (Exception ex) { _logger.LogWarning(ex, "Failed to read static CPU info"); }

        try { await PopulateDynamicUsage(metrics, cancellationToken); }
        catch (Exception ex) { _logger.LogWarning(ex, "Failed to read CPU usage"); }

        try { PopulateTemperature(metrics); }
        catch (Exception ex) { _logger.LogDebug(ex, "CPU temperature unavailable"); }

        return metrics;
    }

    // ── Static info ──────────────────────────────────────────────────────────

    private void PopulateStaticInfo(CpuMetrics metrics)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            PopulateWindowsStaticInfo(metrics);
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            PopulateLinuxStaticInfo(metrics);
        else
        {
            metrics.Model = RuntimeInformation.OSDescription;
            metrics.PhysicalCores = Environment.ProcessorCount;
        }
    }

    [SupportedOSPlatform("windows")]
    private void PopulateWindowsStaticInfo(CpuMetrics metrics)
    {
        try
        {
            var key = Microsoft.Win32.Registry.LocalMachine
                .OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key != null)
            {
                metrics.Model = key.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "Unknown";
                if (uint.TryParse(key.GetValue("~MHz")?.ToString(), out var mhz))
                    metrics.MaxClockSpeedMhz = mhz;
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Registry CPU read failed"); }

        // Physical core count via WMI
        try
        {
#pragma warning disable CA1416
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT NumberOfCores, MaxClockSpeed FROM Win32_Processor");
            int physCores = 0;
            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                physCores += Convert.ToInt32(mo["NumberOfCores"]);
                if (metrics.MaxClockSpeedMhz == 0)
                    metrics.MaxClockSpeedMhz = Convert.ToDouble(mo["MaxClockSpeed"]);
            }
#pragma warning restore CA1416
            metrics.PhysicalCores = physCores > 0 ? physCores : Environment.ProcessorCount;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WMI CPU read failed; defaulting physical cores");
            metrics.PhysicalCores = Environment.ProcessorCount;
        }
    }

    private void PopulateLinuxStaticInfo(CpuMetrics metrics)
    {
        try
        {
            var lines = File.ReadAllLines("/proc/cpuinfo");
            var modelLine = lines.FirstOrDefault(l => l.StartsWith("model name"));
            if (modelLine != null)
                metrics.Model = modelLine.Split(':')[1].Trim();

            var mhzLine = lines.FirstOrDefault(l => l.StartsWith("cpu MHz"));
            if (mhzLine != null && double.TryParse(
                    mhzLine.Split(':')[1].Trim(),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var mhz))
                metrics.MaxClockSpeedMhz = mhz;

            // Count unique physical-id + core-id pairs
            var coreSet = new HashSet<string>();
            string? physId = null, coreId = null;
            foreach (var line in lines)
            {
                if (line.StartsWith("physical id")) physId = line.Split(':')[1].Trim();
                else if (line.StartsWith("core id")) coreId = line.Split(':')[1].Trim();
                else if (string.IsNullOrEmpty(line) && physId != null && coreId != null)
                {
                    coreSet.Add($"{physId}-{coreId}");
                    physId = coreId = null;
                }
            }
            metrics.PhysicalCores = coreSet.Count > 0 ? coreSet.Count : Environment.ProcessorCount;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read /proc/cpuinfo");
            metrics.PhysicalCores = Environment.ProcessorCount;
        }
    }

    // ── Dynamic usage ────────────────────────────────────────────────────────

    private async Task PopulateDynamicUsage(CpuMetrics metrics, CancellationToken ct)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            await PopulateWindowsCpuUsage(metrics, ct);
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            await PopulateLinuxCpuUsage(metrics, ct);
    }

    [SupportedOSPlatform("windows")]
    private async Task PopulateWindowsCpuUsage(CpuMetrics metrics, CancellationToken ct)
    {
#pragma warning disable CA1416
        // Lazy-initialise counters on first call
        if (!_windowsCountersReady)
        {
            try
            {
                _totalCpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                _totalCpuCounter.NextValue(); // prime — first call returns 0

                _perCoreCpuCounters = [];
                var category = new PerformanceCounterCategory("Processor");
                foreach (var instance in category.GetInstanceNames()
                             .Where(n => n != "_Total")
                             .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                {
                    var c = new PerformanceCounter("Processor", "% Processor Time", instance, true);
                    c.NextValue();
                    _perCoreCpuCounters.Add(c);
                }
                _windowsCountersReady = true;

                // After priming, wait for a valid first reading
                await Task.Delay(_settings.SampleIntervalMs, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to initialise Windows CPU PerformanceCounters");
                return;
            }
        }

        metrics.TotalUsagePercent = Math.Round(_totalCpuCounter!.NextValue(), 2);
        metrics.PerCoreUsagePercent = _perCoreCpuCounters
            .Select(c => Math.Round((double)c.NextValue(), 2))
            .ToList();
#pragma warning restore CA1416
    }

    private async Task PopulateLinuxCpuUsage(CpuMetrics metrics, CancellationToken ct)
    {
        var before = ReadLinuxCpuTimes();
        await Task.Delay(_settings.SampleIntervalMs, ct);
        var after = ReadLinuxCpuTimes();

        metrics.PerCoreUsagePercent = [];

        for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            var deltaIdle = after[i].idle - before[i].idle;
            var deltaTotal = after[i].total - before[i].total;
            var usage = deltaTotal > 0 ? (1.0 - (double)deltaIdle / deltaTotal) * 100.0 : 0;

            if (i == 0)
                metrics.TotalUsagePercent = Math.Round(usage, 2);
            else
                metrics.PerCoreUsagePercent.Add(Math.Round(usage, 2));
        }
    }

    /// <summary>Reads cpu + cpu0..cpuN idle/total times from /proc/stat.
    /// Index 0 = aggregate "cpu" line; 1..N = per-core lines.</summary>
    private static List<(long idle, long total)> ReadLinuxCpuTimes()
    {
        var result = new List<(long, long)>();
        try
        {
            foreach (var line in File.ReadLines("/proc/stat"))
            {
                if (!line.StartsWith("cpu")) break;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;

                long user = long.Parse(parts[1]);
                long nice = long.Parse(parts[2]);
                long system = long.Parse(parts[3]);
                long idle = long.Parse(parts[4]);
                long iowait = parts.Length > 5 ? long.Parse(parts[5]) : 0;
                long irq = parts.Length > 6 ? long.Parse(parts[6]) : 0;
                long softirq = parts.Length > 7 ? long.Parse(parts[7]) : 0;

                long total = user + nice + system + idle + iowait + irq + softirq;
                result.Add((idle + iowait, total));
            }
        }
        catch { /* /proc/stat unavailable */ }
        return result;
    }

    // ── Temperature ──────────────────────────────────────────────────────────

    private void PopulateTemperature(CpuMetrics metrics)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            metrics.TemperatureCelsius = ReadLinuxCpuTemperature();
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            metrics.TemperatureCelsius = ReadWindowsCpuTemperature();
    }

    private static double? ReadLinuxCpuTemperature()
    {
        try
        {
            var thermalDir = "/sys/class/thermal";
            if (!Directory.Exists(thermalDir)) return null;

            foreach (var zone in Directory.GetDirectories(thermalDir, "thermal_zone*"))
            {
                var typeFile = Path.Combine(zone, "type");
                var tempFile = Path.Combine(zone, "temp");
                if (!File.Exists(typeFile) || !File.Exists(tempFile)) continue;

                var type = File.ReadAllText(typeFile).Trim();
                if (!type.Contains("cpu", StringComparison.OrdinalIgnoreCase) &&
                    !type.Contains("x86", StringComparison.OrdinalIgnoreCase) &&
                    !type.Contains("pkg", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (long.TryParse(File.ReadAllText(tempFile).Trim(), out var milliCelsius))
                    return Math.Round(milliCelsius / 1000.0, 1);
            }

            // Fallback: try coretemp hwmon
            foreach (var hwmon in Directory.GetDirectories("/sys/class/hwmon"))
            {
                var nameFile = Path.Combine(hwmon, "name");
                if (!File.Exists(nameFile)) continue;
                if (!File.ReadAllText(nameFile).Contains("core", StringComparison.OrdinalIgnoreCase)) continue;

                var input = Directory.GetFiles(hwmon, "temp*_input").FirstOrDefault();
                if (input != null && long.TryParse(File.ReadAllText(input).Trim(), out var v))
                    return Math.Round(v / 1000.0, 1);
            }
        }
        catch { /* temperature sensors unavailable */ }
        return null;
    }

    [SupportedOSPlatform("windows")]
    private static double? ReadWindowsCpuTemperature()
    {
        try
        {
#pragma warning disable CA1416
            // Requires admin — gracefully returns null if access denied
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                // Value is in tenths of Kelvin
                var raw = Convert.ToDouble(mo["CurrentTemperature"]);
                return Math.Round(raw / 10.0 - 273.15, 1);
            }
#pragma warning restore CA1416
        }
        catch { /* WMI thermal unavailable or requires elevation */ }
        return null;
    }

    // ── Disposal ─────────────────────────────────────────────────────────────

    ~CpuMetricsCollector() => DisposeCounters();

    private void DisposeCounters()
    {
#pragma warning disable CA1416
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _totalCpuCounter?.Dispose();
            foreach (var c in _perCoreCpuCounters) c.Dispose();
        }
#pragma warning restore CA1416
    }
}
