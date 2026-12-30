using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Subloom.Core;
using Subloom.Server;
using Xunit;
using static Subloom.Tests.AccountTests;

namespace Subloom.Tests;

public class SharingTests
{
    internal static async Task<Guid> Create(HttpClient client, string path, object data)
    {
        var response = await client.PostAsJsonAsync("/api/" + path, data);
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Guid>();
    }

    internal static async Task<Guid> Login(HttpClient client, Credentials account, bool init = true)
    {
        await SessionOf(client);
        if (init) (await client.PostAsJsonAsync("/api/auth/initialize", account)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/auth/login", account)).EnsureSuccessStatusCode();
        return (await SessionOf(client)).User!.Id;
    }

    internal static Profile Document(Guid source, Guid rule)
    {
        Collection collection = new(Guid.NewGuid(), "所有", [new("all")]);
        Group group = new(Guid.NewGuid(), "代理", "normal", "select", [new("collection", collection.Id)]);
        return new(1, "", "", [source], [collection], [group], [new(rule, new("group", group.Id))]);
    }

    [Fact]
    public async Task ExplicitGrantsIndependentCopiesAndImmediateRevocation()
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        await Login(a, new("alice", "owner-test"));
        var friend = new Credentials("bob", "friend-test");
        (await a.PostAsJsonAsync("/api/users", friend)).EnsureSuccessStatusCode();
        var bob = await Login(b, friend, false);
        var src = await Create(a, "sources", new ResourceInput("节点", BuildTests.Local("SG").Content));
        var match = await Create(a, "rulesets", new ResourceInput("兜底", "MATCH"));
        var profile = await Create(a, "profiles", new Draft(null, "主配置", 0, Document(src, match)));
        await Create(a, $"profiles/{profile}/publish?version=1", new { });
        var grant = $"/api/resources/{profile}/grants";
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync(grant, new GrantInput(bob, [src]))).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<Source[]>("/api/sources"))!);
        (await a.PostAsJsonAsync(grant, new GrantInput(bob, [src, match]))).EnsureSuccessStatusCode();
        var item = Assert.Single((await b.GetFromJsonAsync<JsonElement[]>("/api/catalog/shared"))!);
        Assert.False(item.TryGetProperty("document", out _));
        var full = Assert.Single((await b.GetFromJsonAsync<JsonElement[]>("/api/profiles/shared"))!);
        Assert.Equal(profile, full.GetProperty("id").GetGuid());
        Assert.True(full.TryGetProperty("document", out _));
        Assert.Single((await b.GetFromJsonAsync<JsonElement[]>($"/api/sources/{src}/nodes"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/profiles/{profile}")).StatusCode);
        Assert.Contains("SG", await b.GetStringAsync($"/api/resources/{src}/content"));
        (await a.DeleteAsync($"/api/resources/{src}/grants/{bob}")).EnsureSuccessStatusCode();
        Assert.Empty((await b.GetFromJsonAsync<JsonElement[]>("/api/profiles/shared"))!);
        Assert.Empty((await b.GetFromJsonAsync<JsonElement[]>("/api/catalog/shared"))!);
        (await a.PostAsJsonAsync(grant, new GrantInput(bob, [src]))).EnsureSuccessStatusCode();
        var copy = await Create(b, $"profiles/{profile}/copy", new { });
        await Create(b, $"profiles/{copy}/publish?version=1", new { });
        var link = await Create(b, $"profiles/{copy}/tokens", new TokenInput("phone"));
        var path = await b.GetStringAsync($"/api/tokens/{link}");
        using var forwarded = new HttpRequestMessage(HttpMethod.Get, path);
        forwarded.Headers.Add("X-Forwarded-For", "192.0.2.8, 192.0.2.42");
        forwarded.Headers.Add("X-Forwarded-Proto", "http, https");
        var original = await b.SendAsync(forwarded);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Equal("192.0.2.42", Assert.Single((await b.GetFromJsonAsync<Access[]>($"/api/tokens/{link}/logs"))!).Ip);
        (await a.DeleteAsync($"{grant}/{bob}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync(path)).StatusCode);
        (await a.PutAsJsonAsync($"/api/sources/{src}", new ResourceInput("节点", BuildTests.Local("JP").Content)))
            .EnsureSuccessStatusCode();
        Assert.Contains("JP", await b.GetStringAsync(path));
        var response = await b.GetAsync(path);
        Assert.False(response.Headers.Contains("Profile-Update-Interval"));
        var etag = response.Headers.ETag!;
        (await a.PostAsync($"/api/resources/{src}/enabled?enabled=false", null)).EnsureSuccessStatusCode();
        using var cached = new HttpRequestMessage(HttpMethod.Get, path);
        cached.Headers.IfNoneMatch.Add(etag);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.SendAsync(cached)).StatusCode);
        (await a.PostAsync($"/api/resources/{src}/enabled?enabled=true", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync(path)).StatusCode);
        using var scope = app.Services.CreateScope();
        var background = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        var stale = await background.Profiles.SingleAsync(p => p.Id == copy);
        (await a.DeleteAsync($"/api/resources/{src}/grants/{bob}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/resources/{src}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/sources/{src}/nodes")).StatusCode);
        stale.CurrentBuildId = Guid.NewGuid();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => background.SaveChangesAsync());
        using var revoked = new HttpRequestMessage(HttpMethod.Get, path);
        revoked.Headers.IfNoneMatch.Add(etag);
        Assert.Equal(HttpStatusCode.NotFound, (await b.SendAsync(revoked)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<Source[]>("/api/sources"))!);

        var draft = new Draft(copy, "修复中", 2, Document(src, match));
        Assert.Equal(copy, await Create(b, "profiles", draft));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles", draft with { Id = null, Version = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles/nodes", draft.Document)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsync($"/api/profiles/{copy}/publish?version=3", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path)).StatusCode);
        var replacement = await Create(b, "sources", new ResourceInput("自己的节点", BuildTests.Local("TW").Content));
        await Create(b, "profiles", draft with { Version = 3, Document = Document(replacement, match) });
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles", draft with { Version = 4 })).StatusCode);
        await Create(b, $"profiles/{copy}/publish?version=4", new { });
        Assert.Contains("TW", await b.GetStringAsync(path));
    }
    [Fact]
    public async Task RemoteRuleCopyPreservesCredentialsWithoutSharingOwnerState()
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        await Login(a, new("owner", "owner-test"));
        var member = new Credentials("reader", "reader-test");
        (await a.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        var bob = await Login(b, member, false);
        var input = new RemoteInput("远程", "https://example.invalid/private?key=test-only",
            UserAgent: "subloom-test", Headers: "Authorization: Bearer sample", Cron: "0 0 1 1 *", Format: "domain");
        var id = await Create(a, "rulesets/remote", input);
        (await a.PostAsJsonAsync($"/api/resources/{id}/grants", new GrantInput(bob, []))).EnsureSuccessStatusCode();
        var shared = await b.GetStringAsync("/api/resources");
        Assert.DoesNotContain("test-only", shared);
        Assert.DoesNotContain("Bearer sample", shared);
        var copy = await Create(b, $"rulesets/{id}/copy", new { });
        (await a.DeleteAsync($"/api/resources/{id}/grants/{bob}")).EnsureSuccessStatusCode();
        var item = Assert.Single((await b.GetFromJsonAsync<JsonElement[]>("/api/resources"))!);
        Assert.Equal(copy, item.GetProperty("id").GetGuid());
        var settings = item.GetProperty("settings").Deserialize<ResourceState>(JsonSerializerOptions.Web)!;
        Assert.Equal(input.Url, settings.Url);
        Assert.Equal(input.UserAgent, settings.UserAgent);
        Assert.Equal(input.Headers, settings.Headers);
        Assert.Equal(input.Cron, settings.Cron);
        Assert.Equal(input.Format, settings.Format);
        Assert.Null(settings.LastCheckAt);
        Assert.Empty((await b.GetFromJsonAsync<JsonElement[]>($"/api/resources/{copy}/grants"))!);
    }

    [Fact]
    public async Task DisabledOwnerDoesNotDisableSharedResources()
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        var root = await Login(a, new("owner", "owner-test"));
        var member = new Credentials("reader", "reader-test");
        (await a.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        var bob = await Login(b, member, false);
        var source = await Create(b, "sources", new ResourceInput("共享", BuildTests.Local("SG").Content));
        (await b.PostAsJsonAsync($"/api/resources/{source}/grants", new GrantInput(root, []))).EnsureSuccessStatusCode();
        (await a.PatchAsJsonAsync($"/api/users/{bob}", new { enabled = false })).EnsureSuccessStatusCode();
        var rule = await Create(a, "rulesets", new ResourceInput("兜底", "MATCH"));
        var result = await a.PostAsJsonAsync("/api/profiles/preview", Document(source, rule));
        Assert.Contains("SG", await result.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetAsync("/api/sources")).StatusCode);
    }
}
