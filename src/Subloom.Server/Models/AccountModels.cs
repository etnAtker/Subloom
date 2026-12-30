namespace Subloom.Server;

public record Credentials(string Name, string Password);
public record PasswordChange(string CurrentPassword, string NewPassword);
public record EditUser(string? Name, string? Password, bool? Enabled, bool Logout = false);
public record Member(Guid Id, string Name, bool Admin, bool Enabled);
public record Session(bool Initialized, Member? User, string Csrf, string? ServerVersion = null);
