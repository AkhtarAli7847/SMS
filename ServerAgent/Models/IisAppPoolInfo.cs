namespace ServerAgent.Models;

public class IisAppPoolInfo
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Started | Stopped | Starting | Stopping | Unknown</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Managed runtime version, e.g. "v4.0" or "" (no managed code).</summary>
    public string ManagedRuntimeVersion { get; set; } = string.Empty;

    /// <summary>Integrated | Classic</summary>
    public string PipelineMode { get; set; } = string.Empty;

    public bool Enable32BitAppOnWin64 { get; set; }
}
