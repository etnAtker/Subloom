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
        var sharedLink = await Create(b, $"profiles/{profile}/tokens", new TokenInput("共享设备"));
        var sharedPath = await b.GetStringAsync($"/api/tokens/{sharedLink}");
        (await a.DeleteAsync($"/api/resources/{src}/grants/{bob}")).EnsureSuccessStatusCode();
        Assert.Empty((await b.GetFromJsonAsync<JsonElement[]>("/api/profiles/shared"))!);
        var paused = Assert.Single((await b.GetFromJsonAsync<JsonElement[]>("/api/catalog/shared"))!);
        Assert.True(paused.GetProperty("missing").GetBoolean());
        Assert.Equal(match, Assert.Single((await b.GetFromJsonAsync<JsonElement[]>("/api/catalog/objects"))!).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsJsonAsync($"/api/profiles/{profile}/copy", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.GetAsync(sharedPath)).StatusCode);
        await Create(a, $"profiles/{profile}/publish?version=2", new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.GetAsync(sharedPath)).StatusCode);
        (await a.PostAsJsonAsync(grant, new GrantInput(bob, [src]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync(sharedPath)).StatusCode);
        foreach (var resource in new[] { src, match })
            (await a.PostAsJsonAsync($"/api/resources/{resource}/grants", new GrantInput(bob, []))).EnsureSuccessStatusCode();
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
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(sharedPath)).StatusCode);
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
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.SendAsync(revoked)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<Source[]>("/api/sources"))!);
        var cleaned = await background.Profiles.AsNoTracking().SingleAsync(p => p.Id == copy);
        Assert.NotNull(cleaned.PublishedRevisionId);
        Assert.True(cleaned.Blocked);
        Assert.DoesNotContain(src.ToString(), (await background.Revisions.SingleAsync(r => r.Id == cleaned.PublishedRevisionId)).Document);
        Assert.Null(cleaned.CurrentBuildId);
        Assert.DoesNotContain(src.ToString(), cleaned.Draft);
        Assert.False(await background.Dependencies.AnyAsync(d => d.ProfileId == copy && d.ResourceId == src));
        var draft = new Draft(copy, "修复中", 2, Document(src, match));
        Assert.Equal(HttpStatusCode.Conflict, (await b.PostAsJsonAsync("/api/profiles", draft)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles", draft with { Version = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles/nodes", draft.Document)).StatusCode);
        var replacement = await Create(b, "sources", new ResourceInput("自己的节点", BuildTests.Local("TW").Content));
        await Create(b, "profiles", draft with { Version = 3, Document = Document(replacement, match) });
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/profiles", draft with { Version = 4 })).StatusCode);
        await Create(b, $"profiles/{copy}/publish?version=4", new { });
        Assert.Contains("TW", await b.GetStringAsync(path));
    }
    [Fact]
    public async Task AutomaticGrantsFollowPublishedDependenciesAndManualGrantsSurvive()
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        await Login(a, new("alice", "owner-test"));
        var friend = new Credentials("bob", "friend-test");
        (await a.PostAsJsonAsync("/api/users", friend)).EnsureSuccessStatusCode();
        var bob = await Login(b, friend, false);
        var src = await Create(a, "sources", new ResourceInput("节点", BuildTests.Local("SG").Content));
        var second = await Create(a, "sources", new ResourceInput("备用", BuildTests.Local("TW").Content));
        var match = await Create(a, "rulesets", new ResourceInput("兜底", "MATCH"));
        var doc = Document(src, match) with { SourceIds = [src, second] };
        var one = await Create(a, "profiles", new Draft(null, "甲", 0, doc));
        var two = await Create(a, "profiles", new Draft(null, "乙", 0, doc));
        foreach (var id in new[] { one, two })
            await Create(a, $"profiles/{id}/publish?version=1", new { });
        var batch = new BatchShare([one, two], bob, [src, match, second]);
        (await a.PostAsJsonAsync("/api/sharing/grant", batch)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsJsonAsync("/api/sharing/revoke",
            new[] { new GrantKey(one, bob) })).StatusCode);
        var rows = (await a.GetFromJsonAsync<JsonElement>("/api/sharing")).GetProperty("rows");
        var automatic = rows.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == src);
        Assert.True(automatic.GetProperty("automatic").GetBoolean());
        Assert.Equal(2, automatic.GetProperty("related").GetArrayLength());
        var stale = new GrantSelection(src, bob, automatic.GetProperty("created").GetDateTime(), true);
        var link = await Create(b, $"profiles/{one}/tokens", new TokenInput("phone"));
        var path = await b.GetStringAsync($"/api/tokens/{link}");
        Assert.Empty((await a.GetFromJsonAsync<JsonElement[]>($"/api/profiles/{one}/tokens"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/api/tokens/{link}")).StatusCode);
        Assert.Contains("SG", await b.GetStringAsync(path));
        Assert.Empty((await a.GetFromJsonAsync<Access[]>($"/api/tokens/{link}/logs"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await a.DeleteAsync($"/api/tokens/{link}")).StatusCode);
        var keys = new[] { new GrantKey(two, bob) };
        (await a.PostAsJsonAsync("/api/sharing/revoke?preview=true", keys)).EnsureSuccessStatusCode();
        Assert.Equal(2, (await b.GetFromJsonAsync<JsonElement[]>("/api/catalog/shared"))!.Length);
        (await a.PostAsJsonAsync("/api/sharing/revoke", keys)).EnsureSuccessStatusCode();
        var copy = await Create(b, $"profiles/{one}/copy", new { });
        await Create(b, $"profiles/{copy}/publish?version=1", new { });
        await Create(b, "profiles", new Draft(copy, "草稿", 2, doc with { BaseYaml = "mode: global" }));
        await Create(a, "profiles", new Draft(one, "甲", 2, doc with { SourceIds = [second] }));
        Assert.Equal(2, (await b.GetFromJsonAsync<Source[]>("/api/sources"))!.Length);
        var changes = await a.GetFromJsonAsync<JsonElement>($"/api/profiles/{one}/sharing-changes");
        Assert.Equal(src, Assert.Single(changes.GetProperty("removed").EnumerateArray()).GetProperty("resourceId").GetGuid());
        await Create(a, $"profiles/{one}/publish?version=3", changes);
        Assert.Equal(second, Assert.Single((await b.GetFromJsonAsync<Source[]>("/api/sources"))!).Id);
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/sharing/promote", stale)).StatusCode);
        Assert.DoesNotContain("SG", await b.GetStringAsync(path));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        var cleaned = await db.Profiles.AsNoTracking().SingleAsync(p => p.Id == copy);
        Assert.Contains("mode: global", cleaned.Draft);
        Assert.DoesNotContain("mode: global", (await db.Revisions.SingleAsync(r => r.Id == cleaned.PublishedRevisionId)).Document);
        (await a.DeleteAsync($"/api/profiles/{two}")).EnsureSuccessStatusCode();
        await Create(a, "profiles", new Draft(one, "甲", 4, doc));
        var publish = $"/api/profiles/{one}/publish?version=5";
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync(publish, new { })).StatusCode);
        Assert.False(await db.Grants.AnyAsync(g => g.ResourceId == src));
        changes = await a.GetFromJsonAsync<JsonElement>($"/api/profiles/{one}/sharing-changes");
        Assert.Equal(src, Assert.Single(changes.GetProperty("added").EnumerateArray()).GetProperty("resourceId").GetGuid());
        (await a.PostAsJsonAsync(publish, changes)).EnsureSuccessStatusCode();
        Assert.True(await db.Grants.AnyAsync(g => g.ResourceId == src && g.Automatic));
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/sharing/promote", stale)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/sharing/revoke", new[] { stale })).StatusCode);
        await Create(a, "profiles", new Draft(one, "甲", 6, doc with { SourceIds = [second] }));
        await Create(a, $"profiles/{one}/publish?version=7", new { });
        (await a.DeleteAsync($"/api/resources/{src}")).EnsureSuccessStatusCode();
        var current = new GrantSelection(second, bob, (await db.Grants.SingleAsync(g => g.ResourceId == second)).Created, true);
        (await a.PostAsJsonAsync("/api/sharing/promote", current)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/sharing/revoke", new[] { current })).StatusCode);
        (await a.DeleteAsync($"/api/resources/{one}/grants/{bob}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path)).StatusCode);
        Assert.Equal(second, Assert.Single((await b.GetFromJsonAsync<Source[]>("/api/sources"))!).Id);
        Assert.False(await db.Grants.AnyAsync(g => g.ResourceId == match));
        (await a.PostAsJsonAsync("/api/sharing/grant", new BatchShare([one], bob, [match]))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path)).StatusCode);
        (await a.DeleteAsync($"/api/profiles/{one}")).EnsureSuccessStatusCode();
        Assert.False(await db.Grants.AnyAsync(g => g.ResourceId == match));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MutualSharesKeepIndependentPermissionsAndResumeOriginalLinks(bool hasBackup)
    {
        await using var app = Start();
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        var alice = await Login(a, new("alice", "owner-test"));
        var friend = new Credentials("bob", "friend-test");
        (await a.PostAsJsonAsync("/api/users", friend)).EnsureSuccessStatusCode();
        var bob = await Login(b, friend, false);
        var src = await Create(a, "sources", new ResourceInput("共享来源", BuildTests.Local("SG").Content));
        var other = await Create(a, "sources", new ResourceInput("替换来源", BuildTests.Local("TW").Content));
        var first = await Create(a, "rulesets", new ResourceInput("甲规则", "MATCH"));
        var second = await Create(b, "rulesets", new ResourceInput("乙规则", "MATCH"));
        var p = await Create(a, "profiles", new Draft(null, "甲", 0, Document(src, first)));
        await Create(a, $"profiles/{p}/publish?version=1", new { });
        (await a.PostAsJsonAsync($"/api/resources/{p}/grants", new GrantInput(bob, [src, first]))).EnsureSuccessStatusCode();
        var document = Document(src, second);
        if (hasBackup)
        {
            (await a.PostAsJsonAsync($"/api/resources/{other}/grants", new GrantInput(bob, []))).EnsureSuccessStatusCode();
            document = document with { SourceIds = [src, other] };
        }
        var collection = document.Collections.Single() with
        {
            Include = "SG|TW",
            Inputs = document.SourceIds.Select(id => new Input("source", id)).ToArray()
        };
        document = document with { Collections = [collection] };
        var q = await Create(b, "profiles", new Draft(null, "乙", 0, document));
        await Create(b, $"profiles/{q}/publish?version=1", new { });
        (await b.PostAsJsonAsync($"/api/resources/{q}/grants", new GrantInput(alice, [second]))).EnsureSuccessStatusCode();

        var link = await Create(a, $"profiles/{q}/tokens", new TokenInput("甲设备"));
        var path = await a.GetStringAsync($"/api/tokens/{link}");
        var ownLink = await Create(b, $"profiles/{q}/tokens", new TokenInput("乙设备"));
        var ownPath = await b.GetStringAsync($"/api/tokens/{ownLink}");
        Assert.Contains("SG", await a.GetStringAsync(path));
        // 甲移除共享来源。无论乙是否能重建，乙规则仍然共享给甲。
        await Create(a, "profiles", new Draft(p, "甲", 2, Document(other, second)));
        var changes = await a.GetFromJsonAsync<JsonElement>($"/api/profiles/{p}/sharing-changes");
        var response = await a.PostAsJsonAsync($"/api/profiles/{p}/publish?version=3", changes);
        response.EnsureSuccessStatusCode();
        var summary = Assert.Single((await a.GetFromJsonAsync<JsonElement[]>("/api/catalog/shared"))!);
        Assert.Equal(!hasBackup, summary.GetProperty("blocked").GetBoolean());
        Assert.False(summary.GetProperty("missing").GetBoolean());
        var shared = Assert.Single((await a.GetFromJsonAsync<JsonElement[]>("/api/profiles/shared"))!);
        var published = shared.GetProperty("document").Deserialize<Profile>(JsonSerializerOptions.Web)!;
        var draft = (await b.GetFromJsonAsync<Draft>($"/api/profiles/{q}"))!.Document;
        foreach (var cleaned in new[] { draft, published })
        {
            Assert.Equal(hasBackup ? new[] { other } : Array.Empty<Guid>(), cleaned.SourceIds);
            var remaining = Assert.Single(cleaned.Collections);
            Assert.Equal(collection.Id, remaining.Id);
            Assert.Equal(collection.Name, remaining.Name);
            Assert.Equal(collection.Include, remaining.Include);
            Assert.Equal(cleaned.SourceIds.Select(id => new Input("source", id)), remaining.Inputs);
            Assert.Equal(new Input("collection", collection.Id), Assert.Single(Assert.Single(cleaned.Groups).Members));
        }
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        Assert.True(await db.Grants.AnyAsync(g => g.ResourceId == second && g.UserId == alice && g.Automatic));
        Assert.True(await db.Profiles.AnyAsync(x => x.Id == p && x.CurrentBuildId != null && !x.Blocked));
        Assert.False(await db.Dependencies.AnyAsync(d => d.ResourceId == src));
        Assert.True(await db.Dependencies.AnyAsync(d => d.Published && d.ProfileId == q && d.ResourceId == second));
        if (!hasBackup)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await a.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await b.GetAsync(ownPath)).StatusCode);
            (await b.PostAsync($"/api/profiles/{q}/rebuild", null)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await a.GetAsync(path)).StatusCode);
            var repaired = draft with
            {
                SourceIds = [other],
                Collections = [draft.Collections.Single() with { Inputs = [new("source", other)] }]
            };
            await Create(b, "profiles", new Draft(q, "乙", 3, repaired));
            await Create(b, $"profiles/{q}/publish?version=4", new { });
        }
        Assert.DoesNotContain("SG", await a.GetStringAsync(path));
        Assert.Contains("TW", await a.GetStringAsync(path));
        Assert.Contains("TW", await b.GetStringAsync(ownPath));
    }

    [Fact]
    public async Task StartupRepairRemovesLostDraftReferencesOnlyOnce()
    {
        await using var app = Start();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        var owner = new Account { Name = "alice", NormalizedName = "ALICE" };
        var src = Guid.NewGuid();
        var rule = Guid.NewGuid();
        var doc = Document(src, rule);
        var profile = new LibraryProfile { OwnerId = owner.Id, Name = "历史草稿", Draft = JsonSerializer.Serialize(doc) };
        db.AddRange(owner, profile, new Dependency(profile.Id, src, false), new Dependency(profile.Id, rule, false));
        await db.SaveChangesAsync();
        var cleanup = scope.ServiceProvider.GetRequiredService<Subloom.Server.Services.Sharing.GrantCleanup>();
        await cleanup.RepairAsync();
        await cleanup.RepairAsync();
        Assert.Empty(await db.Dependencies.Where(d => d.ProfileId == profile.Id).ToListAsync());
        Assert.Equal(1, profile.Version);
        Assert.Null(profile.CurrentBuildId);
        Assert.DoesNotContain(src.ToString(), profile.Draft);
        Assert.DoesNotContain(rule.ToString(), profile.Draft);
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
