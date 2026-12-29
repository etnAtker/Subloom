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
