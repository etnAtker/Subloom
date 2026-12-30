using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

public record Snapshot(Guid Id, Guid ResourceId, string Content, DateTime Created, string? UserInfo = null)
{
    public string? Digest { get; init; }
}
public record LocalSource(Guid Id, Guid OwnerId, string Name, string Prefix, Guid? SnapshotId);
public record LocalRuleset(Guid Id, Guid OwnerId, string Name, Guid? SnapshotId);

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
public record Grant(Guid ResourceId, Guid UserId, DateTime Created, bool Automatic = false);
