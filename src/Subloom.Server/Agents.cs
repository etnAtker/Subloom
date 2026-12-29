using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Subloom.Contracts;

namespace Subloom.Server;

public sealed record LiveAgent(string Connection, int Capacity, Action Abort)
{
    public int Latency { get; set; }
    public SemaphoreSlim Slots { get; } = new(Capacity);
}

public sealed class Connections
{
    public ConcurrentDictionary<Guid, LiveAgent> Online { get; } = new();
    public void Remove(Guid id)
    {
        if (Online.TryRemove(id, out var old)) old.Abort();
    }
}

public sealed class AgentHub(SubloomDbContext db, Connections connections, Limits limits, ILogger<AgentHub> logger) : Hub
{
    internal static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext()!;
        var auth = http.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ") || (!http.Request.IsHttps &&
            !(http.Connection.RemoteIpAddress is IPAddress ip && Registration.IsLocal(ip))))
        {
            Context.Abort();
            return;
        }
        var hash = Hash(auth[7..]);
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Enabled && a.TokenHash == hash);
        if (agent == null) { Context.Abort(); return; }
        Context.Items["id"] = agent.Id;
        Context.Items["hash"] = hash;
        await base.OnConnectedAsync();
    }

    public async Task Register(Registration registration)
    {
        if (registration.Protocol != Registration.Current || registration.Capacity < 1 || Context.Items["id"] is not Guid id)
            throw new HubException("协议或身份无效");
        var agent = await db.Agents.FindAsync(id);
        if (agent is not { Enabled: true } || agent.TokenHash != (string?)Context.Items["hash"])
            throw new HubException("凭据已失效");
        var live = new LiveAgent(Context.ConnectionId, Math.Min(limits.Capacity, registration.Capacity), Context.Abort);
        while (!connections.Online.TryAdd(id, live))
        {
            if (!connections.Online.TryGetValue(id, out var old) || !connections.Online.TryUpdate(id, live, old)) continue;
            if (old.Connection != live.Connection) old.Abort();
            break;
        }
        logger.LogInformation("Agent {Agent} 已连接，并发上限 {Capacity}", id, live.Capacity);
        agent.Version = registration.Version;
        agent.LastSeen = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await db.Resources.Where(r => r.Enabled && r.AgentId == id && r.RetryOnConnect)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.NextFetchAt, DateTime.UtcNow)
                .SetProperty(x => x.RetryOnConnect, false));
    }

    public async Task Heartbeat(int latency)
    {
        if (Context.Items["id"] is not Guid id || !connections.Online.TryGetValue(id, out var live)
            || live.Connection != Context.ConnectionId) { Context.Abort(); return; }
        live.Latency = latency;
        await db.Agents.Where(a => a.Id == id).ExecuteUpdateAsync(u => u.SetProperty(a => a.LastSeen, DateTime.UtcNow));
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items["id"] is Guid id && connections.Online.TryGetValue(id, out var live) &&
            live.Connection == Context.ConnectionId && connections.Online.TryRemove(new(id, live)))
            logger.LogInformation("Agent {Agent} 已断开", id);
        return base.OnDisconnectedAsync(exception);
    }
}

public interface IOutlet
{
    Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct);
}

public sealed class Outlet(PublicHttp direct, Connections connections, IHubContext<AgentHub> hub, Limits limits) : IOutlet
{
    public async Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct)
    {
        if (agentId == null) return await direct.SendAsync(job, ct);
        FetchResult Offline() => new(job.RequestId, 0, [], [], 0, FetchError.Offline);
        if (!connections.Online.TryGetValue(agentId.Value, out var live)) return Offline();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await live.Slots.WaitAsync(ct);
        try
        {
            if (!connections.Online.TryGetValue(agentId.Value, out var current) || current != live) return Offline();
            var client = hub.Clients.Client(live.Connection);
            job = job with { Deadline = DateTime.UtcNow.AddSeconds(limits.Timeout) };
            timeout.CancelAfter(TimeSpan.FromSeconds(limits.Timeout));
            var result = await client.InvokeAsync<FetchResult>("Fetch", job, timeout.Token);
            if (!connections.Online.TryGetValue(agentId.Value, out current) || current != live
                || result.RequestId != job.RequestId || result.Body.Length > job.MaxBytes || timeout.IsCancellationRequested)
                return Offline();
            return result;
        }
        catch (OperationCanceledException)
        {
            await hub.Clients.Client(live.Connection).SendAsync("Cancel", job.RequestId, CancellationToken.None);
            return new(job.RequestId, 0, [], [], 0, FetchError.AgentTimeout);
        }
        catch (Exception ex) when (ex is HubException or IOException or InvalidOperationException) { return Offline(); }
        finally { live.Slots.Release(); }
    }
}

public record AgentInput(string Name);
internal static partial class LibraryEndpoints
{
    private static void MapAgents(RouteGroupBuilder api)
    {
        api.MapGet("/agents", async (SubloomDbContext db, Connections live, System.Security.Claims.ClaimsPrincipal user) =>
        {
            var admin = user.IsInRole("admin");
            var rows = await db.Agents.Where(a => admin || a.Enabled).ToArrayAsync();
            return rows.Select(a => new
            {
                a.Id,
                a.Name,
                a.Enabled,
                online = live.Online.ContainsKey(a.Id),
                version = admin ? a.Version : null,
                lastSeen = admin ? a.LastSeen : null,
                latency = admin ? live.Online.GetValueOrDefault(a.Id)?.Latency : null
            });
        });
        var agents = api.MapGroup("/agents").RequireAuthorization("admin");
        agents.MapPost("/", async (AgentInput input, SubloomDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写名称");
            var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var agent = new AgentRecord { Name = input.Name, TokenHash = AgentHub.Hash(token) };
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return Results.Ok(new { agent.Id, token });
        });
        agents.MapPost("/{id:guid}/{action}", async (Guid id, string action, SubloomDbContext db, Connections live,
            IHubContext<AgentHub> hub, CancellationToken ct) =>
        {
            var agent = await db.Agents.FindAsync(id);
            if (agent == null) return Results.NotFound();
            if (action == "ping")
            {
                if (!live.Online.TryGetValue(id, out var link)) return Results.BadRequest("Agent 离线");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(5000);
                try { return Results.Ok(await hub.Clients.Client(link.Connection).InvokeAsync<bool>("Ping", timeout.Token)); }
                catch (Exception) { return Results.BadRequest("Agent 无响应"); }
            }
            string? token = null;
            if (action == "rotate")
            {
                token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
                agent.TokenHash = AgentHub.Hash(token);
            }
            else if (action is "enable" or "disable") agent.Enabled = action == "enable";
            else return Results.NotFound();
            await db.SaveChangesAsync();
            if (!agent.Enabled || token != null) live.Remove(id);
            return Results.Ok(new { token });
        });
    }
}
