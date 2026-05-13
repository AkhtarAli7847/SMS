using System.Net.NetworkInformation;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects network metrics cross-platform using System.Net.NetworkInformation.
/// Speed is computed by sampling NetworkInterface statistics over SampleIntervalMs.
/// Latency and packet loss are measured via ICMP Ping to configured PingTargets.
/// </summary>
public class NetworkMetricsCollector : IMetricsCollector<NetworkMetrics>
{
    private readonly ILogger<NetworkMetricsCollector> _logger;
    private readonly MetricsSettings _settings;

    public NetworkMetricsCollector(ILogger<NetworkMetricsCollector> logger, AgentSettings settings)
    {
        _logger = logger;
        _settings = settings.MetricsSettings;
    }

    // -------------------------------------------------------------------------

    public async Task<NetworkMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new NetworkMetrics { CollectedAt = DateTime.UtcNow };

        try
        {
            // ── Adapter speed (sample over interval) ──────────────────────────

            var snapshot1 = TakeAdapterSnapshot();
            await Task.Delay(_settings.SampleIntervalMs, cancellationToken);
            var snapshot2 = TakeAdapterSnapshot();

            double elapsedSec = _settings.SampleIntervalMs / 1000.0;

            foreach (var (name, s1) in snapshot1)
            {
                if (!snapshot2.TryGetValue(name, out var s2)) continue;

                long bytesSentDelta = s2.BytesSent     - s1.BytesSent;
                long bytesRecvDelta = s2.BytesReceived - s1.BytesReceived;

                double upMbps   = Math.Round(bytesSentDelta * 8.0 / 1_000_000.0 / elapsedSec, 3);
                double downMbps = Math.Round(bytesRecvDelta * 8.0 / 1_000_000.0 / elapsedSec, 3);

                metrics.Adapters.Add(new NetworkAdapterMetrics
                {
                    Name               = name,
                    MacAddress         = s2.MacAddress,
                    IpAddresses        = s2.IpAddresses,
                    IsUp               = s2.IsUp,
                    TotalBytesSent     = s2.BytesSent,
                    TotalBytesReceived = s2.BytesReceived,
                    UploadSpeedMbps    = upMbps > 0 ? upMbps : 0,
                    DownloadSpeedMbps  = downMbps > 0 ? downMbps : 0,
                });
            }

            metrics.TotalUploadSpeedMbps   = Math.Round(metrics.Adapters.Sum(a => a.UploadSpeedMbps),   3);
            metrics.TotalDownloadSpeedMbps = Math.Round(metrics.Adapters.Sum(a => a.DownloadSpeedMbps), 3);
            metrics.TotalBytesSent         = metrics.Adapters.Sum(a => a.TotalBytesSent);
            metrics.TotalBytesReceived     = metrics.Adapters.Sum(a => a.TotalBytesReceived);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect network adapter metrics");
        }

        // ── Ping (latency + packet loss) ──────────────────────────────────────

        if (_settings.PingTargets.Count > 0)
        {
            try
            {
                var (latencyMs, lossPercent) = await PingTargetsAsync(
                    _settings.PingTargets, cancellationToken);

                metrics.LatencyMs        = latencyMs;
                metrics.PacketLossPercent = lossPercent;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Ping measurements failed");
            }
        }

        return metrics;
    }

    // ── Adapter snapshot ──────────────────────────────────────────────────────

    private static Dictionary<string, AdapterSnapshot> TakeAdapterSnapshot()
    {
        var result = new Dictionary<string, AdapterSnapshot>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            if (ni.OperationalStatus != OperationalStatus.Up) continue;

            try
            {
                var stats = ni.GetIPStatistics();
                var props = ni.GetIPProperties();

                var ipAddresses = props.UnicastAddresses
                    .Select(a => a.Address.ToString())
                    .ToList();

                result[ni.Name] = new AdapterSnapshot
                {
                    BytesSent     = stats.BytesSent,
                    BytesReceived = stats.BytesReceived,
                    MacAddress    = ni.GetPhysicalAddress().ToString(),
                    IpAddresses   = ipAddresses,
                    IsUp          = ni.OperationalStatus == OperationalStatus.Up
                };
            }
            catch { /* adapter temporarily unavailable */ }
        }
        return result;
    }

    // ── Ping ──────────────────────────────────────────────────────────────────

    private static async Task<(double? latencyMs, double? lossPercent)>
        PingTargetsAsync(List<string> targets, CancellationToken ct)
    {
        const int pingsPerTarget = 4;
        var latencies = new List<long>();
        int sent = 0, failed = 0;

        using var ping = new Ping();

        foreach (var target in targets)
        {
            for (int i = 0; i < pingsPerTarget; i++)
            {
                if (ct.IsCancellationRequested) break;
                sent++;
                try
                {
                    var reply = await ping.SendPingAsync(target, 2000);
                    if (reply.Status == IPStatus.Success)
                        latencies.Add(reply.RoundtripTime);
                    else
                        failed++;
                }
                catch
                {
                    failed++;
                }
                await Task.Delay(50, ct); // slight gap between pings
            }
        }

        double? avgLatency   = latencies.Count > 0 ? latencies.Average() : null;
        double? lossPercent  = sent > 0 ? Math.Round((double)failed / sent * 100.0, 1) : null;
        return (avgLatency, lossPercent);
    }

    // ── Helper record ─────────────────────────────────────────────────────────

    private record AdapterSnapshot
    {
        public long          BytesSent     { get; init; }
        public long          BytesReceived { get; init; }
        public string        MacAddress    { get; init; } = string.Empty;
        public List<string>  IpAddresses   { get; init; } = [];
        public bool          IsUp          { get; init; }
    }
}
