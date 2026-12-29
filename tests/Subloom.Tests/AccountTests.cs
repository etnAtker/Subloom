using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Subloom.Server;
using Xunit;

namespace Subloom.Tests;

public class AccountTests
{
    internal static WebApplicationFactory<Program> Start()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "data", Guid.NewGuid().ToString());
        return new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("DATA_DIR", dir));
    }

    internal static async Task<Session> SessionOf(HttpClient client)
    {
        var session = await client.GetFromJsonAsync<Session>("/api/auth/session");
        client.DefaultRequestHeaders.Remove("X-CSRF");
        client.DefaultRequestHeaders.Add("X-CSRF", session!.Csrf);
        return session;
    }

    [Fact]
    public async Task MemberPasswordChangeRevokesOtherSessions()
    {
        await using var app = Start();
        using var admin = app.CreateClient();
        using var current = app.CreateClient();
        using var other = app.CreateClient();
        await SharingTests.Login(admin, new("admin", "test-only-123"));
        var member = new Credentials("member", "test-only-321");
        (await admin.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        var id = await SharingTests.Login(current, member, false);
        await SharingTests.Login(other, member, false);
        const string path = "/api/auth/password";
        var change = new PasswordChange(member.Password, "updated-pass");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(path, change)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await current.PostAsJsonAsync(path, change with { CurrentPassword = "incorrect" })).StatusCode);
        (await current.PostAsJsonAsync(path, change)).EnsureSuccessStatusCode();
        Assert.Equal(id, (await SessionOf(current)).User?.Id);
        Assert.Null((await SessionOf(other)).User);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsJsonAsync("/api/auth/login", member)).StatusCode);
        Assert.Equal(id, await SharingTests.Login(other, member with { Password = change.NewPassword }, false));
    }

    [Fact]
    public async Task OnlyOneAdminAndSessionsAreRevocable()
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        var admin = new Credentials("admin", "test-only-123");
        var member = new Credentials("member", "test-only-123");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await a.PostAsJsonAsync("/api/auth/initialize", admin)).StatusCode);
        Assert.False((await SessionOf(a)).Initialized);
        await SessionOf(b);
        var requests = await Task.WhenAll(a.PostAsJsonAsync("/api/auth/initialize", admin),
            b.PostAsJsonAsync("/api/auth/initialize", admin));
        Assert.Single(requests, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(requests, x => x.StatusCode == HttpStatusCode.Conflict);
        (await a.PostAsJsonAsync("/api/auth/login", admin)).EnsureSuccessStatusCode();
        var root = (await SessionOf(a)).User!;
        Assert.True(root.Admin);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await a.PatchAsJsonAsync($"/api/users/{root.Id}", new { enabled = false })).StatusCode);
        (await a.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        (await b.PostAsJsonAsync("/api/auth/login", member)).EnsureSuccessStatusCode();
        var user = (await SessionOf(b)).User!;
        Assert.False(user.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.PostAsJsonAsync("/api/users", admin)).StatusCode);
        (await a.PatchAsJsonAsync($"/api/users/{user.Id}", new { logout = true })).EnsureSuccessStatusCode();
        Assert.Null((await SessionOf(b)).User);
        (await a.PatchAsJsonAsync($"/api/users/{user.Id}", new { enabled = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.PostAsJsonAsync("/api/auth/login", member)).StatusCode);
    }
}
