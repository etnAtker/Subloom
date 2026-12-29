using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

public sealed class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }
    public string PasswordHash { get; set; } = "";
    public bool Admin { get; init; }
    public DateTimeOffset? DisabledAt { get; set; }
    public Guid SessionVersion { get; set; } = Guid.NewGuid();
}

public sealed partial class Accounts(DbContextOptions<Accounts> options) : DbContext(options)
{
    public DbSet<Account> Users => Set<Account>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LibraryProfile>().Property(p => p.Diagnostic).HasConversion(
            value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<Diagnostic>(json, JsonSerializerOptions.Default));
        modelBuilder.Entity<Snapshot>().Property(s => s.Content).HasConversion(
            value => SnapshotStorage.Encode(value), value => SnapshotStorage.Decode(value));
        modelBuilder.Entity<Snapshot>().HasIndex(s => new { s.ResourceId, s.Digest });
        modelBuilder.Entity<Grant>().HasOne<Account>().WithMany().HasForeignKey(g => g.UserId);
        modelBuilder.Entity<Dependency>().HasIndex(d => d.ResourceId);
        modelBuilder.Entity<Dependency>().HasOne<LibraryProfile>().WithMany().HasForeignKey(d => d.ProfileId);
        modelBuilder.Entity<ResourceState>().HasIndex(r => r.NextFetchAt);
        modelBuilder.Entity<ResourceState>().HasOne<Mirror>().WithMany().HasForeignKey(r => r.MirrorId);
        modelBuilder.Entity<AgentRecord>().HasIndex(a => a.TokenHash).IsUnique();
        var user = modelBuilder.Entity<Account>();
        user.ToTable("users", table => table.HasCheckConstraint(
            "CK_AdminEnabled", "Admin = 0 OR DisabledAt IS NULL"));
        user.HasIndex(x => x.NormalizedName).IsUnique();
        user.HasIndex(x => x.Admin).IsUnique().HasFilter("Admin = 1");
        user.Property(x => x.SessionVersion).IsConcurrencyToken();
        modelBuilder.Entity<Link>().HasIndex(x => x.Token).IsUnique();
        modelBuilder.Entity<Access>().HasIndex(x => new { x.TokenId, x.Created });
        modelBuilder.Entity<LibraryProfile>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Revision>().HasOne<LibraryProfile>().WithMany().HasForeignKey(x => x.ProfileId);
        modelBuilder.Entity<Build>().HasOne<Revision>().WithMany().HasForeignKey(x => x.RevisionId);
        modelBuilder.Entity<Link>().HasOne<LibraryProfile>().WithMany().HasForeignKey(x => x.ProfileId);
        modelBuilder.Entity<Access>().HasOne<Link>().WithMany().HasForeignKey(x => x.TokenId);
        modelBuilder.Entity<LocalSource>().HasOne<Snapshot>().WithMany().HasForeignKey(x => x.SnapshotId);
        modelBuilder.Entity<LocalRuleset>().HasOne<Snapshot>().WithMany().HasForeignKey(x => x.SnapshotId);
    }
}
