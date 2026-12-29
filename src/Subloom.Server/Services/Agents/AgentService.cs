using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Services.Agents;

internal sealed class AgentService(SubloomDbContext db, AgentConnections live, IHubContext<AgentHub> hub)
{
    internal async Task<(Guid Id, string Token)> CreateAsync(AgentInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写名称");
        var token = AgentToken.Create();
        var agent = new AgentRecord { Name = input.Name, TokenHash = AgentToken.Hash(token) };
        db.Agents.Add(agent);
        await db.SaveChangesAsync();
        return (agent.Id, token);
    }

    internal async Task<bool> PingAsync(Guid id, CancellationToken ct)
    {
        if (!await db.Agents.AnyAsync(x => x.Id == id, ct)) throw new EntityNotFoundException();
        if (!live.Online.TryGetValue(id, out var link)) throw new InvalidInputException("Agent 离线");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(5000);
        try { return await hub.Clients.Client(link.Connection).InvokeAsync<bool>("Ping", timeout.Token); }
        catch (Exception) { throw new InvalidInputException("Agent 无响应"); }
    }

    internal async Task<string?> UpdateAsync(Guid id, string action)
    {
        var agent = await db.Agents.FindAsync(id) ?? throw new EntityNotFoundException();
        string? token = null;
        if (action == "rotate")
        {
            token = AgentToken.Create();
            agent.TokenHash = AgentToken.Hash(token);
        }
        else if (action is "enable" or "disable") agent.Enabled = action == "enable";
        else throw new EntityNotFoundException();
        await db.SaveChangesAsync();
        if (!agent.Enabled || token != null) live.Remove(id);
        return token;
    }
}
