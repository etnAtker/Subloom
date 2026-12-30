using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Distribution;

namespace Subloom.Server.Api;

internal static class DistributionEndpoints
{
    internal static void MapDistribution(this RouteGroupBuilder api, IEndpointRouteBuilder routes)
    {
        api.MapGet("/profiles/{id:guid}/tokens", (Guid id, DistributionService service, ClaimsPrincipal user) =>
            service.OwnedLinks(user.GetUserId()).Where(t => t.ProfileId == id)
                .Select(t => new { t.Id, t.Note, t.Revoked }).ToArrayAsync());
        api.MapPost("/profiles/{id:guid}/tokens", async (Guid id, TokenInput input, DistributionService service, ClaimsPrincipal user) =>
            Results.Ok(await service.CreateAsync(user.GetUserId(), id, input)));
        api.MapGet("/tokens/{id:guid}", async (Guid id, DistributionService service, ClaimsPrincipal user) =>
        {
            var link = await service.OwnedLinks(user.GetUserId()).SingleOrDefaultAsync(x => x.Id == id && !x.Revoked);
            return link is null ? Results.NotFound() : Results.Text("/sub/" + link.Token);
        });
        api.MapDelete("/tokens/{id:guid}", async (Guid id, DistributionService service, ClaimsPrincipal user) =>
            await service.RevokeAsync(user.GetUserId(), id) ? Results.NoContent() : Results.NotFound());
        api.MapDelete("/tokens/{id:guid}/purge", async (Guid id, DistributionService service, ClaimsPrincipal user) =>
            await service.PurgeAsync(user.GetUserId(), id) ? Results.NoContent() : Results.NotFound());
        api.MapGet("/tokens/{id:guid}/logs", (int? offset, int? limit, Guid id, DistributionService service, ClaimsPrincipal user) =>
            service.LogsAsync(user.GetUserId(), id, offset, limit));
        routes.MapGet("/sub/{token}", Download).WithTags("LibraryEndpoints");
    }

    private static async Task<IResult> Download(string token, DistributionService service, HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "private, no-cache";
        var result = await service.DownloadAsync(token, ctx.Connection.RemoteIpAddress?.ToString(),
            ctx.Request.Headers.UserAgent.ToString(), ctx.Request.GetTypedHeaders().IfNoneMatch.Select(tag => tag.ToString()));
        if (result.ETag != null) ctx.Response.Headers.ETag = result.ETag;
        if (result.UserInfo != null) ctx.Response.Headers["Subscription-Userinfo"] = result.UserInfo;
        if (result.UpdateIntervalHours is int hours) ctx.Response.Headers["Profile-Update-Interval"] = hours.ToString();
        if (result.Status != 200) return Results.StatusCode(result.Status);
        return Results.File(result.Content!, "application/yaml; charset=utf-8",
            Regex.Replace(result.Name!, @"[^\p{L}\p{N}._ -]", "_"));
    }
}
