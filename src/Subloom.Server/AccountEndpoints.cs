using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

public record Credentials(string Name, string Password);
public record PasswordChange(string CurrentPassword, string NewPassword);
public record EditUser(string? Name, string? Password, bool? Enabled, bool Logout = false);
public record Member(Guid Id, string Name, bool Admin, bool Enabled);
public record Session(bool Initialized, Member? User, string Csrf);

internal static class AccountEndpoints
{
    public static void MapAccounts(this IEndpointRouteBuilder routes)
    {
        var auth = routes.MapGroup("/api/auth");
        auth.MapGet("/session", async (HttpContext ctx, SubloomDbContext db, IAntiforgery csrf) =>
        {
            var id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = id is null ? null : await db.Users.FindAsync(Guid.Parse(id));
            return new Session(await db.Users.AnyAsync(x => x.Admin),
                user is null ? null : new Member(user.Id, user.Name, user.Admin, user.DisabledAt == null),
                csrf.GetAndStoreTokens(ctx).RequestToken!);
        });
        auth.MapPost("/initialize", (Credentials input, SubloomDbContext db, IPasswordHasher<Account> hash) =>
            Create(input, db, hash, true));
        auth.MapPost("/login", Login);
        auth.MapPost("/password", async (PasswordChange input, SubloomDbContext db, HttpContext ctx, IPasswordHasher<Account> hash) =>
        {
            var user = (await db.Users.FindAsync(Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!)))!;
            if (user.Admin) return Results.Forbid();
            if (string.IsNullOrEmpty(input.CurrentPassword) ||
                hash.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
                return Results.BadRequest("当前密码错误");
            if (string.IsNullOrWhiteSpace(input.NewPassword) || input.NewPassword.Length is < 8 or > 256)
                return Results.BadRequest("新密码应为 8 到 256 个字符");
            user.PasswordHash = hash.HashPassword(user, input.NewPassword);
            user.SessionVersion = Guid.NewGuid();
            await db.SaveChangesAsync();
            await SignIn(ctx, user);
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        var users = routes.MapGroup("/api/users").RequireAuthorization("admin");
        users.MapGet("/", (SubloomDbContext db) => db.Users.OrderBy(x => x.Name)
            .Select(x => new Member(x.Id, x.Name, x.Admin, x.DisabledAt == null)).ToListAsync());
        users.MapPost("/", (Credentials input, SubloomDbContext db, IPasswordHasher<Account> hash) =>
            Create(input, db, hash, false));
        users.MapPatch("/{id:guid}", Update);
    }

    private static async Task<IResult> Login(Credentials input, SubloomDbContext db,
        IPasswordHasher<Account> hash, HttpContext ctx)
    {
        var name = input.Name?.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedName == name);
        if (user is null || user.DisabledAt != null || string.IsNullOrEmpty(input.Password) ||
            hash.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed)
            return Results.Unauthorized();

        await SignIn(ctx, user);
        return Results.NoContent();
    }

    private static Task SignIn(HttpContext ctx, Account user)
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Role, user.Admin ? "admin" : "user"),
            new Claim("version", user.SessionVersion.ToString())
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return ctx.SignInAsync(new ClaimsPrincipal(identity));
    }

    private static async Task<IResult> Create(Credentials input, SubloomDbContext db,
        IPasswordHasher<Account> hash, bool admin)
    {
        if (admin && await db.Users.AnyAsync(x => x.Admin)) return Results.Conflict();
        var user = new Account { Name = "", NormalizedName = "", Admin = admin };
        db.Users.Add(user);
        return await Save(user, input, db, hash);
    }

    private static async Task<IResult> Update(Guid id, EditUser edit, SubloomDbContext db, IPasswordHasher<Account> hash)
    {
        var user = await db.Users.FindAsync(id);
        if (user is null) return Results.NotFound();
        if (user.Admin) return Results.Forbid();
        if (edit.Enabled is bool enabled) user.DisabledAt = enabled ? null : DateTimeOffset.UtcNow;
        if (edit.Logout || edit.Password != null || edit.Enabled == false)
            user.SessionVersion = Guid.NewGuid();
        return await Save(user, new Credentials(edit.Name ?? user.Name, edit.Password ?? ""), db, hash,
            edit.Password != null);
    }

    private static async Task<IResult> Save(Account user, Credentials input, SubloomDbContext db,
        IPasswordHasher<Account> hash, bool setPassword = true)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 64 ||
            setPassword && (string.IsNullOrWhiteSpace(input.Password) || input.Password.Length is < 8 or > 256))
            return Results.BadRequest();
        user.Name = input.Name.Trim();
        user.NormalizedName = user.Name.ToUpperInvariant();
        if (setPassword) user.PasswordHash = hash.HashPassword(user, input.Password);
        try
        {
            await db.SaveChangesAsync();
            return Results.NoContent();
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException ||
            ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            return Results.Conflict();
        }
    }
}
