using System.Net;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Subloom.Transport;

namespace Subloom.Server;

public sealed class AgentHub(SubloomDbContext db, AgentConnections connections, Limits limits, ILogger<AgentHub> logger) : Hub
{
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
        var hash = AgentToken.Hash(auth[7..]);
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
