using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Subloom.Server.Services.Resources;

namespace Subloom.Server.Api;

internal static class CatalogEndpoints
{
    internal static void MapCatalog(this RouteGroupBuilder api)
    {
        var catalog = api.MapGroup("/catalog");
        catalog.MapGet("/objects", (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            return db.AvailableSources(owner).Select(s => new { s.Id, s.Name })
                .Concat(db.AvailableRules(owner).Select(r => new { r.Id, r.Name }))
                .Concat(db.Profiles.Where(p => p.OwnerId == owner).Select(p => new { p.Id, p.Name }))
                .ToArrayAsync();
        });
        catalog.MapGet("/overview", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            var profiles = db.Profiles.Where(p => p.OwnerId == owner);
            var now = DateTime.UtcNow;
            return new
            {
                sources = await db.AvailableSources(owner).CountAsync(),
                rules = await db.AvailableRules(owner).CountAsync(),
                profiles = await profiles.CountAsync(),
                errors = await profiles.Where(p => p.Error != null && p.Error != "")
                    .Select(p => new { p.Id, p.Name, p.Error }).ToArrayAsync(),
                trouble = await db.Resources.Where(r => r.OwnerId == owner &&
                        ((r.Error != null && r.Error != "") || r.NextFetchAt < now))
                    .Select(r => new
                    {
                        r.Id, r.Error,
                        name = r.Source ? db.Sources.Where(s => s.Id == r.Id).Select(s => s.Name).FirstOrDefault()
                            : db.Rulesets.Where(s => s.Id == r.Id).Select(s => s.Name).FirstOrDefault()
                    }).ToArrayAsync()
            };
        });
        catalog.MapGet("/profiles", (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            return db.Profiles.Where(p => p.OwnerId == owner).OrderBy(p => p.Name)
                .Select(p => new
                {
                    p.Id, p.Name, p.Version, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked,
                    unpublishedChanges = db.Revisions.Any(r => r.Id == p.PublishedRevisionId && r.Document != p.Draft)
                }).ToArrayAsync();
        });
        catalog.MapGet("/shared", (SubloomDbContext db, ClaimsPrincipal user, ResourceService service) =>
        {
            var owner = user.GetUserId();
            var visible = service.VisibleTo(owner).Select(r => r.Id);
            return db.Profiles.Where(p => db.Shared(owner).Contains(p.Id) && p.PublishedRevisionId != null
                && !db.Dependencies.Any(d => d.ProfileId == p.Id && d.Published && !visible.Contains(d.ResourceId)))
                .Select(p => new { p.Id, p.Name }).ToArrayAsync();
        });
        catalog.MapGet("/resources", (bool source, SubloomDbContext db, ClaimsPrincipal user, IMemoryCache cache) =>
            db.ResourceItemsAsync(user.GetUserId(), source, null, cache));
        catalog.MapPost("/resources", (bool source, Guid[] ids, SubloomDbContext db, ClaimsPrincipal user, IMemoryCache cache) =>
            db.ResourceItemsAsync(user.GetUserId(), source, ids, cache));
    }
}
