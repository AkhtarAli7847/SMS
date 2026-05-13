using System.Net;
using System.Net.NetworkInformation;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects active TCP/UDP connections and listening ports cross-platform
/// using System.Net.NetworkInformation.IPGlobalProperties.
///
/// No platform-specific code required — the BCL handles Windows and Linux.
/// </summary>
public class NetworkConnectionCollector : IMetricsCollector<NetworkConnectionMetrics>
{
    private readonly ILogger<NetworkConnectionCollector> _logger;
    private readonly NetworkConnectionSettings _settings;

    public NetworkConnectionCollector(ILogger<NetworkConnectionCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase3Settings.NetworkConnections;
    }

    // -------------------------------------------------------------------------

    public Task<NetworkConnectionMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new NetworkConnectionMetrics { CollectedAt = DateTime.UtcNow };

        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();

            // ── Active TCP connections ────────────────────────────────────────

            if (_settings.IncludeEstablished)
            {
                try
                {
                    var tcpConns = props.GetActiveTcpConnections();
                    metrics.TotalEstablished = tcpConns.Length;

                    metrics.Established = tcpConns
                        .Where(c => c.State == TcpState.Established)
                        .Take(_settings.MaxConnections)
                        .Select(c => new NetworkConnectionInfo
                        {
                            Protocol      = "TCP",
                            LocalAddress  = c.LocalEndPoint.Address.ToString(),
                            LocalPort     = c.LocalEndPoint.Port,
                            RemoteAddress = c.RemoteEndPoint.Address.ToString(),
                            RemotePort    = c.RemoteEndPoint.Port,
                            State         = c.State.ToString()
                        })
                        .ToList();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not enumerate TCP connections");
                }
            }

            // ── TCP listeners (open ports) ────────────────────────────────────

            if (_settings.IncludeListening)
            {
                try
                {
                    var tcpListeners = props.GetActiveTcpListeners();
                    foreach (var ep in tcpListeners)
                    {
                        metrics.Listeners.Add(new NetworkConnectionInfo
                        {
                            Protocol      = "TCP",
                            LocalAddress  = ep.Address.ToString(),
                            LocalPort     = ep.Port,
                            RemoteAddress = string.Empty,
                            RemotePort    = 0,
                            State         = "Listen"
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not enumerate TCP listeners");
                }

                // ── UDP listeners ─────────────────────────────────────────────

                try
                {
                    var udpListeners = props.GetActiveUdpListeners();
                    metrics.TotalUdpListeners = udpListeners.Length;

                    foreach (var ep in udpListeners)
                    {
                        metrics.Listeners.Add(new NetworkConnectionInfo
                        {
                            Protocol      = "UDP",
                            LocalAddress  = ep.Address.ToString(),
                            LocalPort     = ep.Port,
                            RemoteAddress = string.Empty,
                            RemotePort    = 0,
                            State         = "Listen"
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not enumerate UDP listeners");
                }

                metrics.TotalListeners = metrics.Listeners.Count;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect network connection metrics");
        }

        return Task.FromResult(metrics);
    }
}
