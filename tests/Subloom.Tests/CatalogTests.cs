using System.Net.Http.Json;
using System.Text.Json;
using Subloom.Server;
using Xunit;
using static Subloom.Tests.SharingTests;

namespace Subloom.Tests;

public class CatalogTests
{
    [Fact]
    public async Task ListsOmitBodiesAndRefreshRuleStatsOnSnapshotChange()
    {
        await using var app = AccountTests.Start();
        using var client = app.CreateClient();
        await Login(client, new("owner", "owner-test"));
        var source = await Create(client, "sources", new ResourceInput("来源", BuildTests.Local("HK").Content));
        var rule = await Create(client, "rulesets", new ResourceInput("兜底", "# 备注\n mAtCh\n"));
        var document = Document(source, rule);
        var profile = await Create(client, "profiles", new Draft(null, "主配置", 0, document));
        var objects = await client.GetFromJsonAsync<JsonElement[]>("/api/catalog/objects");
        Assert.Equal(3, objects!.Length);
        Assert.All(objects, row => Assert.Equal(["id", "name"], row.EnumerateObject().Select(p => p.Name)));
        var profileRow = Assert.Single((await client.GetFromJsonAsync<JsonElement[]>("/api/catalog/profiles"))!);
        Assert.False(profileRow.TryGetProperty("document", out _));
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/catalog/resources?source=true");
        Assert.False(catalog.GetProperty("sources")[0].TryGetProperty("content", out _));
        const string path = "/api/catalog/resources?source=false";
        var stats = Assert.Single((await client.GetFromJsonAsync<ResourceCatalog>(path))!.Rules);
        Assert.True(stats.HasMatch);
        Assert.Equal(1, stats.Count);
        (await client.PutAsJsonAsync($"/api/rulesets/{rule}", new ResourceInput("规则", "DOMAIN,example.org"))).EnsureSuccessStatusCode();
        await Create(client, "rulesets", new ResourceInput("其他规则", "DOMAIN,other.example"));
        var update = await client.PostAsJsonAsync(path, new[] { rule });
        Assert.False(Assert.Single((await update.Content.ReadFromJsonAsync<ResourceCatalog>())!.Rules).HasMatch);
        Assert.Contains("HK", await client.GetStringAsync($"/api/resources/{source}/content"));
        Assert.Equal("主配置", (await client.GetFromJsonAsync<Draft>($"/api/profiles/{profile}"))!.Name);
        var preview = await client.PostAsJsonAsync("/api/profiles/nodes", document);
        var version = preview.Headers.GetValues("X-Nodes-Version").Single();
        var repeated = await client.PostAsJsonAsync("/api/profiles/nodes?nodesVersion=" + version, document);
        var result = await repeated.Content.ReadFromJsonAsync<SelectionPreview>();
        Assert.Empty(result!.Nodes);
        Assert.NotEmpty(result.Matches);
    }

    [Fact]
    public async Task HistoryPagesKeepBuildsWithTheirRevision()
    {
        await using var app = AccountTests.Start();
        using var client = app.CreateClient();
        await Login(client, new("owner", "owner-test"));
        var source = await Create(client, "sources", new ResourceInput("来源", BuildTests.Local("HK").Content));
        var rule = await Create(client, "rulesets", new ResourceInput("兜底", "MATCH"));
        var profile = await Create(client, "profiles", new Draft(null, "配置", 0, Document(source, rule)));
        var first = await Create(client, $"profiles/{profile}/publish?version=1", new { });
        var second = await Create(client, $"profiles/{profile}/publish?version=2", new { });
        var path = $"/api/profiles/{profile}/history?limit=1&offset=";
        var latest = Assert.Single((await client.GetFromJsonAsync<JsonElement[]>(path + 0))!);
        var previous = Assert.Single((await client.GetFromJsonAsync<JsonElement[]>(path + 1))!);
        Assert.True(latest.GetProperty("current").GetBoolean());
        Assert.Equal(second, latest.GetProperty("builds")[0].GetProperty("id").GetGuid());
        Assert.Equal(first, previous.GetProperty("builds")[0].GetProperty("id").GetGuid());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(path + 2))!);
    }
}
