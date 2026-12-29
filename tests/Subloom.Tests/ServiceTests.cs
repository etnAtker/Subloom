using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Subloom.Server;
using Subloom.Server.Services.Distribution;
using Subloom.Server.Services.Profiles;
using Subloom.Server.Services.Resources;
using Xunit;

namespace Subloom.Tests;

public class ServiceTests
{
    [Fact]
    public async Task NonOwnerCannotDisableOrDeleteResource()
    {
        await using var db = Open();
        await db.Database.OpenConnectionAsync();
        await db.Database.MigrateAsync();
        var owner = Guid.NewGuid();
        var service = new ResourceService(db, new ProfileBuildService(db, NullLogger<LibraryProfile>.Instance));
        var id = await service.CreateAsync(owner, new("规则", "MATCH"), false);
        var other = Guid.NewGuid();
        Assert.Empty(await service.VisibleTo(other).ToListAsync());
        await Assert.ThrowsAsync<EntityNotFoundException>(() => service.SetEnabledAsync(other, id, false));
        await Assert.ThrowsAsync<EntityNotFoundException>(() => service.DeleteAsync(other, id));
        Assert.True((await db.Resources.AsNoTracking().SingleAsync()).Enabled);
        await service.SetEnabledAsync(owner, id, false);
        Assert.False((await db.Resources.AsNoTracking().SingleAsync()).Enabled);
    }

    [Fact]
    public async Task OnlyOwnerCanPurgeRevokedLinksAndTheirAccessRecords()
    {
        await using var db = Open();
        await db.Database.OpenConnectionAsync();
        await db.Database.MigrateAsync();
        var owner = new Account { Name = "owner", NormalizedName = "OWNER" };
        var profile = new LibraryProfile { OwnerId = owner.Id, Name = "配置", Draft = "{}" };
        db.AddRange(owner, profile);
        await db.SaveChangesAsync();
        var service = new DistributionService(db);
        var id = await service.CreateAsync(owner.Id, profile.Id, new("设备"));
        var token = (await db.Links.SingleAsync()).Token;
        Assert.False(await service.PurgeAsync(owner.Id, id));
        Assert.True(await service.RevokeAsync(owner.Id, id));
        Assert.Equal(404, (await service.DownloadAsync(token, null, "test", [])).Status);
        Assert.False(await service.PurgeAsync(Guid.NewGuid(), id));
        Assert.Single(await service.LogsAsync(owner.Id, id, null, null));
        Assert.True(await service.PurgeAsync(owner.Id, id));
        Assert.False(await db.AccessLogs.AnyAsync());
    }

    private static SubloomDbContext Open() =>
        new(new DbContextOptionsBuilder<SubloomDbContext>().UseSqlite("Data Source=:memory:").Options);
}
