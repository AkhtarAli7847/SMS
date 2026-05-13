using System.Net.Http.Json;
using System.Text.Json;
using ServerAgent.Configuration;
using ServerAgent.Models;
using Microsoft.Extensions.Http;

namespace ServerAgent.Services;

/// <summary>
/// POSTs a <see cref="ServerMetricsPayload"/> to the configured API endpoint.
/// Uses IHttpClientFactory (named client "MetricsApi") registered in Program.cs.
/// Retries up to AgentSettings.ApiSettings.RetryCount times with exponential back-off.
/// </summary>
public class MetricsApiService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ApiSettings _apiSettings;
    private readonly ILogger<MetricsApiService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy        = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition      = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented               = false
    };

    public MetricsApiService(
        IHttpClientFactory httpClientFactory,
        AgentSettings agentSettings,
        ILogger<MetricsApiService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _apiSettings       = agentSettings.ApiSettings;
        _logger            = logger;
    }

    // -------------------------------------------------------------------------

    public async Task SendAsync(ServerMetricsPayload payload, CancellationToken cancellationToken = default)
    {
        var endpoint = _apiSettings.MetricsEndpoint.TrimStart('/');
        int maxAttempts = Math.Max(1, _apiSettings.RetryCount);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var client = _httpClientFactory.CreateClient("MetricsApi");
                using var response = await client.PostAsJsonAsync(endpoint, payload, JsonOptions, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation(
                        "Metrics sent successfully [{hostname}] → HTTP {status}",
                        payload.Hostname, (int)response.StatusCode);
                    return;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "Metrics API returned HTTP {status} on attempt {attempt}/{max}. Body: {body}",
                    (int)response.StatusCode, attempt, maxAttempts, body);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to send metrics on attempt {attempt}/{max}", attempt, maxAttempts);
            }

            if (attempt < maxAttempts)
            {
                int delayMs = (int)Math.Pow(2, attempt) * 500; // 1s, 2s, 4s …
                await Task.Delay(delayMs, cancellationToken);
            }
        }

        _logger.LogError("Exhausted all {max} retry attempts sending metrics", maxAttempts);
    }
}
