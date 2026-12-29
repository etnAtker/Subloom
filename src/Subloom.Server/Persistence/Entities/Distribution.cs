namespace Subloom.Server;

public record Link(Guid Id, Guid ProfileId, string Token, string Note, bool Revoked);
public record Access(Guid Id, Guid TokenId, DateTime Created, string? Ip, string Agent, int Status);
