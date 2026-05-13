using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects static system information: hostname, OS, architecture, uptime,
/// last reboot time, IP addresses and timezone.
/// Fully cross-platform (Windows + Linux + macOS).
/// </summary>
public class SystemInfoCollector : IMetricsCollector<SystemInfoMetrics>
{
    private readonly ILogger<SystemInfoCollector> _logger;

    public SystemInfoCollector(ILogger<SystemInfoCollector> logger)
        => _logger = logger;

    public Task<SystemInfoMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new SystemInfoMetrics
        {
            Hostname     = Environment.MachineName,
            OsVersion    = RuntimeInformation.OSDescription,
            OsPlatform   = GetOsPlatform(),
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            Timezone     = TimeZoneInfo.Local.Id,
            CollectedAt  = DateTime.UtcNow
        };

        try
        {
            metrics.LastRebootTime = GetLastRebootTime();
            metrics.Uptime         = DateTime.UtcNow - metrics.LastRebootTime;
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not determine uptime/reboot time"); }

        try
        {
            metrics.IpAddresses = GetAllIpAddresses();
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not enumerate IP addresses"); }

        return Task.FromResult(metrics);
    }

    // -------------------------------------------------------------------------

    private static string GetOsPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "Windows";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))   return "Linux";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))     return "macOS";
        return "Unknown";
    }

    private static DateTime GetLastRebootTime()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            // /proc/uptime: "uptime_seconds idle_seconds"
            var text    = File.ReadAllText("/proc/uptime");
            var seconds = double.Parse(
                text.Split(' ')[0],
                System.Globalization.CultureInfo.InvariantCulture);
            return DateTime.UtcNow.AddSeconds(-seconds);
        }

        // Windows and others: TickCount64 is ms since last boot
        return DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
    }

    private static List<string> GetAllIpAddresses()
    {
        var addresses = new List<string>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

            foreach (var addr in ni.GetIPProperties().UnicastAddresses)
            {
                addresses.Add(addr.Address.ToString());
            }
        }
        return addresses;
    }
}
