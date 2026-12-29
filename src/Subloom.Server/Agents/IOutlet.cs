using Subloom.Contracts;

namespace Subloom.Server;

public interface IOutlet
{
    Task<FetchResult> SendAsync(Guid? agentId, Fetch job, CancellationToken ct);
}
