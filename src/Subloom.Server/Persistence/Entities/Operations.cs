namespace Subloom.Server;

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
