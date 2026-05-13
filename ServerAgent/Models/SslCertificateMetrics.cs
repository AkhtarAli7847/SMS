namespace ServerAgent.Models;

public class SslCertificateMetrics
{
    public List<SslCertificateInfo> Certificates { get; set; } = [];

    public int ValidCount         { get; set; }
    public int ExpiringSoonCount  { get; set; }
    public int ExpiredCount       { get; set; }
    public int ErrorCount         { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
