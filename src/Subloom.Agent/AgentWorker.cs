using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Subloom.Transport;

namespace Subloom.Agent;

internal sealed class AgentWorker(PublicHttp http, Limits limits, ILogger<AgentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Agent 启动，版本 {Version}", BuildVersion.Informational);
        var token = Environment.GetEnvironmentVariable("AGENT_TOKEN");
        if (!Uri.TryCreate(Environment.GetEnvironmentVariable("SERVER_URL"), UriKind.Absolute, out var server) ||
            !(server.Scheme == "https" || server.Scheme == "http" && (server.IsLoopback ||
                System.Net.IPAddress.TryParse(server.IdnHost, out var ip) && Registration.IsLocal(ip))) || string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("请配置 SERVER_URL 和 AGENT_TOKEN，HTTP 仅限本机或内网 IP");
        var retry = 1;
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var hub = new HubConnectionBuilder().WithUrl(new Uri(server, "/hub/agent"),
                o => o.Headers["Authorization"] = "Bearer " + token).AddMessagePackProtocol().Build();
            using var closed = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var jobs = new ConcurrentDictionary<Guid, CancellationTokenSource>();
            hub.Closed += _ => { closed.Cancel(); return Task.CompletedTask; };
            hub.On<Guid>("Cancel", id => { if (jobs.TryGetValue(id, out var cts)) cts.Cancel(); });
            hub.On("Ping", () => true);
            hub.On<Fetch, FetchResult>("Fetch", async job =>
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
                jobs[job.RequestId] = cts;
                try { return await http.SendAsync(job, cts.Token); }
                finally { jobs.TryRemove(job.RequestId, out _); }
            });
            try
            {
                await hub.StartAsync(closed.Token);
                await hub.InvokeAsync("Register", new Registration(Registration.Current, BuildVersion.Display,
                    limits.Capacity), closed.Token);
                logger.LogInformation("出口已连接");
                retry = 1;
                var latency = 0;
                while (!closed.IsCancellationRequested)
                {
                    var watch = Stopwatch.StartNew();
                    await hub.InvokeAsync("Heartbeat", latency, closed.Token);
                    latency = (int)watch.ElapsedMilliseconds;
                    await Task.Delay(TimeSpan.FromSeconds(15), closed.Token);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("出口断开，{Seconds} 秒后重连，原因 {Reason}", retry, ex.GetType().Name);
            }
            finally
            {
                await closed.CancelAsync();
                await hub.StopAsync(CancellationToken.None);
            }
            await Task.Delay(TimeSpan.FromSeconds(retry), stoppingToken);
            retry = Math.Min(retry * 2, 60);
        }
    }
}
