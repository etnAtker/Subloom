using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Api;

internal static class ApiRoutes
{
    internal static Guid GetUserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static void MapServerApi(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api").RequireAuthorization();
        api.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (Exception ex) when (InputDiagnostics.InputError(ex))
            {
                Guid? id = Guid.TryParse(ctx.HttpContext.Request.RouteValues["id"]?.ToString(), out var key) ? key : null;
                return Results.BadRequest(InputDiagnostics.Describe(ex, id));
            }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
        });
        api.MapAgents();
        api.MapMirrors();
        api.MapSharing();
        api.MapMaintenance();
        api.MapResources();
        api.MapTasks();
        api.MapProfiles();
        api.MapDistribution(routes);
    }
}
