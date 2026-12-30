using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Subloom.Contracts;
using Subloom.Transport;
using Subloom.Core;
using Subloom.Server;
using Subloom.Server.Services.Resources;
using Xunit;
using static Subloom.Tests.SharingTests;

namespace Subloom.Tests;

public class RemoteTests
{
    private sealed class ReconnectingOutlet(AgentConnections connections) : IOutlet
    {
        public Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct)
        {
            // 注册时还没有待补拉标记，旧连接的离线结果稍后才入库。
            connections.Online[agentId!.Value] = new("new", 1, () => { });
            return Task.FromResult(new FetchResult(job.RequestId, 0, [], [], 0, FetchError.Offline));
        }
    }

    [Theory]
    [InlineData("定时", false, true)]
    [InlineData("定时", true, false)]
    [InlineData("手动", false, false)]
    public async Task ReconnectBeforeOfflineResultCommits(string trigger, bool manualOnly, bool retry)
    {
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddSingleton<IOutlet, ReconnectingOutlet>()));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var response = await client.PostAsJsonAsync("/api/agents", new AgentInput("出口"));
        var agent = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var id = await Create(client, "rulesets/remote", new RemoteInput("规则", "https://example.org/",
            AgentId: agent, Cron: "0 0 1 1 *"));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        var row = (await db.Resources.FindAsync(id))!;
        if (manualOnly)
            (await client.PutAsJsonAsync($"/api/rulesets/{id}/remote",
                new RemoteInput("规则", "https://example.org/", AgentId: agent))).EnsureSuccessStatusCode();
        var service = scope.ServiceProvider.GetRequiredService<ResourceUpdateService>();
        await service.RefreshAsync(row, Guid.NewGuid(), trigger, CancellationToken.None);
        await db.Entry(row).ReloadAsync();
        Assert.Equal(manualOnly, row.NextFetchAt == null);
        Assert.Equal(retry, row.NextFetchAt <= DateTime.UtcNow);
        Assert.False(row.RetryOnConnect);
    }

    private sealed class HeldRequest : HttpMessageHandler
    {
        public readonly List<string> Paths = [];
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath == "/hold")
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(ct);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("MATCH") };
        }
    }

    [Fact]
    public async Task WaitingForCapacityDoesNotSpendTheHttpTimeout()
    {
        var handler = new HeldRequest();
        using var http = new PublicHttp(new Limits(Capacity: 1, Timeout: 1), handler);
        var job = new Fetch(Guid.NewGuid(), "https://example.org/hold", [], DateTime.MaxValue, 1024, 0);
        var first = http.SendAsync(job, default);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = http.SendAsync(job with { RequestId = Guid.NewGuid() }, default);
        var last = http.SendAsync(job with { RequestId = Guid.NewGuid(), Url = "https://example.org/ok" }, default);
        Assert.Equal(FetchError.Canceled, (await first).Failure);
        Assert.Equal(FetchError.Canceled, (await second).Failure);
        Assert.Equal(200, (await last).Status);
    }

    [Fact]
    public async Task PollOnlyOwnActiveRefreshIdsAndKeepHistoryIndependent()
    {
        var handler = new HeldRequest();
        using var http = new PublicHttp(new Limits(), handler);
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(http)));
        using var a = app.CreateClient();
        using var b = app.CreateClient();
        await Login(a, new("admin", "admin-test"));
        var member = new Credentials("friend", "friend-test");
        (await a.PostAsJsonAsync("/api/users", member)).EnsureSuccessStatusCode();
        await Login(b, member, false);
        var resource = await Create(a, "rulesets/remote", new RemoteInput("规则", "https://example.org/hold"));
        var started = await a.PostAsJsonAsync("/api/resources/refresh", new[] { resource });
        var id = Assert.Single((await started.Content.ReadFromJsonAsync<Guid[]>())!);
        var ids = Enumerable.Range(0, 205).Select(_ => Guid.NewGuid()).Append(id).ToArray();
        async Task<Guid[]> Running(HttpClient client)
        {
            var response = await client.PostAsJsonAsync("/api/tasks/running", ids);
            return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Guid[]>())!;
        }
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(id, Assert.Single(await Running(a)));
        Assert.Empty(await Running(b));
        handler.Release.SetResult();
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while ((await Running(a)).Length > 0) await Task.Delay(20, wait.Token);
        Assert.Contains((await a.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!, t => t.Id == id && t.Error == null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditDuringRefreshKeepsValidResultAndQueuesOnlyChangedRequest(bool changeUrl)
    {
        var handler = new HeldRequest();
        using var http = new PublicHttp(new Limits(), handler);
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(http)));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var input = new RemoteInput("规则", "https://example.org/hold");
        var id = await Create(client, "rulesets/remote", input);
        var edit = $"/api/rulesets/{id}/remote";
        var started = await client.PostAsync($"/api/rulesets/{id}/refresh", null);
        var task = (await started.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("taskId").GetGuid();
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (changeUrl)
        {
            input = input with { Url = "https://example.org/new" };
            var changed = await client.PutAsJsonAsync(edit, input);
            task = Guid.Parse(changed.EnsureSuccessStatusCode().Headers.GetValues("X-Refresh-Task").Single());
        }
        var plan = await client.PutAsJsonAsync(edit, input with { Cron = "0 0 1 1 *" });
        Assert.False(plan.EnsureSuccessStatusCode().Headers.Contains("X-Refresh-Task"));
        Assert.Equal(["/hold"], handler.Paths);
        handler.Release.SetResult();
        Assert.Null((await WaitForTask(client, task)).Error);
        Assert.Equal(changeUrl ? ["/hold", "/new"] : ["/hold"], handler.Paths);
        Assert.Single((await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!);
        var state = (await client.GetFromJsonAsync<JsonElement>("/api/resources"))[0].GetProperty("settings");
        Assert.Equal(1, state.GetProperty("nextFetchAt").GetDateTime().DayOfYear);
    }

    [Fact]
    public async Task DisabledOutletCanBeRetainedButNotAssigned()
    {
        using var http = new PublicHttp(new Limits(), new HeldRequest());
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(http)));
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var created = await client.PostAsJsonAsync("/api/agents", new AgentInput("出口"));
        var agent = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var remote = new RemoteInput("测试", "https://example.invalid/", AgentId: agent);
        var id = await Create(client, "rulesets/remote", remote);
        (await client.PostAsync($"/api/agents/{agent}/disable", null)).EnsureSuccessStatusCode();
        var edit = $"/api/rulesets/{id}/remote";
        (await client.PutAsJsonAsync(edit, remote with { Name = "改名" })).EnsureSuccessStatusCode();
        Assert.Equal("Agent 离线", (await RefreshResource(client, $"rulesets/{id}")).Error);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/sources/remote", remote)).StatusCode);
        var changed = await client.PutAsJsonAsync(edit, remote with { AgentId = null });
        await WaitForTask(client, Guid.Parse(changed.EnsureSuccessStatusCode().Headers.GetValues("X-Refresh-Task").Single()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(edit, remote)).StatusCode);
    }

    [Fact]
    public async Task NodePreviewSkipsOnlyMissingSnapshotsWhileBuildRequiresAll()
    {
        await using var app = AccountTests.Start();
        using var client = app.CreateClient();
        await Login(client, new("admin", "admin-test"));
        var ready = await Create(client, "sources", new ResourceInput("可用", BuildTests.Local("HK").Content));
        var empty = await Create(client, "sources/remote", new RemoteInput("空", "https://example.invalid/"));
        var rule = await Create(client, "rulesets", new ResourceInput("兜底", "MATCH"));
        var doc = Document(ready, rule);
        var mixed = doc.Collections[0] with { Inputs = [new("source", ready), new("source", empty)] };
        doc = doc with { SourceIds = [ready, empty], Collections = [mixed] };
        var response = await client.PostAsJsonAsync("/api/profiles/nodes", doc);
        var preview = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SelectionPreview>())!;
        Assert.Equal(empty, Assert.Single(preview.UnavailableSources));
        Assert.Equal(Assert.Single(preview.Nodes).NodeId, Assert.Single(preview.Matches[mixed.Id]));
        Assert.Empty(preview.Errors);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/profiles/preview", doc)).StatusCode);
        var profile = await Create(client, "profiles", new Draft(null, "测试", 0, doc));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/profiles/{profile}/publish?version=1", null)).StatusCode);
    }

    internal static async Task<TaskLog> RefreshResource(HttpClient a, string resource)
    {
        var response = await a.PostAsync($"/api/{resource}/refresh", null);
        var task = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("taskId").GetGuid();
        return await WaitForTask(a, task);
    }

    internal static async Task<TaskLog> WaitForTask(HttpClient a, Guid task)
    {
        for (int i = 0; i < 100; i++)
        {
            var logs = await a.GetFromJsonAsync<TaskLog[]>("/api/tasks");
            if (logs!.FirstOrDefault(t => t.Id == task) is TaskLog result) return result;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    [Theory]
    [InlineData(SocketError.HostNotFound, "DNS 解析失败")]
    [InlineData(SocketError.ConnectionRefused, "连接失败 (ConnectionRefused)")]
    public async Task ReportsConnectionReasonWithoutUpstreamSecrets(SocketError code, string reason)
    {
        using var http = new PublicHttp(new Limits(), new SocketsHttpHandler { ConnectCallback = (_, _) => throw new SocketException((int)code) });
        var job = new Fetch(Guid.NewGuid(), "https://example.org/secret", [], DateTime.UtcNow.AddSeconds(5), 1024, 0);
        var result = await http.SendAsync(job, CancellationToken.None);
        Assert.Equal(reason, result.Describe());
    }

    [Fact]
    public async Task ControlledUpstreamConditionalRefreshAndRestore()
    {
        var body = BuildTests.Local("HK").Content;
        var requested = 0;
        string? receivedUserAgent = null;
        var mode = "ok";
        var download = 11;
        var builder = WebApplication.CreateBuilder();
        using var key = RSA.Create(2048);
        var certRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = certRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        using var cert = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
        await using var upstream = builder.Build();
        upstream.MapGet("/", async ctx =>
        {
            Interlocked.Increment(ref requested);
            receivedUserAgent = ctx.Request.Headers.UserAgent.ToString();
            if (mode == "redirect") { ctx.Response.Redirect("http://127.0.0.1/private"); return; }
            if (mode == "cached" && ctx.Request.Headers.IfNoneMatch == "\"A\"")
            {
                ctx.Response.StatusCode = 304;
                return;
            }
            ctx.Response.Headers.ETag = "\"A\"";
            ctx.Response.Headers["Subscription-Userinfo"] = $"upload=5; download={download}; total=900";
            await ctx.Response.WriteAsync(mode == "error" ? "<html>" : body);
        });
        upstream.MapGet("/origin", (HttpContext ctx) =>
        {
            if (ctx.Request.Headers.Authorization != "Basic dXNlcjpwYXNz" ||
                !ctx.Request.Headers.GetCommaSeparatedValues("X-Private").SequenceEqual(["one", "two"]))
                return Results.BadRequest();
            return Results.Redirect($"https://localhost:{ctx.Connection.LocalPort}/destination");
        });
        upstream.MapGet("/destination", (HttpContext ctx) =>
            ctx.Request.Headers.UserAgent == "Subloom-Test" && !ctx.Request.Headers.ContainsKey("Authorization")
            && !ctx.Request.Headers.ContainsKey("X-Private") && !ctx.Request.Headers.ContainsKey("Cookie")
                ? Results.Ok() : Results.BadRequest());
        upstream.MapGet("/mirror/{**path}", (HttpContext ctx) =>
            ctx.Request.Path == "/mirror/https://example.org/a.list" && ctx.Request.Query["ref"] == "main" &&
            !ctx.Request.Headers.ContainsKey("Authorization") && !ctx.Request.Headers.ContainsKey("X-Private")
                ? Results.Text("DOMAIN,example.org") : Results.BadRequest());
        await upstream.StartAsync();
        var upstreamUrl = upstream.Urls.Single();
        using var http = new PublicHttp(new Limits(), new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, presented, _, _) => cert.Equals(presented) }
        });
        var origin = new UriBuilder(upstreamUrl) { UserName = "user", Password = "pass", Path = "/origin" };
        var redirected = await http.SendAsync(new Fetch(Guid.NewGuid(), origin.Uri.AbsoluteUri,
            new() { ["User-Agent"] = ["Subloom-Test"], ["X-Private"] = ["one", "two"], ["Cookie"] = ["test=1"] },
            DateTime.UtcNow.AddSeconds(5), 1024, 1), default);
        Assert.Equal(200, redirected.Status);
        await using var factory = AccountTests.Start();
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(services => services.AddSingleton(http)));
        using var a = app.CreateClient();
        await Login(a, new("user", "test-12345"));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/sources/remote",
            new RemoteInput("不安全", "http://example.org/"))).StatusCode);
        var source = new RemoteInput("上游", upstreamUrl,
            Headers: "X-Test: first\nX-Test: second", Cron: "0 0 0 1 1 *");
        var src = await Create(a, "sources/remote", source);
        Task<TaskLog> Refresh() => RefreshResource(a, $"sources/{src}");
        var mirror = await Create(a, "mirrors", new MirrorInput("本地镜像", "https://", upstreamUrl + "/mirror/https://"));
        var remote = await Create(a, "rulesets/remote", new RemoteInput("镜像规则", "https://example.org/a.list?ref=main",
            Headers: "Authorization: Bearer private\nX-Private: private", MirrorId: mirror));
        Assert.Equal("快照", (await RefreshResource(a, $"rulesets/{remote}")).Stage);
        Assert.Equal("快照", (await Refresh()).Stage);
        Assert.Equal("clash.meta/v1.19.36", receivedUserAgent);
        var updatedPlan = await a.PutAsJsonAsync($"/api/sources/{src}/remote",
            source with { Cron = "30 5 1 1 *", Zone = "Asia/Shanghai" });
        Assert.False(updatedPlan.EnsureSuccessStatusCode().Headers.Contains("X-Refresh-Task"));
        var rule = await Create(a, "rulesets", new ResourceInput("默认", "MATCH"));
        var profile = Document(src, rule) with
        {
            InfoOptions = new(true,
            new InfoGroup("流量", "both", true, true, true, true, true), 6)
        };
        var p = await Create(a, "profiles", new Draft(null, "我的 订阅", 0, profile));
        await Create(a, $"profiles/{p}/publish?version=1", new { });
        var token = await Create(a, $"profiles/{p}/tokens", new TokenInput("test"));
        var url = await a.GetStringAsync($"/api/tokens/{token}");
        var first = await a.GetAsync(url);
        Assert.Equal("我的 订阅", first.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("6", first.Headers.GetValues("Profile-Update-Interval").Single());
        using var conditional = new HttpRequestMessage(HttpMethod.Get, url);
        conditional.Headers.TryAddWithoutValidation("If-None-Match", $"\"older\", {first.Headers.ETag}");
        var notModified = await a.SendAsync(conditional);
        Assert.Equal(System.Net.HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal("6", notModified.Headers.GetValues("Profile-Update-Interval").Single());
        Assert.Equal("download=11; total=900; upload=5", first.Headers.GetValues("Subscription-Userinfo").Single());
        Assert.Contains("流量", await first.Content.ReadAsStringAsync());
        Assert.Equal(1, requested);
        mode = "cached";
        Assert.Equal("未变化", (await Refresh()).Stage);
        mode = "ok";
        Assert.Equal("未变化", (await Refresh()).Stage);
        download = 50;
        Assert.Equal("快照", (await Refresh()).Stage);
        for (var i = 0; i < 100 && (await a.GetAsync(url)).Headers.ETag?.Tag == first.Headers.ETag?.Tag; i++)
            await Task.Delay(100);
        var updated = await a.GetAsync(url);
        Assert.NotEqual(first.Headers.ETag, updated.Headers.ETag);
        Assert.Contains("download=50", updated.Headers.GetValues("Subscription-Userinfo").Single());
        mode = "error";
        Assert.NotNull((await Refresh()).Error);
        mode = "redirect";
        Assert.Equal("不允许降级到 HTTP", (await Refresh()).Error);
        Assert.Equal(updated.Headers.ETag, (await a.GetAsync(url)).Headers.ETag);
        mode = "ok";
        var limited = await http.SendAsync(new Fetch(Guid.NewGuid(), upstreamUrl, [],
            DateTime.UtcNow.AddSeconds(5), 10, 0), default);
        Assert.Equal("响应正文超限", limited.Describe());
        var tasks = await a.GetFromJsonAsync<TaskLog[]>("/api/tasks?limit=2");
        Assert.Equal(tasks![1].Id, Assert.Single((await a.GetFromJsonAsync<TaskLog[]>("/api/tasks?offset=1&limit=1"))!).Id);
        var access = $"/api/tokens/{token}/logs";
        var logs = await a.GetFromJsonAsync<Access[]>(access + "?limit=2");
        Assert.Equal(logs![1].Id, Assert.Single((await a.GetFromJsonAsync<Access[]>(access + "?limit=1&offset=1"))!).Id);
        (await a.PutAsJsonAsync("/api/maintenance/retention", new Retention(1, 0, 0, 0, 0, 0))).EnsureSuccessStatusCode();
        var cleanup = await a.PostAsync("/api/maintenance/cleanup", null);
        Assert.Equal(0, await cleanup.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<int>());
        (await a.PutAsJsonAsync("/api/maintenance/retention", new Retention(1, 1, 1, 1, 1, 1))).EnsureSuccessStatusCode();
        (await a.PostAsync("/api/maintenance/cleanup", null)).EnsureSuccessStatusCode();
        var file = await (await a.PostAsync("/api/maintenance/backup", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
        var dir = Path.GetDirectoryName(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions
            .GetDbConnection(db.Database).DataSource)!;
        var restored = Directory.CreateDirectory(Path.Combine(dir, "restore")).FullName;
        File.Copy(Path.Combine(dir, "backups", file), Path.Combine(restored, "subloom.db"));
        await using var second = factory.WithWebHostBuilder(b => b.UseSetting("DATA_DIR", restored));
        using var client = second.CreateClient();
        Assert.Equal(updated.Headers.ETag, (await client.GetAsync(url)).Headers.ETag);
    }
}
