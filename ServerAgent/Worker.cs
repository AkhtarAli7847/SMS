using ServerAgent.Collectors;
using ServerAgent.Configuration;
using ServerAgent.Models;
using ServerAgent.Services;

namespace ServerAgent;

/// <summary>
/// Background worker that runs on a configurable interval.
/// Each cycle: collects all enabled metrics (Phase 1 + 2 + 3) → bundles → POSTs to API.
/// All collectors run concurrently via Task.WhenAll; the wall-clock cost of a cycle
/// equals the slowest individual collector, not the sum of all of them.
/// </summary>
public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly AgentSettings _settings;
    private readonly MetricsApiService _apiService;

    // ── Phase 1 ───────────────────────────────────────────────────────────────
    private readonly CpuMetricsCollector     _cpu;
    private readonly MemoryMetricsCollector  _memory;
    private readonly DiskMetricsCollector    _disk;
    private readonly NetworkMetricsCollector _network;
    private readonly SystemInfoCollector     _system;

    // ── Phase 2 ───────────────────────────────────────────────────────────────
    private readonly ProcessMetricsCollector  _processes;
    private readonly WindowsServiceCollector  _services;
    private readonly IisAppPoolCollector      _iis;
    private readonly ScheduledTaskCollector   _tasks;

    // ── Phase 3 ───────────────────────────────────────────────────────────────
    private readonly EventLogCollector          _eventLogs;
    private readonly NetworkConnectionCollector _netConnections;
    private readonly UserSessionCollector       _userSessions;
    private readonly DockerCollector            _docker;
    private readonly SslCertificateCollector    _ssl;
    private readonly EndpointMonitorCollector   _endpoints;

    private readonly string _agentId;

    public Worker(
        ILogger<Worker> logger,
        AgentSettings settings,
        MetricsApiService apiService,
        // Phase 1
        CpuMetricsCollector cpu,
        MemoryMetricsCollector memory,
        DiskMetricsCollector disk,
        NetworkMetricsCollector network,
        SystemInfoCollector system,
        // Phase 2
        ProcessMetricsCollector processes,
        WindowsServiceCollector services,
        IisAppPoolCollector iis,
        ScheduledTaskCollector tasks,
        // Phase 3
        EventLogCollector eventLogs,
        NetworkConnectionCollector netConnections,
        UserSessionCollector userSessions,
        DockerCollector docker,
        SslCertificateCollector ssl,
        EndpointMonitorCollector endpoints)
    {
        _logger     = logger;
        _settings   = settings;
        _apiService = apiService;

        _cpu      = cpu;
        _memory   = memory;
        _disk     = disk;
        _network  = network;
        _system   = system;

        _processes = processes;
        _services  = services;
        _iis       = iis;
        _tasks     = tasks;

        _eventLogs      = eventLogs;
        _netConnections = netConnections;
        _userSessions   = userSessions;
        _docker         = docker;
        _ssl            = ssl;
        _endpoints      = endpoints;

        _agentId = string.IsNullOrWhiteSpace(settings.AgentId)
            ? Environment.MachineName
            : settings.AgentId;
    }

    // ── Main loop ─────────────────────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "ServerAgent starting. AgentId={id}, Interval={interval}s",
            _agentId, _settings.CollectionIntervalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            var cycleStart = DateTimeOffset.UtcNow;
            _logger.LogDebug("Collection cycle starting at {time}", cycleStart);

            try
            {
                var payload = await CollectAllAsync(stoppingToken);
                await _apiService.SendAsync(payload, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in collection cycle");
            }

            var elapsed     = DateTimeOffset.UtcNow - cycleStart;
            var intervalMs  = _settings.CollectionIntervalSeconds * 1000;
            var remainingMs = intervalMs - (int)elapsed.TotalMilliseconds;

            if (remainingMs > 0)
            {
                try { await Task.Delay(remainingMs, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }

        _logger.LogInformation("ServerAgent stopped.");
    }

    // ── Collection orchestration ──────────────────────────────────────────────

    private async Task<ServerMetricsPayload> CollectAllAsync(CancellationToken ct)
    {
        var p1 = _settings.MetricsSettings;
        var p2 = _settings.Phase2Settings;
        var p3 = _settings.Phase3Settings;

        var payload = new ServerMetricsPayload
        {
            AgentId     = _agentId,
            Hostname    = Environment.MachineName,
            CollectedAt = DateTime.UtcNow
        };

        // ── Start all collector tasks ─────────────────────────────────────────
        // Phase 1
        var cpuTask  = p1.EnableCpu     ? _cpu.CollectAsync(ct)     : null;
        var memTask  = p1.EnableMemory  ? _memory.CollectAsync(ct)  : null;
        var diskTask = p1.EnableDisk    ? _disk.CollectAsync(ct)    : null;
        var netTask  = p1.EnableNetwork ? _network.CollectAsync(ct) : null;
        var sysTask  = p1.EnableSystem  ? _system.CollectAsync(ct)  : null;

        // Phase 2
        var procTask = p2.EnableProcessMonitoring ? _processes.CollectAsync(ct) : null;
        var svcTask  = p2.EnableWindowsServices   ? _services.CollectAsync(ct)  : null;
        var iisTask  = p2.EnableIisAppPools       ? _iis.CollectAsync(ct)       : null;
        var tskTask  = p2.EnableScheduledTasks    ? _tasks.CollectAsync(ct)     : null;

        // Phase 3
        var evtTask  = p3.EnableEventLogs          ? _eventLogs.CollectAsync(ct)      : null;
        var connTask = p3.EnableNetworkConnections ? _netConnections.CollectAsync(ct) : null;
        var usrTask  = p3.EnableUserSessions       ? _userSessions.CollectAsync(ct)   : null;
        var dckTask  = p3.EnableDocker             ? _docker.CollectAsync(ct)         : null;
        var sslTask  = p3.EnableSslMonitoring      ? _ssl.CollectAsync(ct)            : null;
        var epTask   = p3.EnableEndpointMonitoring ? _endpoints.CollectAsync(ct)      : null;

        // ── Wait for all concurrently ─────────────────────────────────────────
        var allTasks = new List<Task>();
        void Add(Task? t) { if (t != null) allTasks.Add(t); }

        Add(cpuTask); Add(memTask); Add(diskTask); Add(netTask); Add(sysTask);
        Add(procTask); Add(svcTask); Add(iisTask); Add(tskTask);
        Add(evtTask); Add(connTask); Add(usrTask); Add(dckTask); Add(sslTask); Add(epTask);

        await Task.WhenAll(allTasks);

        // ── Phase 1 ───────────────────────────────────────────────────────────
        payload.Cpu     = cpuTask  != null ? await cpuTask  : null;
        payload.Memory  = memTask  != null ? await memTask  : null;
        payload.Disk    = diskTask != null ? await diskTask : null;
        payload.Network = netTask  != null ? await netTask  : null;
        payload.System  = sysTask  != null ? await sysTask  : null;

        // ── Phase 2 ───────────────────────────────────────────────────────────
        payload.Processes       = procTask != null ? await procTask : null;
        payload.WindowsServices = svcTask  != null ? await svcTask  : null;
        payload.IisAppPools     = iisTask  != null ? await iisTask  : null;
        payload.ScheduledTasks  = tskTask  != null ? await tskTask  : null;

        // ── Phase 3 ───────────────────────────────────────────────────────────
        payload.EventLogs          = evtTask  != null ? await evtTask  : null;
        payload.NetworkConnections = connTask != null ? await connTask : null;
        payload.UserSessions       = usrTask  != null ? await usrTask  : null;
        payload.Docker             = dckTask  != null ? await dckTask  : null;
        payload.SslCertificates    = sslTask  != null ? await sslTask  : null;
        payload.Endpoints          = epTask   != null ? await epTask   : null;

        LogSummary(payload);
        return payload;
    }

    // ── Summary log ──────────────────────────────────────────────────────────

    private void LogSummary(ServerMetricsPayload p)
    {
        _logger.LogInformation(
            "Cycle complete — " +
            "CPU:{cpu}% RAM:{ram}% | " +
            "Procs:{procs} Svcs:{svcRun}/{svcTotal} | " +
            "Events E:{err} W:{warn} FailedLogins:{fl} | " +
            "Conns:{conn} Listeners:{listen} | " +
            "Sessions:{sess} | Docker:{dck} running | " +
            "SSL:{sslOk}ok/{sslWarn}warn/{sslExp}exp | " +
            "Endpoints:{epUp}/{epTotal} up",
            p.Cpu?.TotalUsagePercent,
            p.Memory?.UsagePercent,
            p.Processes?.TotalProcessCount,
            p.WindowsServices?.RunningCount,
            p.WindowsServices?.Services.Count,
            p.EventLogs?.ErrorCount,
            p.EventLogs?.WarningCount,
            p.EventLogs?.FailedLoginCount,
            p.NetworkConnections?.TotalEstablished,
            p.NetworkConnections?.TotalListeners,
            p.UserSessions?.TotalSessions,
            p.Docker?.RunningContainers,
            p.SslCertificates?.ValidCount,
            p.SslCertificates?.ExpiringSoonCount,
            p.SslCertificates?.ExpiredCount,
            p.Endpoints?.UpCount,
            p.Endpoints?.TotalChecked);
    }
}
