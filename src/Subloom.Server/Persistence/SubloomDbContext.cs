using Microsoft.EntityFrameworkCore;
using Subloom.Server.Persistence.Configurations;

namespace Subloom.Server;

public sealed class SubloomDbContext(DbContextOptions<SubloomDbContext> options) : DbContext(options)
{
    public DbSet<Account> Users => Set<Account>();
    public DbSet<LibraryProfile> Profiles => Set<LibraryProfile>();
    public DbSet<Revision> Revisions => Set<Revision>();
    public DbSet<Build> Builds => Set<Build>();
    public DbSet<Snapshot> Snapshots => Set<Snapshot>();
    public DbSet<LocalSource> Sources => Set<LocalSource>();
    public DbSet<LocalRuleset> Rulesets => Set<LocalRuleset>();
    public DbSet<Link> Links => Set<Link>();
    public DbSet<Access> AccessLogs => Set<Access>();

    public DbSet<ResourceState> Resources => Set<ResourceState>();
    public DbSet<Mirror> Mirrors => Set<Mirror>();
    public DbSet<Grant> Grants => Set<Grant>();
    public DbSet<Dependency> Dependencies => Set<Dependency>();
    public DbSet<AgentRecord> Agents => Set<AgentRecord>();
    public DbSet<TaskLog> Tasks => Set<TaskLog>();
    public DbSet<Retention> Policies => Set<Retention>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ConfigureAccounts();
        modelBuilder.ConfigureResources();
        modelBuilder.ConfigureProfiles();
    }
}
