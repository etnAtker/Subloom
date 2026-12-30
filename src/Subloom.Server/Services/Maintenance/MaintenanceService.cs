using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Services.Maintenance;

internal sealed class MaintenanceService(SubloomDbContext db)
{
    internal async Task SetPolicyAsync(Retention policy)
    {
        if (policy.Id != 1 || new[] { policy.Revisions, policy.Builds, policy.Sources, policy.Rulesets, policy.Days }
            .Any(x => x < 0)) throw new InvalidInputException("保留值不能为负数");
        var old = await db.Policies.SingleOrDefaultAsync();
        if (old == null) db.Policies.Add(policy);
        else db.Entry(old).CurrentValues.SetValues(policy);
        await db.SaveChangesAsync();
    }

    internal async Task<Retention> PolicyAsync() => await db.Policies.SingleOrDefaultAsync() ?? new();

    internal async Task<int> CleanAsync()
    {
        static int Limit(int value) => value == 0 ? int.MaxValue : value;
        var policy = await PolicyAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var cutoff = policy.Days == 0 || policy.Days >= DateTime.UtcNow.Ticks / TimeSpan.TicksPerDay
            ? DateTime.MinValue : DateTime.UtcNow.AddDays(-policy.Days);
        var count = await db.AccessLogs.Where(a => a.Created < cutoff).ExecuteDeleteAsync();
        count += await db.Tasks.Where(t => t.Ended < cutoff).ExecuteDeleteAsync();
        var profiles = await db.Profiles.Select(p => new { p.Id, p.CurrentBuildId, p.PublishedRevisionId }).ToListAsync();
        var snapshots = new HashSet<Guid>();
        foreach (var p in profiles)
        {
            var history = db.Revisions.Where(r => r.ProfileId == p.Id);
            var builds = await (from b in db.Builds join r in history on b.RevisionId equals r.Id
                                orderby b.Created descending select new { b.Id, b.RevisionId, b.Inputs }).ToListAsync();
            var remove = builds.Skip(Limit(policy.Builds)).Where(b => b.Id != p.CurrentBuildId).Select(b => b.Id).ToArray();
            count += await db.Builds.Where(b => remove.Contains(b.Id)).ExecuteDeleteAsync();
            var keep = builds.Where((b, index) => index < Limit(policy.Builds) || b.Id == p.CurrentBuildId).ToArray();
            foreach (var b in keep) snapshots.UnionWith(JsonSerializer.Deserialize<Guid[]>(b.Inputs)!);
            var revisions = keep.Select(b => b.RevisionId).ToHashSet();
            var old = (await history.OrderByDescending(r => r.Created).Skip(Limit(policy.Revisions)).Select(r => r.Id)
                .ToListAsync()).Where(id => id != p.PublishedRevisionId && !revisions.Contains(id)).ToArray();
            count += await history.Where(r => old.Contains(r.Id)).ExecuteDeleteAsync();
        }
        var sources = await db.Sources.Select(s => new { s.Id, s.SnapshotId }).ToListAsync();
        var rules = await db.Rulesets.Select(s => new { s.Id, s.SnapshotId }).ToListAsync();
        snapshots.UnionWith(sources.Concat(rules).Select(x => x.SnapshotId).OfType<Guid>());
        var sourceIds = sources.Select(s => s.Id).ToHashSet();
        var ruleIds = rules.Select(s => s.Id).ToHashSet();
        var all = await db.Snapshots.OrderByDescending(s => s.Created).Select(s => new { s.Id, s.ResourceId }).ToListAsync();
        var expired = all.GroupBy(s => s.ResourceId).SelectMany(g =>
            g.Skip(sourceIds.Contains(g.Key) ? Limit(policy.Sources) : ruleIds.Contains(g.Key) ? Limit(policy.Rulesets) : 0))
            .Select(s => s.Id).Where(id => !snapshots.Contains(id)).ToArray();
        count += await db.Snapshots.Where(s => expired.Contains(s.Id)).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return count;
    }

    internal async Task<string> BackupAsync()
    {
        var source = (SqliteConnection)db.Database.GetDbConnection();
        await source.OpenAsync();
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(source.DataSource)!, "backups"));
        var file = $"subloom-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db";
        await using var target = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder.FullName, file), Pooling = false
        }.ToString());
        await target.OpenAsync();
        source.BackupDatabase(target);
        return file;
    }
}
