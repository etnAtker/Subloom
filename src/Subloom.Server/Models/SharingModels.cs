namespace Subloom.Server;

public record GrantInput(Guid UserId, Guid[] Dependencies);
public record TokenInput(string Note);
