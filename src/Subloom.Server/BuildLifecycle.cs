using Microsoft.Extensions.Logging;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;

namespace Subloom.Server;

internal static partial class LibraryEndpoints
{
    internal static Guid[] References(Profile p) =>
        p.SourceIds.Concat(p.RuleBindings.Select(b => b.RulesetId))
            .Concat(p.Collections.SelectMany(c => c.Inputs)
                .Select(i => i.Kind == "node" ? i.SourceId : i.Kind == "source" ? i.Id : null)
                .OfType<Guid>()).Distinct().ToArray();

    internal static async Task Index(SubloomDbContext db, Guid profile, Profile document, bool published)
    {
        var old = await db.Dependencies.Where(d => d.ProfileId == profile && d.Published == published).ToListAsync();
        var ids = References(document);
        db.Dependencies.RemoveRange(old.Where(d => !ids.Contains(d.ResourceId)));
        foreach (var id in ids.Except(old.Select(d => d.ResourceId)))
            db.Dependencies.Add(new(profile, id, published));
    }

    internal static async Task<Guid[]> Missing(SubloomDbContext db, Guid owner, Guid[] ids)
    {
        var shared = db.Shared(owner);
        var visible = await db.Resources.Where(s => ids.Contains(s.Id) &&
            (s.OwnerId == owner || shared.Contains(s.Id))).Select(s => s.Id).ToArrayAsync();
        return ids.Except(visible).ToArray();
    }

    private static async Task<(string Yaml, string Inputs, string? Header)> Render(SubloomDbContext db, Guid owner, Profile p)
    {
        var inputs = await SnapshotIds(db, owner, p);
        var (document, sources) = await ResolveSources(db, owner, p);
        if (sources.Any(s => s.Content == "")) throw new InvalidDataException("依赖尚无有效快照，请先刷新");
        var rules = await db.OwnedRules(owner, document.RuleBindings.Select(b => b.RulesetId).ToArray()).ToArrayAsync();
        if (rules.Any(r => r.Content == "")) throw new InvalidDataException("依赖尚无有效快照，请先刷新");
        var header = p.InfoOptions?.GenerateUserInfoHeader == true
            ? SubscriptionInfo.Aggregate(sources.Where(s => s.Remote).Select(s => s.UserInfo)) : null;
        return (ProfileBuilder.Build(document, sources, rules, DateTimeOffset.UtcNow), inputs, header);
    }

    private static async Task<(Profile, Source[])> ResolveSources(SubloomDbContext db, Guid owner, Profile p)
    {
        var ids = References(p);
        if ((await Missing(db, owner, ids)).Length > 0) throw new InvalidDataException("依赖缺失或未获授权");
        var disabled = await db.Resources.Where(r => ids.Contains(r.Id) && !r.Enabled).Select(r => r.Id).ToArrayAsync();
        var document = ExcludeResources(p, disabled);
        var sources = await db.OwnedSources(owner, document.SourceIds).ToArrayAsync();
        return (document, sources);
    }

    private static Profile ExcludeResources(Profile p, Guid[] excluded) => p with
    {
        SourceIds = p.SourceIds.Except(excluded).ToArray(),
        RuleBindings = p.RuleBindings.Where(b => !excluded.Contains(b.RulesetId)).ToArray(),
        Collections = p.Collections.Select(c => c with
        {
            Inputs = c.Inputs.Where(i => !excluded.Contains(i.SourceId ?? Guid.Empty)
                && !(i.Kind == "source" && excluded.Contains(i.Id ?? Guid.Empty))).ToArray()
        }).ToArray()
    };

    private static async Task<string> SnapshotIds(SubloomDbContext db, Guid owner, Profile p)
    {
        var ids = References(p);
        var shared = db.Shared(owner);
        var enabled = db.Resources.Where(r => r.Enabled && ids.Contains(r.Id) &&
            (r.OwnerId == owner || shared.Contains(r.Id))).Select(r => r.Id);
        var inputs = await db.Sources.Where(s => enabled.Contains(s.Id)).Select(s => s.SnapshotId)
            .Concat(db.Rulesets.Where(s => enabled.Contains(s.Id)).Select(s => s.SnapshotId)).ToArrayAsync();
        return JsonSerializer.Serialize(inputs.Order());
    }

    internal static async Task<Guid[]> Invalidate(SubloomDbContext db, Guid resource, bool block = false, Guid? recipient = null)
    {
        var ids = db.Dependencies.Where(d => d.Published && d.ResourceId == resource).Select(d => d.ProfileId);
        var affected = db.Profiles.Where(p => ids.Contains(p.Id) && (recipient == null || p.OwnerId == recipient));
        await affected.ExecuteUpdateAsync(u => u.SetProperty(p => p.Change, p => p.Change + 1)
            .SetProperty(p => p.Pending, true).SetProperty(p => p.Blocked, p => block || p.Blocked));
        return await affected.Select(p => p.Id).ToArrayAsync();
    }

    internal static async Task Rebuild(SubloomDbContext db, IEnumerable<Guid> ids, string trigger, ILogger<LibraryProfile> log)
    {
        foreach (var id in ids.Distinct())
        {
            db.ChangeTracker.Clear();
            var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id);
            if (p?.PublishedRevisionId == null || !p.Pending) continue;
            var revision = (await db.Revisions.FindAsync(p.PublishedRevisionId))!;
            var document = JsonSerializer.Deserialize<Profile>(revision.Document)!;
            var started = DateTime.UtcNow;
            try
            {
                var result = await Render(db, p.OwnerId, document);
                StoreBuild(db, p, revision, result);
            }
            catch (Exception ex) when (InputError(ex))
            {
                p.Error = Describe(ex, id).Message;
            }
            p.Pending = false;
            p.Change++;
            db.Tasks.Add(new(Guid.NewGuid(), p.OwnerId, p.Id, trigger, "构建", started, DateTime.UtcNow, p.Error));
            try
            {
                await db.SaveChangesAsync();
                log.Log(p.Error == null ? LogLevel.Information : LogLevel.Warning,
                    "配置 {Profile} {Trigger}重建{Result}，{Elapsed}ms", id, trigger,
                    p.Error == null ? "成功" : "失败，详见任务记录", (long)(DateTime.UtcNow - started).TotalMilliseconds);
            }
            catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
        }
    }

    private static async Task<int> DistributionStatus(SubloomDbContext db, Guid owner, Build build, bool blocked)
    {
        var snapshots = JsonSerializer.Deserialize<Guid[]>(build.Inputs)!;
        var ids = await db.Snapshots.Where(s => snapshots.Contains(s.Id)).Select(s => s.ResourceId).ToArrayAsync();
        if (ids.Length != snapshots.Length || (await Missing(db, owner, ids)).Length > 0) return 404;
        if (blocked || await db.Resources.AnyAsync(s => ids.Contains(s.Id) && !s.Enabled)) return 503;
        return 200;
    }
}
