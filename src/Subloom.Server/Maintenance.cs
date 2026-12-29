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

internal static partial class LibraryEndpoints
{
    private static void MapMaintenance(RouteGroupBuilder api)
    {
        var system = api.MapGroup("/maintenance").RequireAuthorization("admin");
        system.MapGet("/retention", Maintenance.Policy);
        system.MapPut("/retention", async (Retention policy, SubloomDbContext db) =>
        {
            if (policy.Id != 1 || new[] { policy.Revisions, policy.Builds, policy.Sources, policy.Rulesets, policy.Days }
                .Any(x => x < 0)) return Results.BadRequest("保留值不能为负数");
            var old = await db.Policies.SingleOrDefaultAsync();
            if (old == null) db.Policies.Add(policy);
            else db.Entry(old).CurrentValues.SetValues(policy);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        system.MapPost("/cleanup", Maintenance.Clean);
        system.MapPost("/backup", Maintenance.Backup);
        api.MapGet("/profiles/{id:guid}/history", async (Guid id, ClaimsPrincipal user, SubloomDbContext db) =>
        {
            var owner = Owner(user);
            var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
            if (p == null) return Results.NotFound();
            var revisions = await db.Revisions.Where(r => r.ProfileId == id).OrderByDescending(r => r.Created).ToListAsync();
            var rows = new List<object>();
            foreach (var r in revisions)
            {
                var document = JsonSerializer.Deserialize<Profile>(r.Document)!;
                if ((await Missing(db, owner, References(document))).Length > 0) continue;
                var builds = await db.Builds.Where(b => b.RevisionId == r.Id).OrderByDescending(b => b.Created)
                    .Select(b => new { b.Id, b.Created, b.Inputs }).ToArrayAsync();
                rows.Add(new { r.Id, r.Created, current = p.PublishedRevisionId == r.Id, builds });
            }
            return Results.Ok(rows);
        });
        api.MapPost("/profiles/{id:guid}/restore/{revision:guid}", async (Guid id, Guid revision, int version,
            SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            var p = await db.Profiles.SingleOrDefaultAsync(p => p.Id == id && p.OwnerId == owner);
            var r = await db.Revisions.SingleOrDefaultAsync(r => r.ProfileId == id && r.Id == revision);
            if (p == null || r == null) return Results.NotFound();
            var document = JsonSerializer.Deserialize<Profile>(r.Document)!;
            if ((await Missing(db, owner, References(document))).Length > 0) return Results.NotFound();
            return await SaveDraft(new(id, p.Name, version, document), db, user);
        });
        api.MapDelete("/profiles/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = Owner(user);
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await db.Profiles.Where(p => p.Id == id && p.OwnerId == me).ExecuteDeleteAsync() == 0)
                return Results.NotFound();
            await db.Grants.Where(g => g.ResourceId == id).ExecuteDeleteAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
    }
}
