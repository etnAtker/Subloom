using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using System.Text.Json;

namespace Subloom.Server.Api;

internal static class SharingEndpoints
{
    private static async Task<bool> Owns(SubloomDbContext db, Guid owner, Guid id) =>
        await db.Resources.AnyAsync(r => r.OwnerId == owner && r.Id == id) ||
        await db.Profiles.AnyAsync(p => p.OwnerId == owner && p.Id == id && p.PublishedRevisionId != null);

    private static async Task<Guid[]> MissingForShare(SubloomDbContext db, Guid profileId, Guid user)
    {
        var ids = await db.Dependencies.Where(d => d.ProfileId == profileId && d.Published)
            .Select(d => d.ResourceId).ToArrayAsync();
        return ids.Length == 0 ? [] : await DependencyService.Missing(db, user, ids);
    }

    internal static void MapSharing(this RouteGroupBuilder api)
    {
        api.MapGet("/recipients", (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            return db.Users.Where(u => u.Id != me && u.DisabledAt == null)
                .Select(u => new { u.Id, u.Name }).ToArrayAsync();
        });
        api.MapGet("/resources/{id:guid}/grants", async (Guid id, ClaimsPrincipal user, SubloomDbContext db) =>
        {
            if (!await Owns(db, user.GetUserId(), id)) return Results.NotFound();
            return Results.Ok(await (from g in db.Grants join u in db.Users on g.UserId equals u.Id
                                     where g.ResourceId == id select new { u.Id, u.Name, g.Created }).ToArrayAsync());
        });
        api.MapGet("/resources/{id:guid}/grants/{recipient:guid}", async (Guid id, Guid recipient,
            ClaimsPrincipal user, SubloomDbContext db) =>
        {
            var me = user.GetUserId();
            if (!await Owns(db, me, id)) return Results.NotFound();
            var missing = await MissingForShare(db, id, recipient);
            var own = await db.Resources.Where(r => r.OwnerId == me && missing.Contains(r.Id))
                .Select(r => r.Id).ToArrayAsync();
            var affected = await (from d in db.Dependencies join p in db.Profiles on d.ProfileId equals p.Id
                                  where d.ResourceId == id && p.OwnerId == recipient
                                  select p.Id).Distinct().CountAsync();
            var shared = await (from d in db.Dependencies join g in db.Grants on d.ProfileId equals g.ResourceId
                                where d.Published && d.ResourceId == id && g.UserId == recipient select g).CountAsync();
            return Results.Ok(new { missing, own, affected, shared });
        });
        api.MapPost("/resources/{id:guid}/grants", async (Guid id, GrantInput input, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            var recipient = input.UserId;
            await using var tx = await db.Database.BeginTransactionAsync();
            if (recipient == me || !await Owns(db, me, id) ||
                !await db.Users.AnyAsync(u => u.Id == recipient && u.DisabledAt == null)) return Results.NotFound();
            var missing = await MissingForShare(db, id, recipient);
            if (!missing.ToHashSet().SetEquals(input.Dependencies) ||
                await db.Resources.CountAsync(r => missing.Contains(r.Id) && r.OwnerId == me) != missing.Length)
                return Results.BadRequest("缺少依赖授权，或无权转授所选资源");
            foreach (var resource in missing.Append(id))
            {
                if (await db.Grants.FindAsync(resource, recipient) != null) continue;
                db.Grants.Add(new(resource, recipient, DateTime.UtcNow));
                await DependencyService.Invalidate(db, resource, recipient: recipient);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
        api.MapDelete("/resources/{id:guid}/grants/{recipient:guid}", async (Guid id, Guid recipient,
            SubloomDbContext db, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (!await Owns(db, user.GetUserId(), id)) return Results.NotFound();
            await db.Grants.Where(g => g.UserId == recipient && g.ResourceId == id).ExecuteDeleteAsync();
            await DependencyService.Invalidate(db, id, true, recipient);
            await tx.CommitAsync();
            return Results.NoContent();
        });
        api.MapGet("/profiles/shared", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            var shared = db.Shared(me);
            var rows = await (from p in db.Profiles join r in db.Revisions on p.PublishedRevisionId equals r.Id
                              where shared.Contains(p.Id) select new { p.Id, p.Name, r.Document }).ToArrayAsync();
            var visible = new List<object>();
            foreach (var p in rows)
                if ((await MissingForShare(db, p.Id, me)).Length == 0)
                    visible.Add(new { p.Id, p.Name, document = JsonSerializer.Deserialize<Profile>(p.Document) });
            return Results.Ok(visible);
        });
        api.MapPost("/profiles/{id:guid}/copy", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            await using var tx = await db.Database.BeginTransactionAsync();
            var shared = db.Shared(me);
            var row = await (from p in db.Profiles join r in db.Revisions on p.PublishedRevisionId equals r.Id
                             where p.Id == id && (p.OwnerId == me || shared.Contains(id))
                             select new { p.Name, r.Document }).SingleOrDefaultAsync();
            if (row == null || (await MissingForShare(db, id, me)).Length != 0) return Results.NotFound();
            var copy = new LibraryProfile { Name = row.Name + " 副本", OwnerId = me, Version = 1, Draft = row.Document };
            db.Profiles.Add(copy);
            await DependencyService.Index(db, copy.Id, JsonSerializer.Deserialize<Profile>(copy.Draft)!, false);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(copy.Id);
        });
        api.MapPost("/rulesets/{id:guid}/copy", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            await using var tx = await db.Database.BeginTransactionAsync();
            var rule = await db.AvailableRules(me).SingleOrDefaultAsync(r => r.Id == id);
            if (rule == null) return Results.NotFound();
            var original = (await db.Resources.FindAsync(id))!;
            var copy = new ResourceState { Id = Guid.NewGuid(), OwnerId = me, Url = original.Url,
                UserAgent = original.UserAgent, Headers = original.Headers, Format = original.Format,
                Zone = original.Zone, Cron = original.Cron, AgentId = original.AgentId, MirrorId = original.MirrorId };
            copy.NextFetchAt = Updates.Next(copy);
            db.Resources.Add(copy);
            Snapshot? snapshot = null;
            if (original.Url == null)
            {
                var current = (await db.Snapshots.FindAsync(rule.SnapshotId))!;
                snapshot = new(Guid.NewGuid(), copy.Id, current.Content, DateTime.UtcNow);
                db.Snapshots.Add(snapshot);
            }
            db.Rulesets.Add(new(copy.Id, me, rule.Name + " 副本", snapshot?.Id));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(copy.Id);
        });
    }
}
