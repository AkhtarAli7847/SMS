using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Checks TLS certificate validity and expiry for configured HTTPS endpoints.
/// Uses a custom HttpClientHandler callback to intercept the server certificate
/// without disrupting the TLS handshake.
///
/// Each endpoint gets its own short-lived HttpClient so timeout and cert capture
/// are isolated. Certificates are read from the first successful response;
/// redirects are followed before the cert is captured.
/// </summary>
public class SslCertificateCollector : IMetricsCollector<SslCertificateMetrics>
{
    private readonly ILogger<SslCertificateCollector> _logger;
    private readonly List<SslEndpointConfig> _endpoints;

    public SslCertificateCollector(ILogger<SslCertificateCollector> logger, AgentSettings settings)
    {
        _logger    = logger;
        _endpoints = settings.Phase3Settings.SslEndpoints;
    }

    // -------------------------------------------------------------------------

    public async Task<SslCertificateMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new SslCertificateMetrics { CollectedAt = DateTime.UtcNow };

        if (_endpoints.Count == 0)
            return metrics;

        var tasks = _endpoints.Select(ep => CheckEndpointAsync(ep, cancellationToken));
        metrics.Certificates = [.. await Task.WhenAll(tasks)];

        metrics.ValidCount        = metrics.Certificates.Count(c => c.CertStatus == "Valid");
        metrics.ExpiringSoonCount = metrics.Certificates.Count(c => c.CertStatus == "ExpiringSoon");
        metrics.ExpiredCount      = metrics.Certificates.Count(c => c.CertStatus == "Expired");
        metrics.ErrorCount        = metrics.Certificates.Count(c => c.CertStatus == "Error");

        return metrics;
    }

    // ── Per-endpoint check ────────────────────────────────────────────────────

    private async Task<SslCertificateInfo> CheckEndpointAsync(
        SslEndpointConfig config,
        CancellationToken ct)
    {
        var result = new SslCertificateInfo
        {
            Url       = config.Url,
            CheckedAt = DateTime.UtcNow
        };

        // Only HTTPS makes sense for cert monitoring
        if (!config.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            result.CertStatus    = "Error";
            result.ErrorMessage  = "URL must use HTTPS scheme for certificate monitoring";
            return result;
        }

        X509Certificate2? capturedCert = null;

        try
        {
            var handler = new HttpClientHandler
            {
                // Accept any cert so we can inspect it even if it's already expired
                ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                {
                    if (cert != null)
                        capturedCert = new X509Certificate2(cert);
                    return true;
                },
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5
            };

            using var httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds)
            };

            // Only need headers — avoid downloading a large body
            using var request = new HttpRequestMessage(HttpMethod.Head, config.Url);
            try
            {
                await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException)
            {
                // Cert might still be captured even if the request fails (e.g. expired cert)
                if (capturedCert == null) throw;
            }

            if (capturedCert == null)
            {
                result.CertStatus   = "Error";
                result.ErrorMessage = "No certificate returned by server";
                return result;
            }

            // ── Populate cert info ────────────────────────────────────────────

            var expiry    = capturedCert.NotAfter.ToUniversalTime();
            var validFrom = capturedCert.NotBefore.ToUniversalTime();
            var daysLeft  = (int)(expiry - DateTime.UtcNow).TotalDays;

            result.CommonName      = GetCommonName(capturedCert);
            result.Issuer          = capturedCert.Issuer;
            result.Thumbprint      = capturedCert.Thumbprint;
            result.ValidFrom       = validFrom;
            result.ExpiryDate      = expiry;
            result.DaysUntilExpiry = daysLeft;

            result.CertStatus = daysLeft < 0                    ? "Expired"
                              : daysLeft < config.WarnDaysBeforeExpiry ? "ExpiringSoon"
                              :                                   "Valid";
        }
        catch (TaskCanceledException)
        {
            result.CertStatus   = "Error";
            result.ErrorMessage = $"Request timed out after {config.TimeoutSeconds}s";
        }
        catch (Exception ex)
        {
            result.CertStatus   = "Error";
            result.ErrorMessage = ex.Message;
            _logger.LogDebug(ex, "SSL check failed for {url}", config.Url);
        }

        return result;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string? GetCommonName(X509Certificate2 cert)
    {
        // Extract CN= value from Subject string
        foreach (var part in cert.Subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return trimmed[3..].Trim();
        }
        return cert.Subject;
    }
}
