namespace ServerAgent.Models;

public class WindowsServiceInfo
{
    /// <summary>Internal service name (e.g. "W3SVC").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Human-readable display name (e.g. "World Wide Web Publishing Service").</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Running | Stopped | StartPending | StopPending | ContinuePending | PausePending | Paused | Unknown</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Automatic | Manual | Disabled</summary>
    public string StartType { get; set; } = string.Empty;

    /// <summary>Path to the service executable.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>Short description of the service purpose.</summary>
    public string? Description { get; set; }
}
