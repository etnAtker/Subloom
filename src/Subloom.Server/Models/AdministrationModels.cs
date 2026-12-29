namespace Subloom.Server;

public record AgentInput(string Name);
public record MirrorInput(string Name, string Original, string Replacement);
public record MirrorSelection(Guid[] Ids, Guid? MirrorId);
