namespace ServerAgent.Models;

public class UserSessionMetrics
{
    public List<UserSessionInfo> Sessions { get; set; } = [];

    public int TotalSessions       { get; set; }
    public int InteractiveSessions { get; set; }
    public int RdpSessions         { get; set; }

    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
}
