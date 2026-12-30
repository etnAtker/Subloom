using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Subloom.Core;

namespace Subloom.Server;

internal record ResourceCatalog(SourceItem[] Sources, RuleItem[] Rules, StateItem[] States);
internal record StateItem(Guid Id, bool Source, bool Enabled, bool Owned, bool Remote, string? Detected, StatusItem? Settings,
    string? SharedBy, DateTime? UpdatedAt);
internal record StatusItem(string? Error, string? Notice, Guid? MirrorId, DateTime? LastSuccessAt, DateTime? NextFetchAt);
internal record SourceItem(Guid Id, string Name, string Prefix, bool HasContent);
internal record RuleItem(Guid Id, string Name, int Count, bool HasMatch, bool HasContent);

public static class ResourceQueries
{
    public static IQueryable<Guid> Shared(this SubloomDbContext db, Guid owner) => db.Grants.Where(g => g.UserId == owner).Select(g => g.ResourceId);
    internal static IQueryable<ResourceState> VisibleResources(this SubloomDbContext db, Guid owner) =>
        db.Resources.Where(r => r.OwnerId == owner || db.Shared(owner).Contains(r.Id));
    public static IQueryable<LocalSource> AvailableSources(this SubloomDbContext db, Guid owner) =>
        db.Sources.Where(s => s.OwnerId == owner || db.Shared(owner).Contains(s.Id));
    public static IQueryable<LocalRuleset> AvailableRules(this SubloomDbContext db, Guid owner) =>
        db.Rulesets.Where(s => s.OwnerId == owner || db.Shared(owner).Contains(s.Id));

    public static IQueryable<Source> OwnedSources(this SubloomDbContext db, Guid owner, Guid[]? selected = null) =>
        from s in (selected == null ? db.AvailableSources(owner) : db.AvailableSources(owner).Where(x => selected.Contains(x.Id)))
        join state in db.Resources on s.Id equals state.Id
        join snapshot in db.Snapshots on s.SnapshotId equals snapshot.Id into history
        from current in history.DefaultIfEmpty()
        select new Source(s.Id, s.Name, s.Prefix, current == null ? "" : current.Content, state.Url != null, current == null ? null : current.UserInfo);

    public static IQueryable<Ruleset> OwnedRules(this SubloomDbContext db, Guid owner, Guid[]? selected = null) =>
        from r in (selected == null ? db.AvailableRules(owner) : db.AvailableRules(owner).Where(x => selected.Contains(x.Id)))
        join snapshot in db.Snapshots on r.SnapshotId equals snapshot.Id into history
        from current in history.DefaultIfEmpty()
        select new Ruleset(r.Id, r.Name, current == null ? "" : current.Content);

    internal static async Task<ResourceCatalog> ResourceItemsAsync(this SubloomDbContext db, Guid owner,
        bool source, Guid[]? ids, IMemoryCache cache)
    {
        var states = db.VisibleResources(owner).Where(r => r.Source == source);
        if (ids != null) states = states.Where(r => ids.Contains(r.Id));
        var status = await states.Select(r => new StateItem(r.Id, r.Source, r.Enabled, r.OwnerId == owner,
            r.Url != null, r.Detected, r.OwnerId == owner
                ? new StatusItem(r.Error, r.Notice, r.MirrorId, r.LastSuccessAt, r.NextFetchAt) : null,
            r.OwnerId == owner ? null : db.Users.Where(u => u.Id == r.OwnerId).Select(u => u.Name).FirstOrDefault(),
            r.LastChangedAt ?? r.LastSuccessAt)).ToArrayAsync();
        if (source)
        {
            var sources = db.AvailableSources(owner);
            if (ids != null) sources = sources.Where(s => ids.Contains(s.Id));
            var items = await sources.Select(s => new SourceItem(s.Id, s.Name, s.Prefix, s.SnapshotId != null)).ToArrayAsync();
            return new(items, [], status);
        }
        var rules = db.AvailableRules(owner);
        if (ids != null) rules = rules.Where(r => ids.Contains(r.Id));
        var rows = await rules.Select(r => new { r.Id, r.Name, r.SnapshotId }).ToArrayAsync();
        var stats = new Dictionary<Guid, (int Count, bool HasMatch)>();
        var missing = new List<Guid>();
        foreach (var id in rows.Select(r => r.SnapshotId).OfType<Guid>().Distinct())
        {
            if (cache.TryGetValue(id, out (int, bool) cached)) stats[id] = cached;
            else missing.Add(id);
        }
        if (missing.Count > 0)
        {
            await foreach (var snapshot in db.Snapshots.Where(s => missing.Contains(s.Id))
                .Select(s => new { s.Id, s.Content }).AsAsyncEnumerable())
            {
                var lines = snapshot.Content.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var value = (lines.Count(line => !line.StartsWith('#')), lines.Contains("MATCH", StringComparer.OrdinalIgnoreCase));
                stats[snapshot.Id] = cache.Set(snapshot.Id, value, TimeSpan.FromMinutes(30));
            }
        }
        var summaries = rows.Select(r =>
        {
            var value = stats.GetValueOrDefault(r.SnapshotId ?? Guid.Empty);
            return new RuleItem(r.Id, r.Name, value.Count, value.HasMatch, r.SnapshotId != null);
        }).ToArray();
        return new([], summaries, status);
    }
}
