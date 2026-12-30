using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Services.Resources;

internal record ResourceReference(string Name, bool Draft, bool Published);
internal record NodeSummary(string Name, string NodeId, Guid SourceId, string Type);

internal sealed class ResourceService(SubloomDbContext db, ProfileBuildService builder)
{
    internal Task<List<Ruleset>> ListRulesAsync(Guid owner) => db.OwnedRules(owner).ToListAsync();

    internal IQueryable<ResourceState> VisibleTo(Guid owner) => db.VisibleResources(owner);

    internal async Task<Guid> CreateAsync(Guid owner, ResourceInput input, bool source)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写名称");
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
        return id;
    }

    internal async Task UpdateAsync(Guid owner, Guid id, ResourceInput input, bool source)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写名称");
        if (source) YamlConfig.Parse(new Source(id, input.Name, input.Prefix, input.Content));
        else ProfileBuilder.Rules(new Ruleset(id, input.Name, input.Content), "DIRECT");

        await using var tx = await db.Database.BeginTransactionAsync();
        var state = await db.Resources.SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == owner);
        if (state == null || state.Url != null || state.Source != source) throw new EntityNotFoundException();
        var snapshot = await SnapshotStorage.Save(db, new(Guid.NewGuid(), id, input.Content, DateTime.UtcNow));
        state.LastChangedAt = DateTime.UtcNow;
        state.Change++;
        if (source)
        {
            var row = await db.Sources.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) throw new EntityNotFoundException();
            if (row.Prefix == input.Prefix && row.Name == input.Name &&
                (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return;
            db.Entry(row).CurrentValues.SetValues(row with
                { Name = input.Name, Prefix = input.Prefix, SnapshotId = snapshot.Id });
        }
        else
        {
            var row = await db.Rulesets.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) throw new EntityNotFoundException();
            if (row.Name == input.Name && (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return;
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, SnapshotId = snapshot.Id });
        }
        await db.SaveChangesAsync();
        var affected = await DependencyService.Invalidate(db, id);
        await tx.CommitAsync();
        await builder.RebuildAsync(affected, "本地修改");
    }

    internal async Task<string> ContentAsync(Guid owner, Guid id)
    {
        var state = await VisibleTo(owner).Where(r => r.Id == id)
            .Select(r => new { r.Source, r.OwnerId }).SingleOrDefaultAsync() ?? throw new EntityNotFoundException();
        if (!state.Source)
            return (await db.OwnedRules(owner, [id]).SingleOrDefaultAsync())?.Content ?? throw new EntityNotFoundException();
        var row = await db.OwnedSources(owner, [id]).SingleOrDefaultAsync() ?? throw new EntityNotFoundException();
        return VisibleContent(row, state.OwnerId == owner).Content;
    }

    private static Source VisibleContent(Source row, bool owned) => owned || row.Content == "" ? row :
        row with { Content = YamlConfig.NodeContent(row.Content) };

    internal async Task<Source[]> ListSourcesAsync(Guid owner)
    {
        var own = await db.Sources.Where(s => s.OwnerId == owner).Select(s => s.Id).ToListAsync();
        var rows = await db.OwnedSources(owner).ToListAsync();
        return rows.Select(s => VisibleContent(s, own.Contains(s.Id))).ToArray();
    }

    internal async Task SetEnabledAsync(Guid owner, Guid id, bool enabled)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var r = await db.Resources.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (r == null) throw new EntityNotFoundException();
        if (r.Enabled == enabled) return;
        r.Enabled = enabled;
        r.Change++;
        r.NextFetchAt = UpdateSchedule.Next(r);
        var affected = await DependencyService.Invalidate(db, id, !enabled);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await builder.RebuildAsync(affected, "启停");
    }

    internal async Task DeleteAsync(Guid owner, Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var resource = await db.Resources.SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == owner);
        if (resource == null) throw new EntityNotFoundException();
        if (await db.Dependencies.AnyAsync(d => d.ResourceId == id)) throw new InvalidInputException("请先解除草稿和发布版本的引用");
        await db.Grants.Where(g => g.ResourceId == id).ExecuteDeleteAsync();
        await db.Sources.Where(s => s.Id == id).ExecuteDeleteAsync();
        await db.Rulesets.Where(r => r.Id == id).ExecuteDeleteAsync();
        db.Resources.Remove(resource);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    internal async Task<IEnumerable<ResourceReference>> ReferencesAsync(Guid owner, Guid id)
    {
        if (!await db.Resources.AnyAsync(x => x.Id == id && x.OwnerId == owner)) throw new EntityNotFoundException();
        var references = await (from d in db.Dependencies
                                join p in db.Profiles on d.ProfileId equals p.Id
                                where d.ResourceId == id
                                select new { d.ProfileId, name = p.OwnerId == owner ? p.Name : "其他用户的配置", d.Published }).ToListAsync();
        return references.GroupBy(r => r.ProfileId).Select(group => new ResourceReference(
            group.First().name,
            group.Any(r => !r.Published),
            group.Any(r => r.Published)
        )).OrderBy(r => r.Name);
    }

    internal async Task<IEnumerable<NodeSummary>> NodesAsync(Guid owner, Guid id)
    {
        var source = (await db.OwnedSources(owner).ToListAsync()).FirstOrDefault(s => s.Id == id);
        if (source == null) throw new EntityNotFoundException();
        if (source.Content == "") return [];
        return YamlConfig.Parse(source).Select(n => new NodeSummary(n.Name, n.NodeId, n.SourceId, n.Type));
    }
}
