namespace ServerAgent.Models;

public class EventLogEntry
{
    /// <summary>Numeric event identifier (e.g. 4625 = failed logon).</summary>
    public long EventId { get; set; }

    /// <summary>"Critical" | "Error" | "Warning" | "FailureAudit" | "SuccessAudit"</summary>
    public string Level { get; set; } = string.Empty;

    /// <summary>Event source / provider name.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Log name: "Application" | "System" | "Security"</summary>
    public string LogName { get; set; } = string.Empty;

    /// <summary>First 500 chars of the event message.</summary>
    public string Message { get; set; } = string.Empty;

    public DateTime TimeGenerated { get; set; }
    public string MachineName { get; set; } = string.Empty;
}
