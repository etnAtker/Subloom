using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Subloom.Contracts;
using Subloom.Server;
using Xunit;

namespace Subloom.Tests;

public class AgentTests
{
    [Theory]
    [InlineData("1.2.3+0123456789", "1.2.3")]
    [InlineData("1.2.3-rc.1+0123456789", "1.2.3-rc.1")]
    [InlineData("0.0.0-dev+0123456789", "0.0.0-dev+0123456")]
    [InlineData("0.0.0-dev", "0.0.0-dev")]
    public void DisplaysProductVersion(string informational, string expected) =>
        Assert.Equal(expected, BuildVersion.Format(informational));

    [Fact]
    public async Task RealHostsRegisterReportTlsFailureAndRotate()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = "http://" + listener.LocalEndpoint;
        listener.Stop();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var dir = Path.Combine(AppContext.BaseDirectory, "data", Guid.NewGuid().ToString());
        var children = new List<Process>();
        void Launch(string mode, string token = "")
        {
            var start = new ProcessStartInfo("dotnet", "Subloom.Host.dll " + mode)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            start.Environment["DATA_DIR"] = Path.Combine(dir, mode);
            start.Environment["ASPNETCORE_URLS"] = address;
            start.Environment["SERVER_URL"] = address;
            start.Environment["AGENT_TOKEN"] = token;
            var process = Process.Start(start)!;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            children.Add(process);
        }
        async Task Wait(Func<Task<bool>> test)
        {
            for (var i = 0; i < 100; i++)
            {
                try { if (await test()) return; } catch (HttpRequestException) { }
                await Task.Delay(100);
            }
            Assert.Fail("等待服务状态超时");
        }
        try
        {
            Launch("server");
            await Wait(async () => (await client.GetAsync("/api/auth/session")).IsSuccessStatusCode);
            Assert.Null((await AccountTests.SessionOf(client)).ServerVersion);
            var login = new Credentials("admin", "temporary-pass");
            (await client.PostAsJsonAsync("/api/auth/initialize", login)).EnsureSuccessStatusCode();
            (await client.PostAsJsonAsync("/api/auth/login", login)).EnsureSuccessStatusCode();
            Assert.Equal(BuildVersion.Display, (await AccountTests.SessionOf(client)).ServerVersion);
            var response = await client.PostAsJsonAsync("/api/agents", new AgentInput("家庭"));
            var agent = await response.Content.ReadFromJsonAsync<JsonElement>();
            var id = agent.GetProperty("id").GetGuid();
            var token = agent.GetProperty("token").GetString()!;
            async Task<bool> Online() => (await client.GetFromJsonAsync<JsonElement[]>("/api/agents"))![0]
                .GetProperty("online").GetBoolean();
            Launch("agent", token);
            await Wait(Online);
            await Wait(async () => (await client.GetFromJsonAsync<JsonElement[]>("/api/agents"))![0]
                .TryGetProperty("version", out var version) && version.GetString() == BuildVersion.Display);
            (await client.PostAsync($"/api/agents/{id}/ping", null)).EnsureSuccessStatusCode();
            var input = new RemoteInput("blocked", address.Replace("http:", "https:") + "/secret", AgentId: id, Cron: "0 0 * * *");
            var resource = await client.PostAsJsonAsync("/api/sources/remote", input);
            var source = await resource.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Guid>();
            (await client.PostAsync($"/api/sources/{source}/refresh", null)).EnsureSuccessStatusCode();
            await Wait(async () => (await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!.Any(t =>
                t.ResourceId == source && t.Error == "TLS 握手失败"));
            var rotation = (await client.PostAsync($"/api/agents/{id}/rotate", null)).EnsureSuccessStatusCode();
            var next = (await rotation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
            await Wait(async () => !await Online());
            (await client.PostAsync($"/api/sources/{source}/refresh", null)).EnsureSuccessStatusCode();
            await Wait(async () => (await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!.Any(t =>
                t.ResourceId == source && t.Error == "Agent 离线"));
            await using (var db = new SqliteConnection($"Data Source={Path.Combine(dir, "server", "subloom.db")}"))
            {
                await db.OpenAsync();
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    using var due = db.CreateCommand();
                    due.CommandText = "UPDATE Resources SET NextFetchAt='2000-01-01 00:00:00'";
                    await due.ExecuteNonQueryAsync();
                    await Wait(async () => (await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!.Count(t =>
                        t.Trigger == "定时" && t.Error == "Agent 离线") == attempt);
                }
            }
            Launch("agent", next);
            await Wait(Online);
            await Wait(async () => (await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!.Any(t =>
                t.Trigger == "定时" && t.Error == "TLS 握手失败"));
            await Task.Delay(1700);
            Assert.Single((await client.GetFromJsonAsync<TaskLog[]>("/api/tasks"))!, t =>
                t.Trigger == "定时" && t.Error == "TLS 握手失败");
            var logs = Path.Combine(dir, "server", "logs");
            var log = string.Join("", Directory.GetFiles(logs, "subloom-*.log").Select(path =>
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }));
            Assert.Contains("[WRN] [Subloom.Server.Updates]", log);
            Assert.Contains(source.ToString(), log);
            Assert.Contains("TLS 握手失败", log);
            Assert.DoesNotContain("/secret", log);
            Assert.DoesNotContain(token, log);
            Assert.DoesNotContain("Request starting", log);
            Assert.False(Directory.Exists(Path.Combine(dir, "agent")));
        }
        finally
        {
            foreach (var child in children)
            {
                if (!child.HasExited) child.Kill();
                await child.WaitForExitAsync();
                child.Dispose();
            }
        }
    }
}
