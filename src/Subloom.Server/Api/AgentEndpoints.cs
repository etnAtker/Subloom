using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Agents;

namespace Subloom.Server.Api;

internal static class AgentEndpoints
{
    internal static void MapAgents(this RouteGroupBuilder api)
    {
        api.MapGet("/agents", async (SubloomDbContext db, AgentConnections live, ClaimsPrincipal user) =>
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
        agents.MapPost("/", async (AgentInput input, AgentService service) =>
        {
            var (id, token) = await service.CreateAsync(input);
            return Results.Ok(new { id, token });
        });
        agents.MapPost("/{id:guid}/{action}", async (Guid id, string action, AgentService service, CancellationToken ct) =>
        {
            if (action == "ping") return Results.Ok(await service.PingAsync(id, ct));
            return Results.Ok(new { token = await service.UpdateAsync(id, action) });
        });
    }
}
