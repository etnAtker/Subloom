using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Subloom.Server;
using Xunit;

namespace Subloom.Tests;

public class MigrationTests
{
    private const string BeforeMirrors = "20261228114308_DraftDiagnostics";
    private const string Mirrors = "20261229031409_RuleMirrors";

    private static SubloomDbContext Open(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<SubloomDbContext>().UseSqlite(connection)
            .ConfigureWarnings(w => w.Throw(RelationalEventId.NonTransactionalMigrationOperationWarning)).Options);

    [Fact]
    public async Task ExistingGrantsStayManualAndLinksStayWithProfileOwner()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = Open(connection);
        await db.Database.MigrateAsync("20261230022822_ClientUpdateInterval");
        var owner = new Account { Name = "alice", NormalizedName = "ALICE" };
        var recipient = new Account { Name = "bob", NormalizedName = "BOB" };
        var profile = new LibraryProfile { OwnerId = owner.Id, Name = "配置", Draft = "{}" };
        db.AddRange(owner, recipient, profile);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Grants (ResourceId,UserId,Created) VALUES ({profile.Id},{recipient.Id},CURRENT_TIMESTAMP);
            INSERT INTO Links (Id,ProfileId,Token,Note,Revoked) VALUES ({Guid.NewGuid()},{profile.Id},'test','',0);
            """);
        await db.Database.MigrateAsync();
        Assert.False((await db.Grants.SingleAsync()).Automatic);
        Assert.Null((await db.Links.SingleAsync()).UserId);
    }

    [Fact]
    public async Task LocalLibraryUpgradeKeepsSourcesRulesAndSnapshots()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = Open(connection);
        await db.Database.MigrateAsync("20261228102825_LocalLibrary");
        var owner = Guid.NewGuid();
        var source = new LocalSource(Guid.NewGuid(), owner, "订阅", "前缀", Guid.NewGuid());
        var rules = new LocalRuleset(Guid.NewGuid(), owner, "规则", Guid.NewGuid());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Snapshots (Id,ResourceId,Content,Created) VALUES
                ({source.SnapshotId},{source.Id},'nodes',CURRENT_TIMESTAMP),
                ({rules.SnapshotId},{rules.Id},'rules',CURRENT_TIMESTAMP);
            """);
        db.Sources.Add(source);
        db.Rulesets.Add(rules);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await db.Database.MigrateAsync();
        Assert.Equal(source, await db.Sources.SingleAsync());
        Assert.Equal(rules, await db.Rulesets.SingleAsync());
        Assert.Equal("nodes", (await db.OwnedSources(owner).SingleAsync()).Content);
        Assert.Equal("rules", (await db.OwnedRules(owner).SingleAsync()).Content);
        var error = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM Snapshots"));
        Assert.Equal(787, error.SqliteExtendedErrorCode);
        await db.Sources.ExecuteUpdateAsync(u => u.SetProperty(r => r.SnapshotId, (Guid?)null));
        await db.Rulesets.ExecuteUpdateAsync(u => u.SetProperty(r => r.SnapshotId, (Guid?)null));
        Assert.Equal(2, await db.Snapshots.ExecuteDeleteAsync());
    }

    [Fact]
    public async Task NewDatabaseCanReopenWithMirrorLinks()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        var mirror = new Mirror(Guid.NewGuid(), "测试", "https://", "https://example.org/https://");
        await using (var db = Open(connection))
        {
            await db.Database.MigrateAsync();
            db.Mirrors.Add(mirror);
            db.Resources.Add(new ResourceState { MirrorId = mirror.Id });
            await db.SaveChangesAsync();
        }
        await using var reopened = Open(connection);
        await reopened.Database.MigrateAsync();
        Assert.Equal(mirror.Id, (await reopened.Resources.SingleAsync()).MirrorId);
        Assert.Empty(await reopened.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task MirrorUpgradeAndRollbackPreserveResourcesAndTasks()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = Open(connection);
        await db.Database.MigrateAsync(BeforeMirrors);
        var id = Guid.NewGuid();
        var owner = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Resources (Id,OwnerId,Source,Enabled,Change,Format,Zone,RetryOnConnect,ETag)
            VALUES ({id},{owner},0,1,3,'domain','UTC',0,'v3');
            INSERT INTO Tasks (Id,OwnerId,ResourceId,Trigger,Stage,Started,Ended)
            VALUES ({Guid.NewGuid()},{owner},{id},'手动','完成',CURRENT_TIMESTAMP,CURRENT_TIMESTAMP);
            """);
        await db.Database.MigrateAsync(Mirrors);
        Assert.Null(await db.Resources.Select(r => r.MirrorId).SingleAsync());
        var error = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE Resources SET MirrorId = 'missing'"));
        Assert.Equal(787, error.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_FOREIGNKEY
        var mirror = new Mirror(Guid.NewGuid(), "测试", "https://", "https://example.org/https://");
        db.Mirrors.Add(mirror);
        await db.SaveChangesAsync();
        await db.Resources.ExecuteUpdateAsync(u => u.SetProperty(r => r.MirrorId, mirror.Id));
        await db.Tasks.ExecuteUpdateAsync(u => u.SetProperty(t => t.MirrorName, mirror.Name));

        await db.Database.MigrateAsync();
        Assert.Null(await db.Resources.Select(r => r.Notice).SingleAsync());
        Assert.Null(await db.Tasks.Select(t => t.Notice).SingleAsync());
        await db.Resources.ExecuteUpdateAsync(u => u.SetProperty(r => r.Notice, "导入提示"));
        await db.Tasks.ExecuteUpdateAsync(u => u.SetProperty(t => t.Notice, "导入提示"));
        await db.Database.MigrateAsync(Mirrors);
        Assert.Equal(mirror.Id, await db.Resources.Select(r => r.MirrorId).SingleAsync());
        Assert.Equal(mirror.Name, await db.Tasks.Select(t => t.MirrorName).SingleAsync());

        await db.Database.MigrateAsync(BeforeMirrors);
        Assert.Equal(BeforeMirrors, (await db.Database.GetAppliedMigrationsAsync()).Last());
        await db.Database.MigrateAsync();
        var resource = await db.Resources.AsNoTracking().SingleAsync();
        Assert.Equal((id, owner, 3, "domain", "v3"), (resource.Id, resource.OwnerId, resource.Change, resource.Format, resource.ETag));
        Assert.Null(resource.MirrorId);
        var task = await db.Tasks.AsNoTracking().SingleAsync();
        Assert.Equal(id, task.ResourceId);
        Assert.Null(task.MirrorName);
    }

    [Fact]
    public async Task FailedMirrorUpgradeCanRetryWithoutPartialChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = Open(connection);
        await db.Database.MigrateAsync(BeforeMirrors);
        // 让迁移的最后一条建索引语句失败，验证前面的表和列也会回滚。
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IX_Resources_MirrorId ON Tasks (Id)");
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync(Mirrors));
        Assert.Equal(BeforeMirrors, (await db.Database.GetAppliedMigrationsAsync()).Last());
        await db.Database.ExecuteSqlRawAsync("DROP INDEX IX_Resources_MirrorId");
        await db.Database.MigrateAsync(Mirrors);
        Assert.Equal(Mirrors, (await db.Database.GetAppliedMigrationsAsync()).Last());
    }
}
