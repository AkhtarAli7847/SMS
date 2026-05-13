namespace ServerAgent.Models;

public class UserSessionInfo
{
    public string UserName   { get; set; } = string.Empty;
    public string Domain     { get; set; } = string.Empty;

    /// <summary>Console | RDP | Network | Batch | Service | Unknown</summary>
    public string SessionType { get; set; } = string.Empty;

    /// <summary>Active | Disconnected | Idle</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>UTC logon time. Null when unavailable.</summary>
    public DateTime? LogonTime { get; set; }

    /// <summary>Remote client IP address (populated for RDP sessions).</summary>
    public string? ClientAddress { get; set; }

    /// <summary>Session name, e.g. "Console", "RDP-Tcp#0".</summary>
    public string? SessionName { get; set; }
}
