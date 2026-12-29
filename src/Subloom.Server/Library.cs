using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;

namespace Subloom.Server;

public sealed class LibraryProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerId { get; set; }
    public required string Name { get; set; }
    public required string Draft { get; set; }
    [ConcurrencyCheck] public int Version { get; set; }
    public Guid? PublishedRevisionId { get; set; }
    public Guid? CurrentBuildId { get; set; }
    [ConcurrencyCheck] public int Change { get; set; }
    public bool Pending { get; set; }
    public bool Blocked { get; set; }
    public string? Error { get; set; }
    public Diagnostic? Diagnostic { get; set; }
}

public record Revision(Guid Id, Guid ProfileId, string Document, DateTime Created);
public record Build(Guid Id, Guid RevisionId, string Inputs, byte[] Content, string ETag, DateTime Created, string? UserInfo = null);
public record Snapshot(Guid Id, Guid ResourceId, string Content, DateTime Created, string? UserInfo = null)
{
    public string? Digest { get; init; }
}
public record LocalSource(Guid Id, Guid OwnerId, string Name, string Prefix, Guid? SnapshotId);
public record LocalRuleset(Guid Id, Guid OwnerId, string Name, Guid? SnapshotId);
public record Link(Guid Id, Guid ProfileId, string Token, string Note, bool Revoked);
public record Access(Guid Id, Guid TokenId, DateTime Created, string? Ip, string Agent, int Status);

public sealed partial class Accounts
{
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
    public IQueryable<Guid> Shared(Guid owner) => Grants.Where(g => g.UserId == owner).Select(g => g.ResourceId);
    public IQueryable<LocalSource> AvailableSources(Guid owner) =>
        Sources.Where(s => s.OwnerId == owner || Shared(owner).Contains(s.Id));
    public IQueryable<LocalRuleset> AvailableRules(Guid owner) =>
        Rulesets.Where(s => s.OwnerId == owner || Shared(owner).Contains(s.Id));

    public IQueryable<Source> OwnedSources(Guid owner, Guid[]? selected = null) =>
        from s in (selected == null ? AvailableSources(owner) : AvailableSources(owner).Where(x => selected.Contains(x.Id)))
        join state in Resources on s.Id equals state.Id
        join snapshot in Snapshots on s.SnapshotId equals snapshot.Id into history
        from current in history.DefaultIfEmpty()
        select new Source(s.Id, s.Name, s.Prefix, current == null ? "" : current.Content, state.Url != null, current == null ? null : current.UserInfo);

    public IQueryable<Ruleset> OwnedRules(Guid owner, Guid[]? selected = null) =>
        from r in (selected == null ? AvailableRules(owner) : AvailableRules(owner).Where(x => selected.Contains(x.Id)))
        join snapshot in Snapshots on r.SnapshotId equals snapshot.Id into history
        from current in history.DefaultIfEmpty()
        select new Ruleset(r.Id, r.Name, current == null ? "" : current.Content);
}

public sealed class ResourceState
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public bool Source { get; set; }
    public bool Enabled { get; set; } = true;
    [ConcurrencyCheck] public int Change { get; set; }
    public string? Url { get; set; }
    public string? Headers { get; set; }
    public string? UserAgent { get; set; }
    public Guid? AgentId { get; set; }
    public Guid? MirrorId { get; set; }
    public string Format { get; set; } = "auto";
    public string? Detected { get; set; }
    public string? Cron { get; set; }
    public string Zone { get; set; } = "UTC";
    public DateTime? NextFetchAt { get; set; }
    public DateTime? LastCheckAt { get; set; }
    public DateTime? LastSuccessAt { get; set; }
    public DateTime? LastChangedAt { get; set; }
    public string? ETag { get; set; }
    public string? Notice { get; set; }
    public string? Error { get; set; }
    public bool RetryOnConnect { get; set; }
}

[PrimaryKey(nameof(ResourceId), nameof(UserId))]
public record Grant(Guid ResourceId, Guid UserId, DateTime Created);
[PrimaryKey(nameof(ProfileId), nameof(ResourceId), nameof(Published))]
public record Dependency(Guid ProfileId, Guid ResourceId, bool Published);

public sealed class AgentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime? LastSeen { get; set; }
    public string? Version { get; set; }
}

public record TaskLog(Guid Id, Guid OwnerId, Guid ResourceId, string Trigger, string Stage,
    DateTime Started, DateTime Ended, string? Error, string? MirrorName = null, string? Notice = null);

public record Retention(int Id = 1, int Revisions = 50, int Builds = 5, int Sources = 3,
    int Rulesets = 2, int Days = 30);
