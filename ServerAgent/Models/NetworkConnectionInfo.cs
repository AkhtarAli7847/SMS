namespace ServerAgent.Models;

public class NetworkConnectionInfo
{
    /// <summary>"TCP" or "UDP"</summary>
    public string Protocol { get; set; } = string.Empty;

    public string LocalAddress  { get; set; } = string.Empty;
    public int    LocalPort     { get; set; }
    public string RemoteAddress { get; set; } = string.Empty;
    public int    RemotePort    { get; set; }

    /// <summary>
    /// TCP state: Established | Listen | TimeWait | CloseWait | SynSent | SynReceived | etc.
    /// UDP entries always show "Listen".
    /// </summary>
    public string State { get; set; } = string.Empty;
}
