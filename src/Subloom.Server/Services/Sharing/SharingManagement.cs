using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Services.Sharing;

internal record ShareObject(Guid Id, Guid OwnerId, string Name, string Kind);

internal sealed partial class SharingService
{
    private async Task<ShareObject[]> Objects(Guid user)
    {
        var shared = db.Shared(user);
        return [.. await db.Sources.Where(x => x.OwnerId == user || shared.Contains(x.Id))
            .Select(x => new ShareObject(x.Id, x.OwnerId, x.Name, "订阅源")).ToArrayAsync(),
            .. await db.Rulesets.Where(x => x.OwnerId == user || shared.Contains(x.Id))
                .Select(x => new ShareObject(x.Id, x.OwnerId, x.Name, "规则碎片")).ToArrayAsync(),
            .. await db.Profiles.Where(x => x.PublishedRevisionId != null && (x.OwnerId == user || shared.Contains(x.Id)))
                .Select(x => new ShareObject(x.Id, x.OwnerId, x.Name, "配置")).ToArrayAsync()];
    }

    internal async Task<object> ManagementAsync(Guid user)
    {
        var objects = (await Objects(user)).ToDictionary(x => x.Id);
        var owned = objects.Values.Where(x => x.OwnerId == user).ToArray();
        var ids = owned.Select(x => x.Id).ToArray();
        var grants = await db.Grants.Where(g => g.UserId == user || ids.Contains(g.ResourceId)).ToListAsync();
        var people = grants.Select(g => g.UserId).Concat(objects.Values.Select(x => x.OwnerId)).Distinct().ToArray();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        var profiles = objects.Values.Where(x => x.Kind == "配置").Select(x => x.Id).ToArray();
        var edges = await db.Dependencies.Where(d => d.Published && profiles.Contains(d.ProfileId)).ToListAsync();
        var missing = (await db.MissingProfileGrants().Where(g => g.UserId == user || ids.Contains(g.ResourceId))
            .Select(g => new GrantKey(g.ResourceId, g.UserId)).ToListAsync()).ToHashSet();
        var blocked = await db.Profiles.Where(p => profiles.Contains(p.Id) && p.Blocked)
            .Select(p => p.Id).ToListAsync();
        var access = grants.Select(g => (g.ResourceId, g.UserId)).ToHashSet();
        var rows = grants.Where(g => objects.ContainsKey(g.ResourceId)).Select(g =>
        {
            var item = objects[g.ResourceId];
            var incoming = g.UserId == user;
            var related = item.Kind == "配置"
                ? edges.Where(d => d.ProfileId == item.Id).Select(d => d.ResourceId)
                : edges.Where(d => d.ResourceId == item.Id && access.Contains((d.ProfileId, g.UserId))).Select(d => d.ProfileId);
            return new
            {
                item.Id, item.Kind, item.Name, incoming, g.UserId, g.Automatic, g.Created,
                blocked = blocked.Contains(item.Id), missing = missing.Contains(new(item.Id, g.UserId)),
                person = names[incoming ? item.OwnerId : g.UserId],
                related = related.Where(objects.ContainsKey).Select(id => new { id, objects[id].Name, objects[id].Kind })
            };
        });
        return new { owned, rows };
    }

    internal async Task<object> BatchAsync(Guid owner, BatchShare input, bool preview)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = input.UserId;
        var ids = input.Ids.Distinct().ToArray();
        if (ids.Length == 0 || !await Recipients(owner).AnyAsync(u => u.Id == user))
            throw new EntityNotFoundException();
        var available = (await Objects(owner)).ToDictionary(x => x.Id);
        if (ids.Any(id => !available.TryGetValue(id, out var item) || item.OwnerId != owner))
            throw new EntityNotFoundException();
        var dependencies = await db.Dependencies.Where(d => d.Published && ids.Contains(d.ProfileId))
            .Select(d => d.ResourceId).Distinct().ToArrayAsync();
        var missing = (await Profiles.DependencyService.Missing(db, user, dependencies)).Except(ids).ToArray();
        var own = missing.Where(id => available.TryGetValue(id, out var item) && item.OwnerId == owner).ToArray();
        if (preview) return new { missing, own, items = missing.Where(available.ContainsKey).Select(id => available[id]) };
        if (missing.Length != own.Length || !missing.ToHashSet().SetEquals(input.Dependencies))
            throw new InvalidInputException("依赖已变化或无权转授，请重新核对");
        var all = ids.Concat(missing).ToArray();
        var existing = await db.Grants.Where(g => g.UserId == user && all.Contains(g.ResourceId)).ToListAsync();
        foreach (var g in existing.Where(g => g.Automatic))
            db.Entry(g).Property(a => a.Automatic).CurrentValue = false;
        foreach (var id in all.Except(existing.Select(g => g.ResourceId)))
            db.Grants.Add(new(id, user, DateTime.UtcNow, !ids.Contains(id)));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return new { count = all.Length };
    }

    internal async Task PromoteAsync(Guid owner, GrantSelection input)
    {
        var updated = await db.Grants.Where(g => g.UserId == input.UserId && g.ResourceId == input.ResourceId &&
            g.Automatic && g.Created == input.Created &&
            db.Resources.Any(r => r.Id == g.ResourceId && r.OwnerId == owner) &&
            db.Users.Any(u => u.Id == g.UserId && u.DisabledAt == null))
            .ExecuteUpdateAsync(u => u.SetProperty(g => g.Automatic, false));
        if (updated == 0) throw new WriteConflictException();
    }

    internal async Task<object> RevokeBatchAsync(Guid owner, GrantSelection[] keys, bool preview)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var selected = keys.ToLookup(k => new GrantKey(k.ResourceId, k.UserId));
        var ids = keys.Select(k => k.ResourceId).Distinct().ToArray();
        var count = await db.Resources.CountAsync(r => ids.Contains(r.Id) && r.OwnerId == owner)
            + await db.Profiles.CountAsync(p => ids.Contains(p.Id) && p.OwnerId == owner);
        if (ids.Length == 0 || count != ids.Length) throw new EntityNotFoundException();
        var existing = await db.Grants.Where(g => ids.Contains(g.ResourceId))
            .ToDictionaryAsync(g => new GrantKey(g.ResourceId, g.UserId));
        List<Grant> grants = [];
        foreach (var group in selected)
        {
            existing.TryGetValue(group.Key, out var grant);
            if (group.Any(k => (k.Created.HasValue && k.Created != grant?.Created) ||
                               (k.Automatic.HasValue && k.Automatic != grant?.Automatic)))
                throw new WriteConflictException();
            if (grant != null) grants.Add(grant);
        }
        db.Grants.RemoveRange(grants);
        await db.SaveChangesAsync();
        var impact = await cleanup.ReconcileAsync();
        if (!preview) await tx.CommitAsync();
        else await tx.RollbackAsync();
        return new { grants = grants.Count + impact.Grants, impact.Profiles, impact.Links };
    }
}
