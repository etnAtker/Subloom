using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Subloom.Contracts;
using Subloom.Core;
using Subloom.Server;
using Xunit;
using static Subloom.Tests.SharingTests;

namespace Subloom.Tests;

public class MirrorTests
{
    private const string Origin = "https://rules.example.org/raw/";
    private const string Target = "https://cdn.example.org/";
    private static readonly MirrorInput Input = new("镜像 A", Origin, Target);

    private sealed class Capture : IOutlet
    {
        public List<(Guid? Agent, Fetch Request)> Requests { get; } = [];
        public int Status { get; set; } = 200;
        public string Body { get; set; } = "DOMAIN,example.org";
        public Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct)
        {
            Requests.Add((agentId, job));
            return Task.FromResult(new FetchResult(job.RequestId, Status, System.Text.Encoding.UTF8.GetBytes(Body),
                new() { ["ETag"] = ["\"rules\""] }, 1));
        }
    }

    [Fact]
    public async Task PartialRuleImportIsSuccessfulAndNoticeTracksLastValidResponse()
    {
        var outlet = new Capture { Body = "URL-REGEX,skip\nDOMAIN,example.org" };
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IOutlet>(outlet)));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var id = await Create(client, "rulesets/remote", new RemoteInput("媒体", Origin));
        Task<TaskLog> Refresh() => RemoteTests.RefreshResource(client, $"rulesets/{id}");
        async Task<ResourceState> State() =>
            (await client.GetFromJsonAsync<JsonElement>("/api/resources"))[0].GetProperty("settings")
                .Deserialize<ResourceState>(JsonSerializerOptions.Web)!;
        var first = await Refresh();
        Assert.Equal("快照", first.Stage);
        Assert.Null(first.Error);
        Assert.Equal("已导入 1 条规则，跳过 1 条 URL-REGEX", first.Notice);
        var state = await State();
        Assert.Null(state.Error);
        Assert.NotNull(state.LastSuccessAt);
        Assert.Equal(first.Notice, state.Notice);
        outlet.Status = 304;
        Assert.Equal(first.Notice, (await Refresh()).Notice);
        outlet.Status = 200;
        outlet.Body = "URL-REGEX,skip";
        var failed = await Refresh();
        Assert.Contains("没有可用规则", failed.Error);
        Assert.Null(failed.Notice);
        Assert.Equal("DOMAIN,example.org", Assert.Single((await client.GetFromJsonAsync<Ruleset[]>("/api/rulesets"))!).Content);
        outlet.Body = "# comment\nDOMAIN,example.org,DIRECT";
        Assert.Contains("第 2 行", (await Refresh()).Error);
        outlet.Body = "DOMAIN,example.org";
        Assert.Equal("未变化", (await Refresh()).Stage);
        state = await State();
        Assert.Null(state.Error);
        Assert.Null(state.Notice);
    }

    [Fact]
    public async Task UserAgentPrecedenceBeforeAgentDispatch()
    {
        var outlet = new Capture { Status = 502 };
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IOutlet>(outlet)));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var response = await client.PostAsJsonAsync("/api/agents", new AgentInput("出口"));
        var agentId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        async Task<string?> FetchUa(string route, RemoteInput input)
        {
            var id = await Create(client, $"{route}/remote", input);
            await RemoteTests.RefreshResource(client, $"{route}/{id}");
            var (agent, job) = outlet.Requests.Last();
            Assert.Equal(agentId, agent);
            return job.Headers.GetValueOrDefault("User-Agent")?.Single();
        }

        var source = new RemoteInput("订阅", Origin, AgentId: agentId);
        Assert.Equal("clash.meta/v1.19.36", await FetchUa("sources", source));
        var custom = source with { Name = "请求头", Headers = "user-agent: Custom" };
        Assert.Equal("Custom", await FetchUa("sources", custom));
        Assert.Equal("Override", await FetchUa("sources", custom with { Name = "指定", UserAgent = "Override" }));
        Assert.Null(await FetchUa("rulesets", source with { Name = "规则" }));
    }

    [Fact]
    public async Task RewriteBeforeDispatchAndKeepLastSnapshot()
    {
        var outlet = new Capture();
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IOutlet>(outlet)));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var mirror = await Create(client, "mirrors", Input);
        var url = Origin + "a%20b.list?ref=main";
        var input = new RemoteInput("远程", url, UserAgent: "Test", MirrorId: mirror,
            Headers: "Cookie: private\nAuthorization: Bearer private\nX-Private: private\nAccept: text/plain");
        var id = await Create(client, "rulesets/remote", input);
        Task<TaskLog> Refresh() => RemoteTests.RefreshResource(client, $"rulesets/{id}");
        var log = await Refresh();
        Assert.Null(log.Error);
        Assert.Equal(Input.Name, log.MirrorName);
        var (agent, first) = Assert.Single(outlet.Requests);
        Assert.Null(agent);
        Assert.Equal(Target + "a%20b.list?ref=main", first.Url);
        Assert.Equal(["Accept", "User-Agent"], first.Headers.Keys.Order().ToArray());
        await Refresh();
        Assert.True(outlet.Requests.Last().Request.Headers.ContainsKey("If-None-Match"));
        var changed = Input with { Original = "https://", Replacement = Target + "https://" };
        (await client.PutAsJsonAsync($"/api/mirrors/{mirror}", changed)).EnsureSuccessStatusCode();
        outlet.Status = 502;
        Assert.Equal("HTTP 502", (await Refresh()).Error);
        Assert.Equal(3, outlet.Requests.Count);
        Assert.Equal(Target + url, outlet.Requests.Last().Request.Url);
        Assert.False(outlet.Requests.Last().Request.Headers.ContainsKey("If-None-Match"));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Accounts>();
        Assert.NotNull((await db.Rulesets.AsNoTracking().SingleAsync()).SnapshotId);
        var agentResponse = await client.PostAsJsonAsync("/api/agents", new { name = "出口" });
        var agentId = (await agentResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await client.PutAsJsonAsync($"/api/rulesets/{id}/remote", input with { AgentId = agentId })).EnsureSuccessStatusCode();
        outlet.Status = 200;
        await Refresh();
        Assert.Equal(agentId, outlet.Requests.Last().Agent);
        Assert.Equal(Target + url, outlet.Requests.Last().Request.Url);
        (await client.DeleteAsync($"/api/mirrors/{mirror}")).EnsureSuccessStatusCode();
        Assert.Null((await Refresh()).MirrorName);
        Assert.Equal(url, outlet.Requests.Last().Request.Url);
        Assert.False(outlet.Requests.Last().Request.Headers.ContainsKey("If-None-Match"));
        Assert.True(outlet.Requests.Last().Request.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task ScopedBatchAndSharedCopy()
    {
        await using var app = AccountTests.Start();
        using var owner = app.CreateClient();
        using var other = app.CreateClient();
        await Login(owner, new("alice", "owner-test"));
        var account = new Credentials("bob", "friend-test");
        (await owner.PostAsJsonAsync("/api/users", account)).EnsureSuccessStatusCode();
        var bob = await Login(other, account, false);
        var mirror = await Create(owner, "mirrors", Input);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync($"/api/mirrors/{mirror}")).StatusCode);
        Assert.Single((await other.GetFromJsonAsync<Mirror[]>("/api/mirrors"))!);
        var input = new RemoteInput("测试", Origin + "a.list", MirrorId: mirror);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/sources/remote", input)).StatusCode);
        foreach (var url in new[] { Target, Origin + "a?token=secret", "https://u:p@rules.example.org/raw/a" })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/rulesets/remote", input with { Url = url })).StatusCode);
        var a = await Create(owner, "rulesets/remote", input with { MirrorId = null });
        var b = await Create(owner, "rulesets/remote", new RemoteInput("其他", Target + "b"));
        const string route = "/api/rulesets/mirror";
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(route, new MirrorSelection([a], mirror))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(route, new MirrorSelection([a, b], mirror))).StatusCode);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Accounts>();
        Task<Guid?> MirrorOf(Guid id) => db.Resources.Where(x => x.Id == id).Select(x => x.MirrorId).SingleAsync();
        Assert.Null(await MirrorOf(a));
        (await owner.PutAsJsonAsync(route, new MirrorSelection([a], mirror))).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync($"/api/resources/{a}/grants", new GrantInput(bob, []))).EnsureSuccessStatusCode();
        var copy = await Create(other, $"rulesets/{a}/copy", new { });
        Assert.Equal(mirror, await MirrorOf(copy));
        (await owner.PutAsJsonAsync(route, new MirrorSelection([a], null))).EnsureSuccessStatusCode();
        Assert.Null(await MirrorOf(a));
        Assert.Equal(mirror, await MirrorOf(copy));
        (await owner.PutAsJsonAsync($"/api/mirrors/{mirror}", Input with { Original = Target })).EnsureSuccessStatusCode();
        Assert.Null(await MirrorOf(copy));
    }
}
