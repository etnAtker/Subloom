using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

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
public record Build(Guid Id, Guid RevisionId, string Inputs, byte[] Content, string ETag, DateTime Created, string? UserInfo = null, int? UpdateIntervalHours = null);

[PrimaryKey(nameof(ProfileId), nameof(ResourceId), nameof(Published))]
public record Dependency(Guid ProfileId, Guid ResourceId, bool Published);
