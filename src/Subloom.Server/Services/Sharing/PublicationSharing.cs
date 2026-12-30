using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Services.Sharing;

internal record GrantChange(Guid ResourceId, Guid UserId, string Resource, string Person);
internal record PublicationChanges(GrantChange[] Added, GrantChange[] Removed);

internal sealed partial class SharingService
{
    internal async Task<PublicationChanges> PublicationAsync(Guid owner, Guid id)
    {
        if (!await db.Profiles.AnyAsync(p => p.Id == id && p.OwnerId == owner)) throw new EntityNotFoundException();
        var recipients = await (from g in db.Grants join u in db.Users on g.UserId equals u.Id
            where g.ResourceId == id select new { u.Id, u.Name, u.DisabledAt }).ToListAsync();
        if (recipients.Count == 0) return new([], []);
        var draft = await db.Dependencies.Where(d => d.ProfileId == id && !d.Published)
            .Select(d => d.ResourceId).ToArrayAsync();
        var old = await db.Dependencies.Where(d => d.ProfileId == id && d.Published)
            .Select(d => d.ResourceId).ToArrayAsync();
        var addedIds = draft.Except(old).ToArray();
        var dropping = old.Except(draft).ToArray();
        var items = (await Objects(owner)).ToDictionary(x => x.Id);
        List<GrantChange> added = [], removed = [];
        foreach (var user in recipients)
        {
            foreach (var resource in await Profiles.DependencyService.Missing(db, user.Id, addedIds))
            {
                if (!items.TryGetValue(resource, out var item) || item.OwnerId != owner)
                    throw new InvalidInputException($"接收者「{user.Name}」缺少依赖「{item?.Name}」，请原所有者先授权");
                if (user.DisabledAt != null)
                    throw new InvalidInputException($"接收者「{user.Name}」已禁用，无法新增授权");
                added.Add(new(resource, user.Id, item.Name, user.Name));
            }
            if (dropping.Length == 0) continue;
            var automatic = await cleanup.Orphans(id).Where(g => g.UserId == user.Id &&
                dropping.Contains(g.ResourceId)).Select(g => g.ResourceId).ToArrayAsync();
            foreach (var resource in automatic)
                if (items[resource].OwnerId == owner)
                    removed.Add(new(resource, user.Id, items[resource].Name, user.Name));
        }
        return new(added.ToArray(), removed.ToArray());
    }

    internal async Task ConfirmPublicationAsync(Guid owner, Guid id, PublishSharing? approval)
    {
        var changes = await PublicationAsync(owner, id);
        static IEnumerable<GrantKey> Keys(GrantChange[] list) => list.Select(c => new GrantKey(c.ResourceId, c.UserId));
        if (!Keys(changes.Added).ToHashSet().SetEquals(approval?.Added ?? []) ||
            (approval?.Removed != null && !Keys(changes.Removed).ToHashSet().SetEquals(approval.Removed)))
            throw new InvalidInputException("共享依赖已变化，请重新确认发布");
        foreach (var item in changes.Added)
            db.Grants.Add(new(item.ResourceId, item.UserId, DateTime.UtcNow, true));
    }
}
