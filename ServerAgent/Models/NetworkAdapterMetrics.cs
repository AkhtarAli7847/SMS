namespace ServerAgent.Models;

public class NetworkAdapterMetrics
{
    public string Name { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public List<string> IpAddresses { get; set; } = [];
    public bool IsUp { get; set; }

    public long TotalBytesSent { get; set; }
    public long TotalBytesReceived { get; set; }

    /// <summary>Upload speed in Mbps over the sample interval.</summary>
    public double UploadSpeedMbps { get; set; }

    /// <summary>Download speed in Mbps over the sample interval.</summary>
    public double DownloadSpeedMbps { get; set; }
}
