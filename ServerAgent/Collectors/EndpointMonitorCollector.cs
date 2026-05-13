using System.Diagnostics;
using System.Net.Http;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Performs HTTP uptime checks against configured endpoints.
/// Each check is a HEAD request (falling back to GET if HEAD is not allowed).
/// Measures end-to-end response time including DNS + connection + TLS + first-byte.
///
/// All checks run concurrently. Each endpoint uses an independent HttpClient
/// with its own timeout so one slow endpoint does not block others.
/// </summary>
public class EndpointMonitorCollector : IMetricsCollector<EndpointMetrics>
{
    private readonly ILogger<EndpointMonitorCollector> _logger;
    private readonly List<EndpointConfig> _endpoints;

    public EndpointMonitorCollector(ILogger<EndpointMonitorCollector> logger, AgentSettings settings)
    {
        _logger    = logger;
        _endpoints = settings.Phase3Settings.MonitoredEndpoints;
    }

    // -------------------------------------------------------------------------

    public async Task<EndpointMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new EndpointMetrics { CollectedAt = DateTime.UtcNow };

        if (_endpoints.Count == 0)
            return metrics;

        var tasks = _endpoints.Select(ep => CheckEndpointAsync(ep, cancellationToken));
        metrics.Checks = [.. await Task.WhenAll(tasks)];

        metrics.TotalChecked = metrics.Checks.Count;
        metrics.UpCount      = metrics.Checks.Count(c => c.IsUp);
        metrics.DownCount    = metrics.Checks.Count(c => !c.IsUp);

        var upTimes = metrics.Checks
            .Where(c => c.IsUp && c.ResponseTimeMs > 0)
            .Select(c => c.ResponseTimeMs)
            .ToList();

        metrics.AverageResponseTimeMs = upTimes.Count > 0
            ? Math.Round(upTimes.Average(), 1)
            : 0;

        return metrics;
    }

    // ── Per-endpoint check ────────────────────────────────────────────────────

    private async Task<EndpointCheckInfo> CheckEndpointAsync(
        EndpointConfig config,
        CancellationToken ct)
    {
        var result = new EndpointCheckInfo
        {
            Name      = string.IsNullOrWhiteSpace(config.Name) ? config.Url : config.Name,
            Url       = config.Url,
            CheckedAt = DateTime.UtcNow
        };

        var sw = Stopwatch.StartNew();

        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = true };
            using var httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds)
            };

            var method  = new HttpMethod(config.Method.ToUpperInvariant());
            using var request = new HttpRequestMessage(method, config.Url);

            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException ex)
                when (ex.Message.Contains("405") ||
                      ex.Message.Contains("Method Not Allowed",
                          StringComparison.OrdinalIgnoreCase))
            {
                // Fallback from HEAD to GET if server rejects HEAD
                using var getRequest = new HttpRequestMessage(HttpMethod.Get, config.Url);
                response = await httpClient.SendAsync(
                    getRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            }

            sw.Stop();
            result.ResponseTimeMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            result.HttpStatusCode  = (int)response.StatusCode;
            result.IsUp            = (int)response.StatusCode == config.ExpectedStatusCode;
            result.Status          = result.IsUp ? "Up" : "Down";

            if (!result.IsUp)
                result.ErrorMessage =
                    $"Expected HTTP {config.ExpectedStatusCode}, got {(int)response.StatusCode}";
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            result.ResponseTimeMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            result.IsUp           = false;
            result.Status         = "Timeout";
            result.ErrorMessage   = $"Request timed out after {config.TimeoutSeconds}s";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result.Status = "Cancelled";
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.ResponseTimeMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            result.IsUp           = false;
            result.Status         = "Error";
            result.ErrorMessage   = ex.Message;
            _logger.LogDebug(ex, "Endpoint check failed for {url}", config.Url);
        }

        return result;
    }
}
