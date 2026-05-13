using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects memory metrics cross-platform.
///   Windows — WMI Win32_OperatingSystem for RAM and page file.
///   Linux   — /proc/meminfo for RAM and swap.
/// </summary>
public class MemoryMetricsCollector : IMetricsCollector<MemoryMetrics>
{
    private readonly ILogger<MemoryMetricsCollector> _logger;

    public MemoryMetricsCollector(ILogger<MemoryMetricsCollector> logger)
        => _logger = logger;

    public Task<MemoryMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new MemoryMetrics { CollectedAt = DateTime.UtcNow };
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                CollectLinux(metrics);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                CollectWindows(metrics);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect memory metrics");
        }
        return Task.FromResult(metrics);
    }

    // ── Linux ─────────────────────────────────────────────────────────────────

    private static void CollectLinux(MemoryMetrics metrics)
    {
        var info = File.ReadAllLines("/proc/meminfo")
            .Select(l => l.Split(':'))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => ParseKb(p[1]));

        double totalKb     = info.GetValueOrDefault("MemTotal");
        double availableKb = info.GetValueOrDefault("MemAvailable");
        double usedKb      = totalKb - availableKb;

        metrics.TotalGB      = KbToGb(totalKb);
        metrics.FreeGB       = KbToGb(availableKb);
        metrics.UsedGB       = KbToGb(usedKb);
        metrics.UsagePercent = totalKb > 0 ? Math.Round(usedKb / totalKb * 100.0, 2) : 0;

        double swapTotal = info.GetValueOrDefault("SwapTotal");
        double swapFree  = info.GetValueOrDefault("SwapFree");
        metrics.SwapTotalGB = KbToGb(swapTotal);
        metrics.SwapUsedGB  = KbToGb(swapTotal - swapFree);
    }

    private static double ParseKb(string value)
    {
        var cleaned = value.Trim().Replace(" kB", "", StringComparison.OrdinalIgnoreCase).Trim();
        return double.TryParse(cleaned, out var v) ? v : 0;
    }

    private static double KbToGb(double kb) => Math.Round(kb / (1024.0 * 1024.0), 3);

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(MemoryMetrics metrics)
    {
        try
        {
#pragma warning disable CA1416
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT TotalVisibleMemorySize, FreePhysicalMemory, " +
                "TotalVirtualMemorySize, FreeVirtualMemory " +
                "FROM Win32_OperatingSystem");

            foreach (System.Management.ManagementObject mo in searcher.Get())
            {
                double totalKb    = Convert.ToDouble(mo["TotalVisibleMemorySize"]);
                double freeKb     = Convert.ToDouble(mo["FreePhysicalMemory"]);
                double usedKb     = totalKb - freeKb;
                double totalVirtKb = Convert.ToDouble(mo["TotalVirtualMemorySize"]);
                double freeVirtKb  = Convert.ToDouble(mo["FreeVirtualMemory"]);

                metrics.TotalGB      = KbToGb(totalKb);
                metrics.FreeGB       = KbToGb(freeKb);
                metrics.UsedGB       = KbToGb(usedKb);
                metrics.UsagePercent = totalKb > 0 ? Math.Round(usedKb / totalKb * 100.0, 2) : 0;

                // Page file = virtual memory minus physical RAM
                double pageFileTotalKb = totalVirtKb - totalKb;
                double pageFileFreeKb  = freeVirtKb - freeKb;
                metrics.PageFileTotalGB = KbToGb(pageFileTotalKb);
                metrics.PageFileUsedGB  = KbToGb(pageFileTotalKb - pageFileFreeKb);
            }
#pragma warning restore CA1416
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WMI memory query failed");
        }
    }
}
