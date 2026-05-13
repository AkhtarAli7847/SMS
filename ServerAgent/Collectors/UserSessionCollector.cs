using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Collects currently logged-in user sessions.
///
/// Windows — WMI Win32_LogonSession + Win32_LoggedOnUser association.
///           RDP sessions identified by LogonType = 10 (RemoteInteractive).
///           Falls back to parsing 'query session' output if WMI fails.
///
/// Linux   — Parses output of the 'who' command.
/// </summary>
public class UserSessionCollector : IMetricsCollector<UserSessionMetrics>
{
    private readonly ILogger<UserSessionCollector> _logger;

    public UserSessionCollector(ILogger<UserSessionCollector> logger)
        => _logger = logger;

    // -------------------------------------------------------------------------

    public Task<UserSessionMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new UserSessionMetrics { CollectedAt = DateTime.UtcNow };

        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                CollectWindows(metrics);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
                     RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                CollectUnix(metrics);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect user session metrics");
        }

        metrics.TotalSessions       = metrics.Sessions.Count;
        metrics.InteractiveSessions = metrics.Sessions.Count(s => s.SessionType == "Console");
        metrics.RdpSessions         = metrics.Sessions.Count(s => s.SessionType == "RDP");

        return Task.FromResult(metrics);
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(UserSessionMetrics metrics)
    {
        // Primary: WMI logon session query
        bool wmiOk = false;
        try
        {
            wmiOk = CollectWindowsViaWmi(metrics);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WMI session query failed; falling back to query session");
        }

        if (!wmiOk)
            CollectWindowsViaQuerySession(metrics);
    }

    [SupportedOSPlatform("windows")]
    private bool CollectWindowsViaWmi(UserSessionMetrics metrics)
    {
#pragma warning disable CA1416
        // Enumerate active interactive logon sessions
        using var sessionSearcher = new System.Management.ManagementObjectSearcher(
            "SELECT LogonId, LogonType, StartTime FROM Win32_LogonSession " +
            "WHERE LogonType=2 OR LogonType=7 OR LogonType=10 OR LogonType=11");

        foreach (System.Management.ManagementObject session in sessionSearcher.Get())
        {
            var logonId   = session["LogonId"]?.ToString()  ?? string.Empty;
            var logonType = Convert.ToUInt32(session["LogonType"] ?? 2u);
            DateTime? startTime = null;

            if (session["StartTime"] is string startStr)
                startTime = System.Management.ManagementDateTimeConverter
                    .ToDateTime(startStr).ToUniversalTime();

            string sessionType = logonType switch
            {
                2  => "Console",
                7  => "Unlock",
                10 => "RDP",
                11 => "CachedConsole",
                _  => "Unknown"
            };

            // Find associated user account
            using var userQuery = new System.Management.ManagementObjectSearcher(
                $"ASSOCIATORS OF {{Win32_LogonSession.LogonId='{logonId}'}} " +
                "WHERE AssocClass=Win32_LoggedOnUser Role=Dependent");

            foreach (System.Management.ManagementObject user in userQuery.Get())
            {
                var domain   = user["Domain"]?.ToString() ?? string.Empty;
                var userName = user["Name"]?.ToString()   ?? string.Empty;

                // Skip machine accounts and SYSTEM
                if (string.IsNullOrWhiteSpace(userName) ||
                    userName.EndsWith('$')              ||
                    userName.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase))
                    continue;

                metrics.Sessions.Add(new UserSessionInfo
                {
                    UserName    = userName,
                    Domain      = domain,
                    SessionType = sessionType,
                    Status      = "Active",
                    LogonTime   = startTime
                });
            }
        }
#pragma warning restore CA1416
        return true;
    }

    [SupportedOSPlatform("windows")]
    private void CollectWindowsViaQuerySession(UserSessionMetrics metrics)
    {
        try
        {
            var psi = new ProcessStartInfo("query", "session")
            {
                RedirectStandardOutput = true,
                UseShellExecute        = false,
                CreateNoWindow         = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return;

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);

            // Parse lines like: ">console  username  1  Active  ..."
            foreach (var line in output.Split('\n').Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4) continue;

                bool isActive = line.StartsWith(">");
                var sessionName = parts[0].TrimStart('>');
                var userName    = parts.Length > 1 ? parts[1] : string.Empty;

                if (string.IsNullOrWhiteSpace(userName) ||
                    userName.Equals("services", StringComparison.OrdinalIgnoreCase))
                    continue;

                metrics.Sessions.Add(new UserSessionInfo
                {
                    UserName    = userName,
                    SessionName = sessionName,
                    SessionType = sessionName.StartsWith("rdp", StringComparison.OrdinalIgnoreCase)
                        ? "RDP" : "Console",
                    Status      = isActive ? "Active" : "Disconnected"
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "query session command failed");
        }
    }

    // ── Linux / macOS ─────────────────────────────────────────────────────────

    // Matches: username pts/0 2024-01-01 10:00 (192.168.1.1)
    //      or: username tty1  2024-01-01 10:00
    private static readonly Regex WhoLineRx = new(
        @"^(\S+)\s+(\S+)\s+(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})(?:\s+\(([^)]+)\))?",
        RegexOptions.Compiled);

    private void CollectUnix(UserSessionMetrics metrics)
    {
        try
        {
            var psi = new ProcessStartInfo("who")
            {
                RedirectStandardOutput = true,
                UseShellExecute        = false,
                CreateNoWindow         = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return;

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);

            foreach (var line in output.Split('\n'))
            {
                var m = WhoLineRx.Match(line.Trim());
                if (!m.Success) continue;

                var user     = m.Groups[1].Value;
                var tty      = m.Groups[2].Value;
                var timeStr  = m.Groups[3].Value;
                var clientIp = m.Groups[4].Success ? m.Groups[4].Value : null;

                DateTime.TryParse(timeStr, out var logonTime);

                metrics.Sessions.Add(new UserSessionInfo
                {
                    UserName      = user,
                    Domain        = string.Empty,
                    SessionName   = tty,
                    SessionType   = tty.StartsWith("pts") ? "SSH/Remote" : "Console",
                    Status        = "Active",
                    LogonTime     = logonTime == default ? null : logonTime.ToUniversalTime(),
                    ClientAddress = clientIp
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to run 'who' command");
        }
    }
}
