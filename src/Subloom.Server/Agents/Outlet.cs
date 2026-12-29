using Microsoft.AspNetCore.SignalR;
using Subloom.Contracts;
using Subloom.Transport;

namespace Subloom.Server;

public sealed class Outlet(PublicHttp direct, AgentConnections connections, IHubContext<AgentHub> hub, Limits limits) : IOutlet
{
    public async Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct)
    {
        if (agentId == null) return await direct.SendAsync(job, ct);
        FetchResult Offline() => new(job.RequestId, 0, [], [], 0, FetchError.Offline);
        if (!connections.Online.TryGetValue(agentId.Value, out var live)) return Offline();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await live.Slots.WaitAsync(ct);
        try
        {
            if (!connections.Online.TryGetValue(agentId.Value, out var current) || current != live) return Offline();
            var client = hub.Clients.Client(live.Connection);
            job = job with { Deadline = DateTime.UtcNow.AddSeconds(limits.Timeout) };
            timeout.CancelAfter(TimeSpan.FromSeconds(limits.Timeout));
            var result = await client.InvokeAsync<FetchResult>("Fetch", job, timeout.Token);
            if (!connections.Online.TryGetValue(agentId.Value, out current) || current != live
                || result.RequestId != job.RequestId || result.Body.Length > job.MaxBytes || timeout.IsCancellationRequested)
                return Offline();
            return result;
        }
        catch (OperationCanceledException)
        {
            await hub.Clients.Client(live.Connection).SendAsync("Cancel", job.RequestId, CancellationToken.None);
            return new(job.RequestId, 0, [], [], 0, FetchError.AgentTimeout);
        }
        catch (Exception ex) when (ex is HubException or IOException or InvalidOperationException) { return Offline(); }
        finally { live.Slots.Release(); }
    }
}
