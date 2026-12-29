using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Persistence.Configurations;

internal static class ResourcesConfiguration
{
    internal static void ConfigureResources(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Snapshot>().Property(s => s.Content).HasConversion(
            value => SnapshotStorage.Encode(value), value => SnapshotStorage.Decode(value));
        modelBuilder.Entity<Snapshot>().HasIndex(s => new { s.ResourceId, s.Digest });
        modelBuilder.Entity<Grant>().HasOne<Account>().WithMany().HasForeignKey(g => g.UserId);
        modelBuilder.Entity<ResourceState>().HasIndex(r => r.NextFetchAt);
        modelBuilder.Entity<ResourceState>().HasOne<Mirror>().WithMany().HasForeignKey(r => r.MirrorId);
        modelBuilder.Entity<AgentRecord>().HasIndex(a => a.TokenHash).IsUnique();
        modelBuilder.Entity<LocalSource>().HasOne<Snapshot>().WithMany().HasForeignKey(x => x.SnapshotId);
        modelBuilder.Entity<LocalRuleset>().HasOne<Snapshot>().WithMany().HasForeignKey(x => x.SnapshotId);
    }
}
