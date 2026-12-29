using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Background;

namespace Subloom.Server.Api;

internal static class TaskEndpoints
{
    internal static void MapTasks(this RouteGroupBuilder api)
    {
        api.MapPost("/tasks/running", (Guid[] ids, ClaimsPrincipal user, UpdateCoordinator coordinator) =>
            coordinator.Running(user.GetUserId(), ids));
        api.MapGet("/tasks", async (int? offset, int? limit, Guid? id, string? stage, DateTime? since, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            var admin = user.IsInRole("admin");
            return await db.Tasks.Where(t => (t.OwnerId == owner || admin) && (id == null || t.ResourceId == id)
                && (stage == null || stage == t.Stage) && (since == null || t.Started >= since))
                .OrderByDescending(t => t.Started).ThenByDescending(x => x.Id)
                .Skip(Math.Max(0, offset ?? 0)).Take(Math.Clamp(limit ?? 200, 1, 200)).ToArrayAsync();
        });
    }
}
