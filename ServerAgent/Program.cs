using ServerAgent;
using ServerAgent.Collectors;
using ServerAgent.Configuration;
using ServerAgent.Services;

var builder = Host.CreateApplicationBuilder(args);

// ── Configuration ─────────────────────────────────────────────────────────────

var agentSettings = builder.Configuration
    .GetSection(AgentSettings.SectionName)
    .Get<AgentSettings>() ?? new AgentSettings();

builder.Services.AddSingleton(agentSettings);

// ── HTTP client for metrics API ───────────────────────────────────────────────

builder.Services.AddHttpClient("MetricsApi", client =>
{
    var api = agentSettings.ApiSettings;
    client.BaseAddress = new Uri(api.BaseUrl.TrimEnd('/') + "/");
    client.Timeout     = TimeSpan.FromSeconds(api.TimeoutSeconds);

    if (!string.IsNullOrWhiteSpace(api.ApiKey))
        client.DefaultRequestHeaders.Add("X-Api-Key", api.ApiKey);

    client.DefaultRequestHeaders.Add("User-Agent", "ServerAgent/1.0");
});

// ── Metrics API service ───────────────────────────────────────────────────────

builder.Services.AddSingleton<MetricsApiService>();

// ── Phase 1 collectors ────────────────────────────────────────────────────────
// Singletons: PerformanceCounter handles and previous-sample state must persist
// across collection cycles.

builder.Services.AddSingleton<CpuMetricsCollector>();
builder.Services.AddSingleton<MemoryMetricsCollector>();
builder.Services.AddSingleton<DiskMetricsCollector>();
builder.Services.AddSingleton<NetworkMetricsCollector>();
builder.Services.AddSingleton<SystemInfoCollector>();

// ── Phase 2 collectors ────────────────────────────────────────────────────────

builder.Services.AddSingleton<ProcessMetricsCollector>();
builder.Services.AddSingleton<WindowsServiceCollector>();
builder.Services.AddSingleton<IisAppPoolCollector>();
builder.Services.AddSingleton<ScheduledTaskCollector>();

// ── Phase 3 collectors ────────────────────────────────────────────────────────
// All stateless — transient would also work, but singletons keep logging context.

builder.Services.AddSingleton<EventLogCollector>();
builder.Services.AddSingleton<NetworkConnectionCollector>();
builder.Services.AddSingleton<UserSessionCollector>();
builder.Services.AddSingleton<DockerCollector>();
builder.Services.AddSingleton<SslCertificateCollector>();
builder.Services.AddSingleton<EndpointMonitorCollector>();

// ── Worker ────────────────────────────────────────────────────────────────────

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
