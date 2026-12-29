using Subloom.Core;

namespace Subloom.Server;

public static class ResourceQueries
{
    public static IQueryable<Guid> Shared(this SubloomDbContext db, Guid owner) => db.Grants.Where(g => g.UserId == owner).Select(g => g.ResourceId);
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
}
