using Microsoft.Extensions.Logging;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Subloom.Contracts;
using Subloom.Core;

namespace Subloom.Server;

internal static partial class LibraryEndpoints
{
    private static void MapResources(RouteGroupBuilder api)
    {
        api.MapGet("/resources", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            var shared = db.Shared(owner);
            return await db.Resources.Where(x => x.OwnerId == owner || shared.Contains(x.Id))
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
            api.MapPost("/" + kind + "/remote", (RemoteInput input, ClaimsPrincipal user, SubloomDbContext db,
                Updates updates, HttpResponse response) => Configure(db, Owner(user), source, null, input, updates, response));
            api.MapPut("/" + kind + "/{id:guid}/remote", (Guid id, RemoteInput input, ClaimsPrincipal user, SubloomDbContext db,
                Updates updates, HttpResponse response) => Configure(db, Owner(user), source, id, input, updates, response));
            api.MapPost("/" + kind + "/{id:guid}/refresh", async (Guid id, ClaimsPrincipal user, SubloomDbContext db, Updates updates) =>
            {
                var owner = Owner(user);
                if (!await db.Resources.AnyAsync(r => r.Id == id && r.OwnerId == owner && r.Source == source &&
                    r.Url != null && r.Enabled)) return Results.NotFound();
                return Results.Accepted(value: new { taskId = updates.Start(id, owner, "手动") });
            });
        }
        api.MapPatch("/resources/remote", (RemotePatch input, ClaimsPrincipal user, SubloomDbContext db, Updates updates) =>
            EditRemote(db, Owner(user), input, updates));
        api.MapPost("/resources/refresh", async (Guid[] ids, SubloomDbContext db, ClaimsPrincipal user, Updates updates) =>
        {
            var owner = Owner(user);
            var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Enabled && r.Url != null && ids.Contains(r.Id))
                .Select(r => r.Id).ToArrayAsync();
            return Results.Accepted(value: rows.Select(id => updates.Start(id, owner, "批量")).ToArray());
        });
        api.MapPost("/tasks/running", (Guid[] ids, ClaimsPrincipal user, Updates updates) =>
            updates.Running(Owner(user), ids));
        api.MapGet("/tasks", async (int? offset, int? limit, Guid? id, string? stage, DateTime? since, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            var admin = user.IsInRole("admin");
            return await db.Tasks.Where(t => (t.OwnerId == owner || admin) && (id == null || t.ResourceId == id)
                && (stage == null || stage == t.Stage) && (since == null || t.Started >= since))
                .OrderByDescending(t => t.Started).ThenByDescending(x => x.Id)
                .Skip(Math.Max(0, offset ?? 0)).Take(Math.Clamp(limit ?? 200, 1, 200)).ToArrayAsync();
        });
        api.MapPost("/resources/{id:guid}/enabled", async (Guid id, bool enabled, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
        {
            var owner = Owner(user);
            await using var tx = await db.Database.BeginTransactionAsync();
            var r = await db.Resources.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
            if (r == null) return Results.NotFound();
            if (r.Enabled == enabled) return Results.NoContent();
            r.Enabled = enabled;
            r.Change++;
            r.NextFetchAt = Updates.Next(r);
            var affected = await Invalidate(db, id, !enabled);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await Rebuild(db, affected, "启停", log);
            return Results.NoContent();
        });
        api.MapPost("/profiles/{id:guid}/rebuild", async (Guid id, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
        {
            var owner = Owner(user);
            if (await db.Profiles.Where(p => p.OwnerId == owner && p.Id == id && p.PublishedRevisionId != null)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Pending, true)) == 0) return Results.NotFound();
            await Rebuild(db, [id], "手动", log);
            return Results.NoContent();
        });
        api.MapGet("/resources/{id:guid}/references", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            if (!await db.Resources.AnyAsync(x => x.Id == id && x.OwnerId == owner)) return Results.NotFound();
            var references = await (from d in db.Dependencies
                                    join p in db.Profiles on d.ProfileId equals p.Id
                                    where d.ResourceId == id
                                    select new { d.ProfileId, name = p.OwnerId == owner ? p.Name : "其他用户的配置", d.Published }).ToListAsync();
            return Results.Ok(references.GroupBy(r => r.ProfileId).Select(group => new
            {
                group.First().name,
                draft = group.Any(r => !r.Published),
                published = group.Any(r => r.Published)
            }).OrderBy(r => r.name));
        });
        api.MapDelete("/resources/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            await using var tx = await db.Database.BeginTransactionAsync();
            var resource = await db.Resources.SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == owner);
            if (resource == null) return Results.NotFound();
            if (await db.Dependencies.AnyAsync(d => d.ResourceId == id)) return Results.BadRequest("请先解除草稿和发布版本的引用");
            await db.Grants.Where(g => g.ResourceId == id).ExecuteDeleteAsync();
            await db.Sources.Where(s => s.Id == id).ExecuteDeleteAsync();
            await db.Rulesets.Where(r => r.Id == id).ExecuteDeleteAsync();
            db.Resources.Remove(resource);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
        api.MapGet("/sources/{id:guid}/nodes", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var source = (await db.OwnedSources(Owner(user)).ToListAsync()).FirstOrDefault(s => s.Id == id);
            if (source == null) return Results.NotFound();
            if (source.Content == "") return Results.Ok(Array.Empty<string>());
            return Results.Ok(YamlConfig.Parse(source).Select(n => new { n.Name, n.NodeId, n.SourceId, n.Type }));
        });
    }

    private static async Task<IResult> Configure(SubloomDbContext db, Guid owner, bool source, Guid? id, RemoteInput input,
        Updates updates, HttpResponse response)
    {
        if (!PublicHttp.ValidUrl(input.Url) || string.IsNullOrWhiteSpace(input.Name))
            return Results.BadRequest("请填写名称和有效的 HTTPS 地址");
        await using var tx = await db.Database.BeginTransactionAsync();
        var r = id == null ? new ResourceState { Id = Guid.NewGuid(), OwnerId = owner, Source = source }
            : await db.Resources.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner && x.Source == source && x.Url != null);
        if (r == null) return Results.NotFound();
        if (input.AgentId != r.AgentId && input.AgentId != null &&
            !await db.Agents.AnyAsync(a => a.Enabled && a.Id == input.AgentId))
            return Results.BadRequest("出口已禁用或不存在");
        var change = ApplyOptions(r, input, r.Enabled);
        if (r.MirrorId is Guid mirrorId)
        {
            if (source) return Results.BadRequest("仅远程规则碎片支持镜像加速");
            var mirror = await db.Mirrors.FindAsync(mirrorId);
            if (mirror == null) return Results.BadRequest("镜像不存在");
            mirror.Rewrite(input.Url);
        }
        if (id == null)
        {
            db.Resources.Add(r);
            if (source) db.Sources.Add(new(r.Id, owner, input.Name, input.Prefix, null));
            else db.Rulesets.Add(new(r.Id, owner, input.Name, null));
        }
        else if (source)
        {
            var row = (await db.Sources.FindAsync(id))!;
            if (row.Prefix != input.Prefix || row.Name != input.Name) await Invalidate(db, r.Id);
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, Prefix = input.Prefix });
        }
        else await db.Rulesets.Where(x => x.Id == id && x.Name != input.Name).ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, input.Name));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (id != null && change.Refresh)
            response.Headers["X-Refresh-Task"] = updates.StartChanged(r).ToString();
        return Results.Ok(r.Id);
    }
}
