using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Core;

namespace Subloom.Server;
internal sealed class Maintenance(IServiceScopeFactory scopes, ILogger<Maintenance> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await Clean(scope.ServiceProvider.GetRequiredService<SubloomDbContext>());
            }
            catch (Exception ex) { logger.LogError("定时清理失败，原因 {Reason}", ex.GetBaseException().GetType().Name); }
        }
    }

    public static async Task<Retention> Policy(SubloomDbContext db) => await db.Policies.SingleOrDefaultAsync() ?? new();

    public static async Task<int> Clean(SubloomDbContext db)
    {
        static int Limit(int value) => value == 0 ? int.MaxValue : value;
        var policy = await Policy(db);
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
            var keep = builds.Where(b => !remove.Contains(b.Id)).ToArray();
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

    public static async Task<string> Backup(SubloomDbContext db)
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
