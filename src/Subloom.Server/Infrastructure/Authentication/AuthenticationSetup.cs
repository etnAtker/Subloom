using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Subloom.Server.Infrastructure.Authentication;

internal static class AuthenticationSetup
{
    internal static void AddServerAuthentication(this IServiceCollection services)
    {
        services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "Subloom.Session";
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Events.OnRedirectToLogin = c => Status(c.Response, 401);
                o.Events.OnRedirectToAccessDenied = c => Status(c.Response, 403);
                o.Events.OnValidatePrincipal = async c =>
                {
                    var db = c.HttpContext.RequestServices.GetRequiredService<SubloomDbContext>();
                    var account = await db.Users.FindAsync(Guid.Parse(c.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!));
                    if (account is null || account.DisabledAt != null ||
                        account.SessionVersion.ToString() != c.Principal!.FindFirstValue("version"))
                        c.RejectPrincipal();
                };
            });
        services.AddAuthorizationBuilder().AddPolicy("admin", p => p.RequireRole("admin"));
        services.AddAntiforgery(o => o.HeaderName = "X-CSRF");
    }

    private static Task Status(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
