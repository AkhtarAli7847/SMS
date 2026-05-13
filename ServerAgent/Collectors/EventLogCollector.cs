using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using ServerAgent.Configuration;
using ServerAgent.Models;

namespace ServerAgent.Collectors;

/// <summary>
/// Reads Windows Event Logs for Critical/Error/Warning events and failed login attempts.
/// Windows-only — returns an empty result on Linux/macOS.
///
/// Reading the Security log requires the agent to run as Administrator or be a member of
/// the "Event Log Readers" group. Access errors are handled gracefully per-log.
///
/// Uses System.Diagnostics.EventLog. Iterates in reverse (newest-first) and stops once
/// events fall outside the lookback window — safe on large logs.
/// </summary>
public class EventLogCollector : IMetricsCollector<EventLogMetrics>
{
    private readonly ILogger<EventLogCollector> _logger;
    private readonly EventLogSettings _settings;

    // Patterns to extract failed-logon details from EventID 4625 message body
    private static readonly Regex AccountNameRx   = new(@"Account Name:\s+(\S+)",   RegexOptions.Compiled);
    private static readonly Regex WorkstationRx   = new(@"Workstation Name:\s+(\S+)", RegexOptions.Compiled);
    private static readonly Regex SourceAddressRx = new(@"Source Network Address:\s+(\S+)", RegexOptions.Compiled);
    private static readonly Regex LogonTypeRx     = new(@"Logon Type:\s+(\d+)", RegexOptions.Compiled);

    private static readonly Dictionary<string, string> LogonTypeMap = new()
    {
        ["2"]  = "Interactive",
        ["3"]  = "Network",
        ["4"]  = "Batch",
        ["5"]  = "Service",
        ["7"]  = "Unlock",
        ["8"]  = "NetworkCleartext",
        ["10"] = "RemoteInteractive (RDP)",
        ["11"] = "CachedInteractive"
    };

    public EventLogCollector(ILogger<EventLogCollector> logger, AgentSettings settings)
    {
        _logger   = logger;
        _settings = settings.Phase3Settings.EventLog;
    }

    // -------------------------------------------------------------------------

    public Task<EventLogMetrics> CollectAsync(CancellationToken cancellationToken = default)
    {
        var metrics = new EventLogMetrics { CollectedAt = DateTime.UtcNow };

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _logger.LogDebug("EventLogCollector: not running on Windows — skipping");
            return Task.FromResult(metrics);
        }

        CollectWindows(metrics);
        return Task.FromResult(metrics);
    }

    // ── Windows ──────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private void CollectWindows(EventLogMetrics metrics)
    {
        var cutoff = DateTime.Now.AddHours(-_settings.LookbackHours);

        foreach (var logName in _settings.Logs)
        {
            try
            {
                ReadLog(logName, cutoff, metrics);
            }
            catch (System.Security.SecurityException)
            {
                _logger.LogDebug(
                    "Access denied reading '{log}' event log (run as Administrator or add to Event Log Readers group)",
                    logName);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read '{log}' event log", logName);
            }
        }

        // Summary counts
        metrics.CriticalCount    = metrics.Entries.Count(e => e.Level == "Critical");
        metrics.ErrorCount       = metrics.Entries.Count(e => e.Level == "Error");
        metrics.WarningCount     = metrics.Entries.Count(e => e.Level == "Warning");
    }

    [SupportedOSPlatform("windows")]
    private void ReadLog(string logName, DateTime cutoff, EventLogMetrics metrics)
    {
        using var log = new System.Diagnostics.EventLog(logName);

        int totalEntries = log.Entries.Count;
        int critCount = 0, errCount = 0, warnCount = 0;
        int maxPerLevel = _settings.MaxEntriesPerLevel;

        // Iterate newest-first; stop once we pass the lookback window
        for (int i = totalEntries - 1; i >= 0; i--)
        {
            System.Diagnostics.EventLogEntry raw;
            try { raw = log.Entries[i]; }
            catch { continue; }

            if (raw.TimeGenerated < cutoff) break;

            var (level, include) = ClassifyEntry(raw);
            if (!include) continue;

            // Per-level cap
            bool underCap = level switch
            {
                "Critical"     => ++critCount <= maxPerLevel,
                "Error"        => ++errCount  <= maxPerLevel,
                "Warning"      => ++warnCount <= maxPerLevel,
                "FailureAudit" => true,   // always capture FailureAudit for failed-login analysis
                _              => false
            };
            if (!underCap) continue;

            var entry = new EventLogEntry
            {
                EventId       = raw.EventID & 0xFFFF,
                Level         = level,
                Source        = raw.Source,
                LogName       = logName,
                Message       = TruncateMessage(raw.Message, 500),
                TimeGenerated = raw.TimeGenerated.ToUniversalTime(),
                MachineName   = raw.MachineName
            };

            metrics.Entries.Add(entry);

            // Failed login detection (Security log EventID 4625)
            if (logName.Equals("Security", StringComparison.OrdinalIgnoreCase) &&
                entry.EventId == 4625)
            {
                metrics.FailedLoginCount++;
                if (metrics.RecentFailedLogins.Count < maxPerLevel)
                    metrics.RecentFailedLogins.Add(ParseFailedLogin(raw));
            }
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    [SupportedOSPlatform("windows")]
    private static (string level, bool include) ClassifyEntry(System.Diagnostics.EventLogEntry e)
        => e.EntryType switch
        {
            System.Diagnostics.EventLogEntryType.Error       => ("Error",        true),
            System.Diagnostics.EventLogEntryType.Warning     => ("Warning",      true),
            System.Diagnostics.EventLogEntryType.FailureAudit => ("FailureAudit", true),
            _                                                 => (string.Empty,   false)
        };

    [SupportedOSPlatform("windows")]
    private static FailedLoginEvent ParseFailedLogin(System.Diagnostics.EventLogEntry raw)
    {
        var msg = raw.Message ?? string.Empty;

        // Account Name appears twice in 4625 — second occurrence is the target account
        var accountMatches = AccountNameRx.Matches(msg);
        var accountName    = accountMatches.Count >= 2
            ? accountMatches[1].Groups[1].Value
            : accountMatches.Count == 1
                ? accountMatches[0].Groups[1].Value
                : null;

        var workstation = NullIfDash(WorkstationRx.Match(msg).Groups[1].Value);
        var sourceIp    = NullIfDash(SourceAddressRx.Match(msg).Groups[1].Value);

        var logonTypeCode = LogonTypeRx.Match(msg).Groups[1].Value;
        var logonType = LogonTypeMap.TryGetValue(logonTypeCode, out var lt) ? lt : logonTypeCode;

        return new FailedLoginEvent
        {
            TimeGenerated   = raw.TimeGenerated.ToUniversalTime(),
            AccountName     = NullIfDash(accountName),
            WorkstationName = workstation,
            SourceIpAddress = sourceIp,
            LogonType       = string.IsNullOrEmpty(logonType) ? null : logonType
        };
    }

    private static string TruncateMessage(string msg, int maxLen)
        => msg.Length <= maxLen ? msg : msg[..maxLen] + "…";

    private static string? NullIfDash(string? s)
        => string.IsNullOrWhiteSpace(s) || s == "-" || s == @"-\-" ? null : s;
}
