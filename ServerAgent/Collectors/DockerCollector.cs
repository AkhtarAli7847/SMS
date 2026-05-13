using System.Runtime.InteropServices;
using Docker.DotNet;
using Docker.DotNet.Models;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects Docker container status and resource usage via the Docker daemon REST API.
/// Uses Docker.DotNet which handles both Unix domain sockets (Linux/macOS)
/// and Windows named pipes automatically.
///
/// Set EnableDocker=false in config if Docker is not installed — the collector
/// gracefully returns IsDockerAvailable=false and an empty list when the socket
/// is unreachable rather than throwing.
///
/// CPU % calculation follows the Docker stats formula:
///   cpu_delta   = current_total_usage  - previous_total_usage
///   system_delta = current_system_cpu  - previous_system_cpu
///   cpu%         = (cpu_delta / system_delta) × online_cpus × 100
/// </summary>
public class DockerCollector : IMetricsCollector<DockerMetrics>
{
    private readonly ILogger<DockerCollector> _logger;
    private readonly DockerSettings _settings;

    public DockerCollector(ILogger<DockerCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase3Settings.Docker;
    }

    // -------------------------------------------------------------------------

    public async Task<DockerMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new DockerMetrics { CollectedAt = DateTime.UtcNow };

        try
        {
            using var client = CreateDockerClient();

            // ── Daemon version ────────────────────────────────────────────────
            try
            {
                var version = await client.System.GetVersionAsync(cancellationToken);
                metrics.DockerVersion    = version.Version;
                metrics.IsDockerAvailable = true;
            }
            catch (Exception ex) when (IsConnectionRefused(ex))
            {
                _logger.LogDebug("Docker daemon not reachable: {msg}", ex.Message);
                metrics.IsDockerAvailable = false;
                return metrics;
            }

            // ── Container list ────────────────────────────────────────────────
            var containers = await client.Containers.ListContainersAsync(
                new ContainersListParameters { All = _settings.IncludeStoppedContainers },
                cancellationToken);

            metrics.TotalContainers   = containers.Count;
            metrics.RunningContainers = containers.Count(c => c.State == "running");
            metrics.PausedContainers  = containers.Count(c => c.State == "paused");
            metrics.StoppedContainers = containers.Count(c => c.State is "exited" or "created" or "dead");

            // ── Per-container details + stats (run in parallel) ───────────────
            var tasks = containers.Select(c => CollectContainerAsync(client, c, cancellationToken));
            metrics.Containers = [.. await Task.WhenAll(tasks)];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect Docker metrics");
        }

        return metrics;
    }

    // ── Per-container ─────────────────────────────────────────────────────────

    private async Task<DockerContainerInfo> CollectContainerAsync(
        IDockerClient client,
        ContainerListResponse c,
        CancellationToken ct)
    {
        var info = new DockerContainerInfo
        {
            Id      = c.ID.Length > 12 ? c.ID[..12] : c.ID,
            Name    = c.Names.FirstOrDefault()?.TrimStart('/') ?? string.Empty,
            Image   = c.Image,
            State   = c.State,
            Status  = c.Status,
            Ports   = c.Ports
                        .Where(p => p.PublicPort > 0)
                        .Select(p => $"{p.IP}:{p.PublicPort}->{p.PrivatePort}/{p.Type}")
                        .ToList(),
            StartedAt = c.Created == default ? null : c.Created.ToUniversalTime()
        };

        // Only fetch live stats for running containers
        if (c.State != "running") return info;

        try
        {
            ContainerStatsResponse? stats = null;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            await client.Containers.GetContainerStatsAsync(
                c.ID,
                new ContainerStatsParameters { Stream = false },
                new Progress<ContainerStatsResponse>(s => stats = s),
                cts.Token);

            if (stats != null)
                ApplyStats(info, stats);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read stats for container {name}", info.Name);
        }

        return info;
    }

    private static void ApplyStats(DockerContainerInfo info, ContainerStatsResponse s)
    {
        // CPU %
        var cpuDelta    = (double)(s.CPUStats.CPUUsage.TotalUsage - s.PreCPUStats.CPUUsage.TotalUsage);
        var systemDelta = (double)(s.CPUStats.SystemUsage         - s.PreCPUStats.SystemUsage);
        var onlineCpus  = s.CPUStats.OnlineCPUs > 0 ? s.CPUStats.OnlineCPUs : 1u;

        if (systemDelta > 0 && cpuDelta > 0)
            info.CpuPercent = Math.Round(cpuDelta / systemDelta * onlineCpus * 100.0, 2);

        // Memory
        // Subtract cache ("inactive_file") for accurate usage — same as Docker CLI
        ulong cache       = s.MemoryStats.Stats != null &&
                            s.MemoryStats.Stats.TryGetValue("inactive_file", out var cf) ? cf : 0;
        ulong usedMemory  = s.MemoryStats.Usage > cache ? s.MemoryStats.Usage - cache : s.MemoryStats.Usage;
        ulong memLimit    = s.MemoryStats.Limit > 0 ? s.MemoryStats.Limit : 1;

        info.MemoryUsedMB  = Math.Round(usedMemory / (1024.0 * 1024.0), 2);
        info.MemoryLimitMB = Math.Round(memLimit   / (1024.0 * 1024.0), 2);
        info.MemoryPercent = Math.Round((double)usedMemory / memLimit * 100.0, 2);

        // Network I/O
        if (s.Networks != null)
        {
            foreach (var net in s.Networks.Values)
            {
                info.NetworkInMB  += net.RxBytes / (1024.0 * 1024.0);
                info.NetworkOutMB += net.TxBytes / (1024.0 * 1024.0);
            }
            info.NetworkInMB  = Math.Round(info.NetworkInMB,  2);
            info.NetworkOutMB = Math.Round(info.NetworkOutMB, 2);
        }

        // Block I/O
        if (s.BlkioStats?.IoServiceBytesRecursive != null)
        {
            foreach (var blk in s.BlkioStats.IoServiceBytesRecursive)
            {
                if (blk.Op?.Equals("Read",  StringComparison.OrdinalIgnoreCase) == true)
                    info.BlockReadMB  += blk.Value / (1024.0 * 1024.0);
                if (blk.Op?.Equals("Write", StringComparison.OrdinalIgnoreCase) == true)
                    info.BlockWriteMB += blk.Value / (1024.0 * 1024.0);
            }
            info.BlockReadMB  = Math.Round(info.BlockReadMB,  2);
            info.BlockWriteMB = Math.Round(info.BlockWriteMB, 2);
        }
    }

    // ── Docker client factory ─────────────────────────────────────────────────

    private IDockerClient CreateDockerClient()
    {
        Uri uri = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? new Uri($"npipe://./pipe/{_settings.WindowsPipeName}")
            : new Uri($"unix://{_settings.UnixSocketPath}");

        return new DockerClientConfiguration(uri).CreateClient();
    }

    private static bool IsConnectionRefused(Exception ex)
        => ex is DockerApiException                                         ||
           ex is HttpRequestException hre && (
               hre.Message.Contains("Connection refused", StringComparison.OrdinalIgnoreCase) ||
               hre.Message.Contains("No such file",       StringComparison.OrdinalIgnoreCase) ||
               hre.Message.Contains("pipe",               StringComparison.OrdinalIgnoreCase)) ||
           ex is SocketException;

    // Needed for SocketException reference
    private sealed class SocketException : Exception { }
}
