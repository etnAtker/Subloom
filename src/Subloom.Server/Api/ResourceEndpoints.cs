using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Subloom.Server.Services.Resources;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Api;

internal static class ResourceEndpoints
{
    internal static void MapResources(this RouteGroupBuilder api)
    {
        api.MapGet("/sources", (ResourceService service, ClaimsPrincipal user) =>
            service.ListSourcesAsync(user.GetUserId()));
        api.MapGet("/rulesets", (ResourceService service, ClaimsPrincipal user) => service.ListRulesAsync(user.GetUserId()));
        api.MapGet("/resources", async (ResourceService service, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            return await service.VisibleTo(owner)
                .Select(r => new
                {
                    r.Id,
                    r.Source,
                    r.Enabled,
                    owned = r.OwnerId == owner,
                    remote = r.Url != null,
                    r.LastChangedAt,
                    r.Detected,
                    settings = r.OwnerId == owner ? r : null
                }).ToArrayAsync();
        });
        foreach (var kind in new[] { "sources", "rulesets" })
        {
            var source = kind == "sources";
            api.MapPost("/" + kind, async (ResourceInput input, ResourceService service, ClaimsPrincipal user) =>
                Results.Ok(await service.CreateAsync(user.GetUserId(), input, source)));
            api.MapPut("/" + kind + "/{id:guid}", async (Guid id, ResourceInput input, ResourceService service, ClaimsPrincipal user) =>
            {
                await service.UpdateAsync(user.GetUserId(), id, input, source);
                return Results.NoContent();
            });
            api.MapPost("/" + kind + "/remote", async (RemoteInput input, ClaimsPrincipal user, RemoteResourceService service) =>
                Results.Ok((await service.ConfigureAsync(user.GetUserId(), source, null, input)).Id));
            api.MapPut("/" + kind + "/{id:guid}/remote", async (Guid id, RemoteInput input, ClaimsPrincipal user,
                RemoteResourceService service, HttpResponse response) =>
            {
                var saved = await service.ConfigureAsync(user.GetUserId(), source, id, input);
                if (saved.RefreshTask is Guid task) response.Headers["X-Refresh-Task"] = task.ToString();
                return Results.Ok(saved.Id);
            });
            api.MapPost("/" + kind + "/{id:guid}/refresh", async (Guid id, ClaimsPrincipal user, RemoteResourceService service) =>
                Results.Accepted(value: new { taskId = await service.RefreshAsync(user.GetUserId(), id, source) }));
        }
        api.MapPatch("/resources/remote", async (RemotePatch input, ClaimsPrincipal user, RemoteResourceService service) =>
            Results.Ok(await service.EditAsync(user.GetUserId(), input)));
        api.MapPost("/resources/refresh", async (Guid[] ids, ClaimsPrincipal user, RemoteResourceService service) =>
            Results.Accepted(value: await service.RefreshManyAsync(user.GetUserId(), ids)));
        api.MapPost("/resources/{id:guid}/enabled", async (Guid id, bool enabled, ClaimsPrincipal user, ResourceService service) =>
        {
            await service.SetEnabledAsync(user.GetUserId(), id, enabled);
            return Results.NoContent();
        });
        api.MapGet("/resources/{id:guid}/references", async (Guid id, ClaimsPrincipal user, ResourceService service) =>
            Results.Ok(await service.ReferencesAsync(user.GetUserId(), id)));
        api.MapDelete("/resources/{id:guid}", async (Guid id, ClaimsPrincipal user, ResourceService service) =>
        {
            await service.DeleteAsync(user.GetUserId(), id);
            return Results.NoContent();
        });
        api.MapGet("/sources/{id:guid}/nodes", async (Guid id, ClaimsPrincipal user, ResourceService service) =>
            Results.Ok(await service.NodesAsync(user.GetUserId(), id)));
        api.MapPut("/rulesets/mirror", async (MirrorSelection input, ClaimsPrincipal user, RemoteResourceService service) =>
        {
            await service.EditAsync(user.GetUserId(), new(input.Ids, false, MirrorId: input.MirrorId.ToString()), requireMatch: true);
            return Results.NoContent();
        });
    }
}
