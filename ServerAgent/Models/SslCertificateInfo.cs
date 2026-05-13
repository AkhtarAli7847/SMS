namespace ServerAgent.Models;

public class SslCertificateInfo
{
    public string Url { get; set; } = string.Empty;

    /// <summary>Certificate subject common name.</summary>
    public string? CommonName { get; set; }

    public string? Issuer      { get; set; }
    public string? Thumbprint  { get; set; }

    public DateTime? ValidFrom   { get; set; }
    public DateTime? ExpiryDate  { get; set; }

    /// <summary>Days until certificate expires. Negative means already expired.</summary>
    public int? DaysUntilExpiry { get; set; }

    /// <summary>"Valid" | "ExpiringSoon" | "Expired" | "Error"</summary>
    public string CertStatus { get; set; } = string.Empty;

    /// <summary>Populated when CertStatus is "Error".</summary>
    public string? ErrorMessage { get; set; }

    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
}
