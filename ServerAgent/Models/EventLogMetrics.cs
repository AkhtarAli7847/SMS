namespace ServerAgent.Models;

public class EventLogMetrics
{
    /// <summary>Recent critical / error / warning events across all configured logs.</summary>
    public List<EventLogEntry> Entries { get; set; } = [];

    // Summary counts for the lookback window
    public int CriticalCount     { get; set; }
    public int ErrorCount        { get; set; }
    public int WarningCount      { get; set; }

    /// <summary>Total number of EventID 4625 (failed logon) events in the lookback window.</summary>
    public int FailedLoginCount  { get; set; }

    /// <summary>
    /// Up to MaxEntriesPerLevel most-recent failed login events with caller details parsed
    /// from the Security log message (account name, workstation, source IP).
    /// </summary>
    public List<FailedLoginEvent> RecentFailedLogins { get; set; } = [];

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}

public class FailedLoginEvent
{
    public DateTime TimeGenerated     { get; set; }
    public string?  AccountName       { get; set; }
    public string?  WorkstationName   { get; set; }
    public string?  SourceIpAddress   { get; set; }
    public string?  LogonType         { get; set; }
}
