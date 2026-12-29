using System.Collections.Concurrent;

namespace Subloom.Server;

public sealed record LiveAgent(string Connection, int Capacity, Action Abort)
{
    public int Latency { get; set; }
    public SemaphoreSlim Slots { get; } = new(Capacity);
}

public sealed class AgentConnections
{
    public ConcurrentDictionary<Guid, LiveAgent> Online { get; } = new();
    public void Remove(Guid id)
    {
        if (Online.TryRemove(id, out var old)) old.Abort();
    }
}
