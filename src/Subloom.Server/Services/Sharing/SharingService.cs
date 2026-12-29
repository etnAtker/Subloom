using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Subloom.Server.Services.Profiles;
using Subloom.Server.Services.Resources;

namespace Subloom.Server.Services.Sharing;

internal record GrantInfo(Guid Id, string Name, DateTime Created);
internal record ShareImpact(Guid[] Missing, Guid[] Own, int Affected, int Shared);

internal sealed class SharingService(SubloomDbContext db)
{
    internal IQueryable<Account> Recipients(Guid owner) =>
        db.Users.Where(u => u.Id != owner && u.DisabledAt == null);

    private async Task<bool> Owns(Guid owner, Guid id) =>
        await db.Resources.AnyAsync(r => r.OwnerId == owner && r.Id == id) ||
        await db.Profiles.AnyAsync(p => p.OwnerId == owner && p.Id == id && p.PublishedRevisionId != null);

    private async Task<Guid[]> MissingForShare(Guid profileId, Guid user)
    {
        var ids = await db.Dependencies.Where(d => d.ProfileId == profileId && d.Published)
            .Select(d => d.ResourceId).ToArrayAsync();
        return ids.Length == 0 ? [] : await DependencyService.Missing(db, user, ids);
    }

    internal async Task<GrantInfo[]> ListAsync(Guid owner, Guid id)
    {
        if (!await Owns(owner, id)) throw new EntityNotFoundException();
        return await (from g in db.Grants join u in db.Users on g.UserId equals u.Id
                                 where g.ResourceId == id select new GrantInfo(u.Id, u.Name, g.Created)).ToArrayAsync();
    }

    internal async Task<ShareImpact> InspectAsync(Guid owner, Guid id, Guid recipient)
    {
        if (!await Owns(owner, id)) throw new EntityNotFoundException();
        var missing = await MissingForShare(id, recipient);
        var own = await db.Resources.Where(r => r.OwnerId == owner && missing.Contains(r.Id))
            .Select(r => r.Id).ToArrayAsync();
        var affected = await (from d in db.Dependencies join p in db.Profiles on d.ProfileId equals p.Id
                              where d.ResourceId == id && p.OwnerId == recipient
                              select p.Id).Distinct().CountAsync();
        var shared = await (from d in db.Dependencies join g in db.Grants on d.ProfileId equals g.ResourceId
                            where d.Published && d.ResourceId == id && g.UserId == recipient select g).CountAsync();
        return new(missing, own, affected, shared);
    }

    internal async Task GrantAsync(Guid owner, Guid id, GrantInput input)
    {
        var recipient = input.UserId;
        await using var tx = await db.Database.BeginTransactionAsync();
        if (recipient == owner || !await Owns(owner, id) ||
            !await db.Users.AnyAsync(u => u.Id == recipient && u.DisabledAt == null)) throw new EntityNotFoundException();
        var missing = await MissingForShare(id, recipient);
        if (!missing.ToHashSet().SetEquals(input.Dependencies) ||
            await db.Resources.CountAsync(r => missing.Contains(r.Id) && r.OwnerId == owner) != missing.Length)
            throw new InvalidInputException("缺少依赖授权，或无权转授所选资源");
        foreach (var resource in missing.Append(id))
        {
            if (await db.Grants.FindAsync(resource, recipient) != null) continue;
            db.Grants.Add(new(resource, recipient, DateTime.UtcNow));
            await DependencyService.Invalidate(db, resource, recipient: recipient);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    internal async Task RevokeAsync(Guid owner, Guid id, Guid recipient)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!await Owns(owner, id)) throw new EntityNotFoundException();
        await db.Grants.Where(g => g.UserId == recipient && g.ResourceId == id).ExecuteDeleteAsync();
        await DependencyService.Invalidate(db, id, true, recipient);
        await tx.CommitAsync();
    }

    internal async Task<List<object>> SharedProfilesAsync(Guid owner)
    {
        var shared = db.Shared(owner);
        var rows = await (from p in db.Profiles join r in db.Revisions on p.PublishedRevisionId equals r.Id
                          where shared.Contains(p.Id) select new { p.Id, p.Name, r.Document }).ToArrayAsync();
        var visible = new List<object>();
        foreach (var p in rows)
            if ((await MissingForShare(p.Id, owner)).Length == 0)
                visible.Add(new { p.Id, p.Name, document = JsonSerializer.Deserialize<Profile>(p.Document) });
        return visible;
    }

    internal async Task<Guid> CopyProfileAsync(Guid owner, Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var shared = db.Shared(owner);
        var row = await (from p in db.Profiles join r in db.Revisions on p.PublishedRevisionId equals r.Id
                         where p.Id == id && (p.OwnerId == owner || shared.Contains(id))
                         select new { p.Name, r.Document }).SingleOrDefaultAsync();
        if (row == null || (await MissingForShare(id, owner)).Length != 0) throw new EntityNotFoundException();
        var copy = new LibraryProfile { Name = row.Name + " 副本", OwnerId = owner, Version = 1, Draft = row.Document };
        db.Profiles.Add(copy);
        await DependencyService.Index(db, copy.Id, JsonSerializer.Deserialize<Profile>(copy.Draft)!, false);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return copy.Id;
    }

    internal async Task<Guid> CopyRulesetAsync(Guid owner, Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var rule = await db.AvailableRules(owner).SingleOrDefaultAsync(r => r.Id == id);
        if (rule == null) throw new EntityNotFoundException();
        var original = (await db.Resources.FindAsync(id))!;
        var copy = new ResourceState { Id = Guid.NewGuid(), OwnerId = owner, Url = original.Url,
            UserAgent = original.UserAgent, Headers = original.Headers, Format = original.Format,
            Zone = original.Zone, Cron = original.Cron, AgentId = original.AgentId, MirrorId = original.MirrorId };
        copy.NextFetchAt = UpdateSchedule.Next(copy);
        db.Resources.Add(copy);
        Snapshot? snapshot = null;
        if (original.Url == null)
        {
            var current = (await db.Snapshots.FindAsync(rule.SnapshotId))!;
            snapshot = new(Guid.NewGuid(), copy.Id, current.Content, DateTime.UtcNow);
            db.Snapshots.Add(snapshot);
        }
        db.Rulesets.Add(new(copy.Id, owner, rule.Name + " 副本", snapshot?.Id));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return copy.Id;
    }
}
