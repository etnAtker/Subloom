namespace Subloom.Server;

public record GrantInput(Guid UserId, Guid[] Dependencies);
public record TokenInput(string Note);

public record GrantKey(Guid ResourceId, Guid UserId);
public record GrantSelection(Guid ResourceId, Guid UserId, DateTime? Created = null, bool? Automatic = null);
public record BatchShare(Guid[] Ids, Guid UserId, Guid[] Dependencies);
public record PublishSharing(GrantKey[]? Added, GrantKey[]? Removed);
