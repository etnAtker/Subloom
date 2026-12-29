using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Subloom.Server.Services.Accounts;

namespace Subloom.Server.Api;

internal static class AccountEndpoints
{
    public static void MapAccounts(this IEndpointRouteBuilder routes)
    {
        var auth = routes.MapGroup("/api/auth").AddEndpointFilter(ApiRoutes.HandleErrors);
        auth.MapGet("/session", (HttpContext ctx, AccountService accounts, IAntiforgery csrf) =>
        {
            var id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return accounts.GetSessionAsync(id == null ? null : Guid.Parse(id), csrf.GetAndStoreTokens(ctx).RequestToken!);
        });
        auth.MapPost("/initialize", async (Credentials input, AccountService accounts) =>
        {
            await accounts.CreateAsync(input, true);
            return Results.NoContent();
        });
        auth.MapPost("/login", async (Credentials input, AccountService accounts, HttpContext ctx) =>
        {
            var user = await accounts.AuthenticateAsync(input);
            if (user == null) return Results.Unauthorized();
            await SignIn(ctx, user);
            return Results.NoContent();
        }).WithTags("AccountEndpoints");
        auth.MapPost("/password", async (PasswordChange input, HttpContext ctx, AccountService accounts) =>
        {
            var user = await accounts.ChangePasswordAsync(ctx.User.GetUserId(), input);
            await SignIn(ctx, user);
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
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
}
