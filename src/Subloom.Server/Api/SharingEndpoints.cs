using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Sharing;

namespace Subloom.Server.Api;

internal static class SharingEndpoints
{
    internal static void MapSharing(this RouteGroupBuilder api)
    {
        api.MapGet("/sharing", (SharingService service, ClaimsPrincipal user) =>
            service.ManagementAsync(user.GetUserId()));
        api.MapPost("/sharing/grant", (BatchShare input, bool? preview, ClaimsPrincipal user, SharingService service) =>
            service.BatchAsync(user.GetUserId(), input, preview == true));
        api.MapPost("/sharing/promote", async (GrantSelection input, ClaimsPrincipal user, SharingService service) =>
        {
            await service.PromoteAsync(user.GetUserId(), input);
            return Results.NoContent();
        });
        api.MapPost("/sharing/revoke", (GrantSelection[] input, bool? preview, ClaimsPrincipal user, SharingService service) =>
            service.RevokeBatchAsync(user.GetUserId(), input, preview == true));
        api.MapGet("/recipients", (SharingService service, ClaimsPrincipal user) =>
            service.Recipients(user.GetUserId()).Select(u => new { u.Id, u.Name }).ToArrayAsync());
        api.MapGet("/resources/{id:guid}/grants", async (Guid id, ClaimsPrincipal user, SharingService service) =>
            Results.Ok(await service.ListAsync(user.GetUserId(), id)));
        api.MapGet("/resources/{id:guid}/grants/{recipient:guid}", async (Guid id, Guid recipient,
            ClaimsPrincipal user, SharingService service) =>
            Results.Ok(await service.InspectAsync(user.GetUserId(), id, recipient)));
        api.MapPost("/resources/{id:guid}/grants", async (Guid id, GrantInput input, ClaimsPrincipal user, SharingService service) =>
        {
            await service.GrantAsync(user.GetUserId(), id, input);
            return Results.NoContent();
        });
        api.MapDelete("/resources/{id:guid}/grants/{recipient:guid}", async (Guid id, Guid recipient,
            ClaimsPrincipal user, SharingService service) =>
        {
            await service.RevokeAsync(user.GetUserId(), id, recipient);
            return Results.NoContent();
        });
        api.MapGet("/profiles/shared", async (ClaimsPrincipal user, SharingService service) =>
            Results.Ok(await service.SharedProfilesAsync(user.GetUserId())));
        api.MapPost("/profiles/{id:guid}/copy", async (Guid id, ClaimsPrincipal user, SharingService service) =>
            Results.Ok(await service.CopyProfileAsync(user.GetUserId(), id)));
        api.MapPost("/rulesets/{id:guid}/copy", async (Guid id, ClaimsPrincipal user, SharingService service) =>
            Results.Ok(await service.CopyRulesetAsync(user.GetUserId(), id)));
    }
}
