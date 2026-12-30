using System.Security.Claims;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Api;

internal static class ProfileEndpoints
{
    internal static void MapProfiles(this RouteGroupBuilder api)
    {
        api.MapGet("/profiles/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            var p = await db.Profiles.Where(p => p.Id == id && p.OwnerId == owner)
                .Select(p => new { p.Name, p.Version, p.Draft }).SingleOrDefaultAsync() ?? throw new EntityNotFoundException();
            return new Draft(id, p.Name, p.Version, JsonSerializer.Deserialize<Profile>(p.Draft)!);
        });
        api.MapGet("/profiles", async (ProfileService service, ClaimsPrincipal user) =>
        {
            var items = await service.ListAsync(user.GetUserId());
            return items.Select(item =>
            {
                var p = item.Profile;
                return new
                {
                    p.Id, p.Name, p.Version, p.PublishedRevisionId, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked,
                    item.UnpublishedChanges, document = JsonSerializer.Deserialize<Profile>(p.Draft)
                };
            });
        });
        api.MapPost("/profiles", async (Draft input, ClaimsPrincipal user, ProfileService service) =>
            Results.Ok(await service.SaveDraftAsync(user.GetUserId(), input))).WithTags("LibraryEndpoints");
        api.MapPost("/profiles/nodes", async (Profile profile, string? nodesVersion, HttpResponse response,
            ClaimsPrincipal user, ProfileService service) =>
        {
            var preview = await service.PreviewNodesAsync(user.GetUserId(), profile);
            var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(preview.Nodes)));
            response.Headers["X-Nodes-Version"] = version;
            return nodesVersion == version ? preview with { Nodes = [] } : preview;
        });
        api.MapPost("/profiles/preview", async (Profile document, ClaimsPrincipal user, ProfileService service) =>
            Results.Text(await service.PreviewAsync(user.GetUserId(), document)));
        api.MapGet("/profiles/{id:guid}/sharing-changes", (Guid id, ClaimsPrincipal user, Services.Sharing.SharingService service) =>
            service.PublicationAsync(user.GetUserId(), id));
        api.MapPost("/profiles/{id:guid}/publish", async (Guid id, int version, PublishSharing? approval, ClaimsPrincipal user, ProfileService service) =>
        {
            var result = await service.PublishAsync(user.GetUserId(), id, version, approval);
            return result.Error == null ? Results.Ok(result.BuildId) : Results.BadRequest(result.Error);
        }).WithTags("LibraryEndpoints");
        api.MapPost("/profiles/{id:guid}/rebuild", async (Guid id, ClaimsPrincipal user, ProfileService service) =>
        {
            await service.RebuildAsync(user.GetUserId(), id);
            return Results.NoContent();
        });
        api.MapGet("/profiles/{id:guid}/history", async (Guid id, int? offset, int? limit, ClaimsPrincipal user, ProfileService service) =>
            Results.Ok(await service.HistoryAsync(user.GetUserId(), id, offset, limit)));
        api.MapPost("/profiles/{id:guid}/restore/{revision:guid}", async (Guid id, Guid revision, int version,
            ClaimsPrincipal user, ProfileService service) =>
            Results.Ok(await service.RestoreAsync(user.GetUserId(), id, revision, version)));
        api.MapDelete("/profiles/{id:guid}", async (Guid id, ClaimsPrincipal user, ProfileService service) =>
        {
            await service.DeleteAsync(user.GetUserId(), id);
            return Results.NoContent();
        });
    }
}
