namespace ServerAgent.Models;

public class EndpointCheckInfo
{
    /// <summary>Friendly name from config (e.g. "Main Website").</summary>
    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public bool IsUp { get; set; }

    public int? HttpStatusCode { get; set; }

    /// <summary>End-to-end response time in milliseconds.</summary>
    public double ResponseTimeMs { get; set; }

    /// <summary>"Up" | "Down" | "Timeout" | "Error"</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Populated when Status is "Error" or "Down".</summary>
    public string? ErrorMessage { get; set; }

    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
}
