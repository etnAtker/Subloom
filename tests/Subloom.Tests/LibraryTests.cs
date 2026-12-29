using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Subloom.Core;
using Subloom.Server;
using Xunit;
using static Subloom.Tests.AccountTests;

namespace Subloom.Tests;

public class LibraryTests
{
    [Fact]
    public async Task PrivateResourcesAndIndependentTokens()
    {
        await using var app = Start();
        using var alice = app.CreateClient();
        using var bob = app.CreateClient();
        var admin = new Credentials("alice", "integration-123");
        var member = new Credentials("bob", "integration-456");
        await SessionOf(alice);
        (await alice.PostAsJsonAsync("/api/auth/initialize", admin)).EnsureSuccessStatusCode();
        (await alice.PostAsJsonAsync("/api/auth/login", admin)).EnsureSuccessStatusCode();
        await SessionOf(alice);
        (await alice.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        await SessionOf(bob);
        (await bob.PostAsJsonAsync("/api/auth/login", member)).EnsureSuccessStatusCode();
        var user = (await SessionOf(bob)).User!;

        async Task<Guid> Create(string route, object body)
        {
            var response = await bob.PostAsJsonAsync("/api/" + route, body);
            return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Guid>();
        }
        var node = BuildTests.Local("HK");
        var src = await Create("sources", new ResourceInput("私有", node.Content));
        var rules = await Create("rulesets", new ResourceInput("兜底", "MATCH"));
        var collection = new Collection(Guid.NewGuid(), "全部", [new("all")]);
        var group = new Group(Guid.NewGuid(), "PROXY", "normal", "select", [new("collection", collection.Id)]);
        Profile profile = new(1, "", "", [src], [collection], [group], [new(rules, new("group", group.Id))]);
        var id = await Create("profiles", new Draft(null, "私人", 0, profile));
        await Create($"profiles/{id}/publish?version=1", new { });
        Assert.Empty((await alice.GetFromJsonAsync<Source[]>("/api/sources"))!);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await alice.PostAsJsonAsync("/api/profiles/preview", profile)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await alice.PutAsJsonAsync($"/api/sources/{src}", new ResourceInput("其他", node.Content))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await bob.PostAsJsonAsync("/api/profiles", new Draft(id, "冲突", 1, profile))).StatusCode);

        var one = await Create($"profiles/{id}/tokens", new TokenInput("手机"));
        var two = await Create($"profiles/{id}/tokens", new TokenInput("平板"));
        var first = await bob.GetStringAsync($"/api/tokens/{one}");
        var second = await bob.GetStringAsync($"/api/tokens/{two}");
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/tokens/{one}")).StatusCode);
        (await bob.DeleteAsync($"/api/tokens/{one}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(first)).StatusCode);
        Assert.Contains("HK", await alice.GetStringAsync(second));
        var purge = $"/api/tokens/{one}/purge";
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/tokens/{two}/purge")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.DeleteAsync(purge)).StatusCode);
        Assert.Single((await bob.GetFromJsonAsync<Access[]>($"/api/tokens/{one}/logs"))!);
        Assert.Equal(HttpStatusCode.NoContent, (await bob.DeleteAsync(purge)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync(purge)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(first)).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
            Assert.False(await db.Links.AnyAsync(x => x.Id == one));
            Assert.False(await db.AccessLogs.AnyAsync(x => x.TokenId == one));
            Assert.True(await db.AccessLogs.AnyAsync(x => x.TokenId == two));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.PutAsJsonAsync($"/api/sources/{src}",
            new ResourceInput("私有", node.Content + "\n" + node.Content))).StatusCode);
        Assert.Contains("HK", await alice.GetStringAsync(second));
        (await alice.PatchAsJsonAsync($"/api/users/{user.Id}", new { enabled = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(second)).StatusCode);
    }
}
