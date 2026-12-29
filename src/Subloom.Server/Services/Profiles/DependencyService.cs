using Microsoft.EntityFrameworkCore;
using Subloom.Core;

namespace Subloom.Server.Services.Profiles;

internal static class DependencyService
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

    internal static async Task<Guid[]> Invalidate(SubloomDbContext db, Guid resource, bool block = false, Guid? recipient = null)
    {
        var ids = db.Dependencies.Where(d => d.Published && d.ResourceId == resource).Select(d => d.ProfileId);
        var affected = db.Profiles.Where(p => ids.Contains(p.Id) && (recipient == null || p.OwnerId == recipient));
        await affected.ExecuteUpdateAsync(u => u.SetProperty(p => p.Change, p => p.Change + 1)
            .SetProperty(p => p.Pending, true).SetProperty(p => p.Blocked, p => block || p.Blocked));
        return await affected.Select(p => p.Id).ToArrayAsync();
    }
}
