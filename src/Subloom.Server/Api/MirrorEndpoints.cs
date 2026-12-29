using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Subloom.Server.Services.Resources;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Api;

internal static class MirrorEndpoints
{
    internal static void MapMirrors(this RouteGroupBuilder api)
    {
        api.MapGet("/mirrors", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var admin = user.IsInRole("admin");
            return await db.Mirrors.OrderBy(m => m.Name).Select(m => new
            {
                m.Id, m.Name, m.Original, m.Replacement,
                count = admin ? db.Resources.Count(r => r.MirrorId == m.Id) : (int?)null
            }).ToArrayAsync();
        });
        var admin = api.MapGroup("/mirrors").RequireAuthorization("admin");
        admin.MapPost("", async (MirrorInput input, MirrorService service) => Results.Ok(await service.SaveAsync(null, input)));
        admin.MapPut("/{id:guid}", async (Guid id, MirrorInput input, MirrorService service) =>
            Results.Ok(await service.SaveAsync(id, input)));
        admin.MapDelete("/{id:guid}", async (Guid id, MirrorService service) =>
        {
            await service.DeleteAsync(id);
            return Results.NoContent();
        });
    }
}
