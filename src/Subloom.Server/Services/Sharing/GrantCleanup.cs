using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Services.Sharing;

internal sealed class GrantCleanup(SubloomDbContext db, ProfileBuildService builder)
{
    // 只有同一所有者共享的配置可以维持自动授权，第三方引用不能延长它。
    internal IQueryable<Grant> Orphans(Guid? excludingProfile = null) =>
        from g in db.Grants
        join r in db.Resources on g.ResourceId equals r.Id
        where g.Automatic && !(from d in db.Dependencies
            join p in db.Profiles on d.ProfileId equals p.Id
            join a in db.Grants on p.Id equals a.ResourceId
            where d.Published && p.Id != excludingProfile && d.ResourceId == r.Id && p.OwnerId == r.OwnerId
                && a.UserId == g.UserId && p.PublishedRevisionId != null
            select a).Any()
        select g;

    private IQueryable<Dependency> LostReferences() =>
        from d in db.Dependencies
        join p in db.Profiles on d.ProfileId equals p.Id
        where !db.Resources.Any(r => r.Id == d.ResourceId && (r.OwnerId == p.OwnerId ||
            db.Grants.Any(g => g.UserId == p.OwnerId && g.ResourceId == r.Id)))
        select d;

    internal async Task RepairAsync()
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await ReconcileAsync();
        await tx.CommitAsync();
    }

    // 清理的是配置所有者失去的外部资源，不会改变其自有资源的自动授权来源。
    internal async Task<(int Grants, int Profiles, int Links)> ReconcileAsync()
    {
        var removed = await Orphans().ExecuteDeleteAsync();
        var lost = await LostReferences().ToListAsync();
        var affected = lost.GroupBy(d => d.ProfileId).ToArray();
        foreach (var group in affected)
            await CleanProfile((await db.Profiles.FindAsync(group.Key))!, group.ToArray());
        if (affected.Length > 0) await db.SaveChangesAsync();
        var links = await db.Links.Where(t => !t.Revoked && t.UserId != null &&
            !db.Grants.Any(g => g.ResourceId == t.ProfileId && g.UserId == t.UserId))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Revoked, true));
        return (removed, affected.Length, links);
    }

    private async Task CleanProfile(LibraryProfile profile, Dependency[] lost)
    {
        var ids = lost.Select(d => d.ResourceId).Distinct().ToArray();
        Profile Clean(string json) => ProfileBuildService.ExcludeResources(JsonSerializer.Deserialize<Profile>(json)!, ids);
        profile.Version++;
        if (lost.Any(d => !d.Published))
        {
            var draft = Clean(profile.Draft);
            profile.Draft = JsonSerializer.Serialize(draft);
            profile.Diagnostic = null;
            await DependencyService.Index(db, profile.Id, draft, false);
        }
        if (!lost.Any(d => d.Published)) return;

        profile.Change++;
        var old = await db.Revisions.FindAsync(profile.PublishedRevisionId);
        profile.CurrentBuildId = null;
        profile.Blocked = true;
        profile.Pending = false;
        if (old == null)
        {
            profile.PublishedRevisionId = null;
            await db.Dependencies.Where(d => d.ProfileId == profile.Id && d.Published).ExecuteDeleteAsync();
            return;
        }

        var started = DateTime.UtcNow;
        var document = Clean(old.Document);
        var revision = new Revision(Guid.NewGuid(), profile.Id, JsonSerializer.Serialize(document), started);
        db.Revisions.Add(revision);
        profile.PublishedRevisionId = revision.Id;
        await DependencyService.Index(db, profile.Id, document, true);
        try
        {
            var result = await builder.Render(profile.OwnerId, document);
            builder.StoreBuild(profile, revision, result);
        }
        catch (Exception ex) when (InputDiagnostics.InputError(ex))
        {
            profile.Error = InputDiagnostics.Describe(ex, profile.Id).Message;
            db.Tasks.Add(new(Guid.NewGuid(), profile.OwnerId, profile.Id, "撤销共享", "暂停分发", started, DateTime.UtcNow, profile.Error));
            return;
        }
        db.Tasks.Add(new(Guid.NewGuid(), profile.OwnerId, profile.Id, "撤销共享", "重新发布", started, DateTime.UtcNow, null));
    }
}
