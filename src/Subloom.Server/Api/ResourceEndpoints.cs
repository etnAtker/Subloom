using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Cronos;

namespace Subloom.Server.Api;

internal static class ResourceEndpoints
{
    internal static void MapResources(this RouteGroupBuilder api)
    {
        api.MapGet("/sources", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            var own = await db.Sources.Where(s => s.OwnerId == me).Select(s => s.Id).ToListAsync();
            var rows = await db.OwnedSources(me).ToListAsync();
            return rows.Select(s => own.Contains(s.Id) || s.Content == "" ? s :
                s with { Content = YamlConfig.NodeContent(s.Content) }).ToArray();
        });
        api.MapGet("/rulesets", (SubloomDbContext db, ClaimsPrincipal user) => db.OwnedRules(user.GetUserId()).ToListAsync());
        api.MapPost("/sources", (ResourceInput input, SubloomDbContext db, ClaimsPrincipal user) =>
            CreateResource(input, db, user.GetUserId(), true));
        api.MapPost("/rulesets", (ResourceInput input, SubloomDbContext db, ClaimsPrincipal user) =>
            CreateResource(input, db, user.GetUserId(), false));
        api.MapPut("/sources/{id:guid}", (Guid id, ResourceInput input, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
            UpdateResource(id, input, db, user.GetUserId(), true, log));
        api.MapPut("/rulesets/{id:guid}", (Guid id, ResourceInput input, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
            UpdateResource(id, input, db, user.GetUserId(), false, log));
        api.MapGet("/resources", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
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
                Updates updates, HttpResponse response) => Configure(db, user.GetUserId(), source, null, input, updates, response));
            api.MapPut("/" + kind + "/{id:guid}/remote", (Guid id, RemoteInput input, ClaimsPrincipal user, SubloomDbContext db,
                Updates updates, HttpResponse response) => Configure(db, user.GetUserId(), source, id, input, updates, response));
            api.MapPost("/" + kind + "/{id:guid}/refresh", async (Guid id, ClaimsPrincipal user, SubloomDbContext db, Updates updates) =>
            {
                var owner = user.GetUserId();
                if (!await db.Resources.AnyAsync(r => r.Id == id && r.OwnerId == owner && r.Source == source &&
                    r.Url != null && r.Enabled)) return Results.NotFound();
                return Results.Accepted(value: new { taskId = updates.Start(id, owner, "手动") });
            });
        }
        api.MapPatch("/resources/remote", (RemotePatch input, ClaimsPrincipal user, SubloomDbContext db, Updates updates) =>
            EditRemote(db, user.GetUserId(), input, updates));
        api.MapPost("/resources/refresh", async (Guid[] ids, SubloomDbContext db, ClaimsPrincipal user, Updates updates) =>
        {
            var owner = user.GetUserId();
            var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Enabled && r.Url != null && ids.Contains(r.Id))
                .Select(r => r.Id).ToArrayAsync();
            return Results.Accepted(value: rows.Select(id => updates.Start(id, owner, "批量")).ToArray());
        });
        api.MapPost("/resources/{id:guid}/enabled", async (Guid id, bool enabled, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
        {
            var owner = user.GetUserId();
            await using var tx = await db.Database.BeginTransactionAsync();
            var r = await db.Resources.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
            if (r == null) return Results.NotFound();
            if (r.Enabled == enabled) return Results.NoContent();
            r.Enabled = enabled;
            r.Change++;
            r.NextFetchAt = Updates.Next(r);
            var affected = await DependencyService.Invalidate(db, id, !enabled);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await ProfileBuildService.Rebuild(db, affected, "启停", log);
            return Results.NoContent();
        });
        api.MapGet("/resources/{id:guid}/references", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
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
            var owner = user.GetUserId();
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
            var source = (await db.OwnedSources(user.GetUserId()).ToListAsync()).FirstOrDefault(s => s.Id == id);
            if (source == null) return Results.NotFound();
            if (source.Content == "") return Results.Ok(Array.Empty<string>());
            return Results.Ok(YamlConfig.Parse(source).Select(n => new { n.Name, n.NodeId, n.SourceId, n.Type }));
        });
        api.MapPut("/rulesets/mirror", (MirrorSelection input, SubloomDbContext db, ClaimsPrincipal user, Updates updates) =>
            EditRemote(db, user.GetUserId(), new(input.Ids, false, MirrorId: input.MirrorId.ToString()), updates, requireMatch: true));
    }

    private static async Task<IResult> CreateResource(ResourceInput input, SubloomDbContext db, Guid owner, bool source)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写名称");
        var id = Guid.NewGuid();
        var snapshot = await SnapshotStorage.Save(db, new(Guid.NewGuid(), id, input.Content, DateTime.UtcNow));
        if (source)
        {
            YamlConfig.Parse(new Source(id, input.Name, input.Prefix, input.Content));
            db.Sources.Add(new(id, owner, input.Name, input.Prefix, snapshot.Id));
        }
        else
        {
            ProfileBuilder.Rules(new Ruleset(id, input.Name, input.Content), "DIRECT");
            db.Rulesets.Add(new(id, owner, input.Name, snapshot.Id));
        }
        db.Resources.Add(new() { Id = id, OwnerId = owner, Source = source, LastChangedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Results.Ok(id);
    }

    private static async Task<IResult> UpdateResource(Guid id, ResourceInput input, SubloomDbContext db, Guid owner, bool source, ILogger<LibraryProfile> log)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写名称");
        if (source) YamlConfig.Parse(new Source(id, input.Name, input.Prefix, input.Content));
        else ProfileBuilder.Rules(new Ruleset(id, input.Name, input.Content), "DIRECT");

        await using var tx = await db.Database.BeginTransactionAsync();
        var state = await db.Resources.SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == owner);
        if (state == null || state.Url != null || state.Source != source) return Results.NotFound();
        var snapshot = await SnapshotStorage.Save(db, new(Guid.NewGuid(), id, input.Content, DateTime.UtcNow));
        state.LastChangedAt = DateTime.UtcNow;
        state.Change++;
        if (source)
        {
            var row = await db.Sources.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) return Results.NotFound();
            if (row.Prefix == input.Prefix && row.Name == input.Name &&
                (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return Results.NoContent();
            db.Entry(row).CurrentValues.SetValues(row with
                { Name = input.Name, Prefix = input.Prefix, SnapshotId = snapshot.Id });
        }
        else
        {
            var row = await db.Rulesets.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) return Results.NotFound();
            if (row.Name == input.Name && (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return Results.NoContent();
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, SnapshotId = snapshot.Id });
        }
        await db.SaveChangesAsync();
        var affected = await DependencyService.Invalidate(db, id);
        await tx.CommitAsync();
        await ProfileBuildService.Rebuild(db, affected, "本地修改", log);
        return Results.NoContent();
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
            if (row.Prefix != input.Prefix || row.Name != input.Name) await DependencyService.Invalidate(db, r.Id);
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, Prefix = input.Prefix });
        }
        else await db.Rulesets.Where(x => x.Id == id && x.Name != input.Name).ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, input.Name));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (id != null && change.Refresh)
            response.Headers["X-Refresh-Task"] = updates.StartChanged(r).ToString();
        return Results.Ok(r.Id);
    }

    private static (bool Changed, bool Refresh) ApplyOptions(ResourceState r, RemoteInput input, bool enabled)
    {
        static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
        var fetch = r.Url != input.Url || r.AgentId != input.AgentId || r.MirrorId != input.MirrorId
            || r.Format != input.Format || Optional(r.UserAgent) != Optional(input.UserAgent)
            || Optional(r.Headers) != Optional(input.Headers);
        var schedule = Optional(r.Cron) != Optional(input.Cron) || r.Zone != input.Zone;
        var toggle = r.Enabled != enabled;
        if (!fetch && !schedule && !toggle) return (false, false);

        if (fetch)
        {
            r.Url = input.Url;
            r.AgentId = input.AgentId;
            r.MirrorId = input.MirrorId;
            r.Format = input.Format;
            r.UserAgent = Optional(input.UserAgent);
            r.Headers = Optional(input.Headers);
            r.ETag = null;
            Updates.Headers(r);
        }
        r.Enabled = enabled;
        if (schedule || toggle)
        {
            r.Cron = Optional(input.Cron);
            r.Zone = input.Zone;
            try
            {
                var next = Updates.Next(r.Cron, r.Zone);
                r.NextFetchAt = enabled ? next : null;
            }
            catch (Exception ex) when (ex is CronFormatException or TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            { throw new InvalidDataException("请检查更新计划和时区"); }
        }
        if (fetch || !enabled || r.Cron == null) r.RetryOnConnect = false;
        if (fetch || toggle) r.Change++;
        return (true, fetch && enabled);
    }

    private static async Task<IResult> EditRemote(SubloomDbContext db, Guid owner, RemotePatch patch, Updates updates,
        bool requireMatch = false)
    {
        if (patch.Source && (patch.MirrorId != null || patch.Format != null))
            return Results.BadRequest("镜像和规则格式仅适用于远程规则碎片");
        if (patch.Format is not (null or "auto" or "domain" or "classical" or "ipcidr"))
            return Results.BadRequest("规则格式无效");
        static Guid? Selection(string? value) => string.IsNullOrEmpty(value) ? null :
            Guid.TryParse(value, out var id) ? id : throw new InvalidDataException("出口或镜像 ID 无效");
        var agentId = Selection(patch.AgentId);
        var mirrorId = Selection(patch.MirrorId);
        await using var tx = await db.Database.BeginTransactionAsync();
        var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Source == patch.Source &&
            r.Url != null && patch.Ids.Contains(r.Id)).ToArrayAsync();
        if (rows.Length != patch.Ids.Distinct().Count()) return Results.NotFound();
        if (agentId != null && rows.Any(r => r.AgentId != agentId)
            && !await db.Agents.AnyAsync(a => a.Id == agentId && a.Enabled))
            return Results.BadRequest("出口已禁用或不存在");
        var mirror = mirrorId == null ? null : await db.Mirrors.FindAsync(mirrorId);
        if (mirrorId != null && mirror == null) return Results.NotFound();
        var changed = new List<Guid>();
        var unmatched = new List<Guid>();
        var refresh = new List<ResourceState>();
        foreach (var r in rows)
        {
            var selected = patch.MirrorId == null ? r.MirrorId : mirrorId;
            if (mirror != null && mirror.TryRewrite(r.Url!) == null)
            {
                if (requireMatch) return Results.BadRequest("地址与镜像不匹配");
                unmatched.Add(r.Id);
                selected = r.MirrorId;
            }
            var input = new RemoteInput("", r.Url!, UserAgent: patch.UserAgent ?? r.UserAgent, Headers: r.Headers,
                AgentId: patch.AgentId == null ? r.AgentId : agentId, Cron: patch.Cron ?? r.Cron,
                Zone: patch.Zone ?? r.Zone, Format: patch.Format ?? r.Format, MirrorId: selected);
            var enabled = r.Enabled;
            var change = ApplyOptions(r, input, patch.Enabled ?? enabled);
            if (!change.Changed) continue;
            changed.Add(r.Id);
            if (enabled != r.Enabled) await DependencyService.Invalidate(db, r.Id, !r.Enabled);
            if (change.Refresh) refresh.Add(r);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var tasks = refresh.ToDictionary(r => r.Id, updates.StartChanged);
        return requireMatch ? Results.NoContent() : Results.Ok(new { changed, unmatched, tasks });
    }
}
