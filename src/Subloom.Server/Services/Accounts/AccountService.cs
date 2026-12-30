using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Subloom.Contracts;

namespace Subloom.Server.Services.Accounts;

internal sealed class AccountService(SubloomDbContext db, IPasswordHasher<Account> hash)
{
    internal Task<List<Member>> ListAsync() => db.Users.OrderBy(x => x.Name)
        .Select(x => new Member(x.Id, x.Name, x.Admin, x.DisabledAt == null)).ToListAsync();

    internal async Task<Session> GetSessionAsync(Guid? userId, string csrf)
    {
        var user = userId is null ? null : await db.Users.FindAsync(userId);
        return new Session(await db.Users.AnyAsync(x => x.Admin),
            user is null ? null : new Member(user.Id, user.Name, user.Admin, user.DisabledAt == null), csrf,
            user is null ? null : BuildVersion.Display);
    }

    internal async Task<Account?> AuthenticateAsync(Credentials input)
    {
        var name = input.Name?.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedName == name);
        if (user is null || user.DisabledAt != null || string.IsNullOrEmpty(input.Password) ||
            hash.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed)
            return null;
        return user;
    }

    internal async Task<Account> ChangePasswordAsync(Guid id, PasswordChange input)
    {
        var user = (await db.Users.FindAsync(id))!;
        if (user.Admin) throw new AccessDeniedException();
        if (string.IsNullOrEmpty(input.CurrentPassword) ||
            hash.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new InvalidInputException("当前密码错误");
        if (string.IsNullOrWhiteSpace(input.NewPassword) || input.NewPassword.Length is < 8 or > 256)
            throw new InvalidInputException("新密码应为 8 到 256 个字符");
        user.PasswordHash = hash.HashPassword(user, input.NewPassword);
        user.SessionVersion = Guid.NewGuid();
        await db.SaveChangesAsync();
        return user;
    }

    internal async Task CreateAsync(Credentials input, bool admin)
    {
        if (admin && await db.Users.AnyAsync(x => x.Admin)) throw new WriteConflictException();
        var user = new Account { Name = "", NormalizedName = "", Admin = admin };
        db.Users.Add(user);
        await SaveAsync(user, input);
    }

    internal async Task UpdateAsync(Guid id, EditUser edit)
    {
        var user = await db.Users.FindAsync(id);
        if (user is null) throw new EntityNotFoundException();
        if (user.Admin) throw new AccessDeniedException();
        if (edit.Enabled is bool enabled) user.DisabledAt = enabled ? null : DateTimeOffset.UtcNow;
        if (edit.Logout || edit.Password != null || edit.Enabled == false)
            user.SessionVersion = Guid.NewGuid();
        await SaveAsync(user, new Credentials(edit.Name ?? user.Name, edit.Password ?? ""),
            edit.Password != null);
    }

    private async Task SaveAsync(Account user, Credentials input, bool setPassword = true)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 64 ||
            setPassword && (string.IsNullOrWhiteSpace(input.Password) || input.Password.Length is < 8 or > 256))
            throw new InvalidInputException();
        user.Name = input.Name.Trim();
        user.NormalizedName = user.Name.ToUpperInvariant();
        if (setPassword) user.PasswordHash = hash.HashPassword(user, input.Password);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException ||
            ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            throw new WriteConflictException();
        }
    }
}
