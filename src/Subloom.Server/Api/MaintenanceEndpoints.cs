using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Api;

internal static class MaintenanceEndpoints
{
    internal static void MapMaintenance(this RouteGroupBuilder api)
    {
        var system = api.MapGroup("/maintenance").RequireAuthorization("admin");
        system.MapGet("/retention", Maintenance.Policy);
        system.MapPut("/retention", async (Retention policy, SubloomDbContext db) =>
        {
            if (policy.Id != 1 || new[] { policy.Revisions, policy.Builds, policy.Sources, policy.Rulesets, policy.Days }
                .Any(x => x < 0)) return Results.BadRequest("保留值不能为负数");
            var old = await db.Policies.SingleOrDefaultAsync();
            if (old == null) db.Policies.Add(policy);
            else db.Entry(old).CurrentValues.SetValues(policy);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        system.MapPost("/cleanup", Maintenance.Clean);
        system.MapPost("/backup", Maintenance.Backup);
    }
}
