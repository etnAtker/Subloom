using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.WebUtilities;

namespace Subloom.Server.Api;

internal static class AgentEndpoints
{
    internal static void MapAgents(this RouteGroupBuilder api)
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
