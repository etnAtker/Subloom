using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Background;

internal sealed class UpdateScheduler(IServiceScopeFactory scopes, UpdateCoordinator coordinator, ILoggerFactory logs)
    : BackgroundService
{
    private readonly ILogger logger = logs.CreateLogger("Subloom.Server.Updates");

    private readonly RebuildDebounce debounce = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
                var due = await db.Resources.Where(r => r.Enabled && r.Url != null && r.NextFetchAt <= DateTime.UtcNow)
                    .Select(r => new { r.Id, r.OwnerId }).ToArrayAsync(stoppingToken);
                foreach (var r in due) coordinator.Start(r.Id, r.OwnerId, "定时");
                var pending = await db.Profiles.Where(p => p.Pending).Select(p => new { p.Id, p.Change })
                    .ToDictionaryAsync(p => p.Id, p => p.Change, stoppingToken);
                var ready = debounce.Ready(pending, Environment.TickCount64);
                await scope.ServiceProvider.GetRequiredService<ProfileBuildService>().RebuildAsync(ready, "自动");
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("扫描任务失败，下轮重试，原因 {Reason}", ex.GetBaseException().GetType().Name);
            }
            await Task.Delay(500, stoppingToken);
        }
    }
}

internal sealed class RebuildDebounce
{
    private readonly Dictionary<Guid, (int Change, long Since)> waiting = new();

    internal List<Guid> Ready(Dictionary<Guid, int> pending, long now)
    {
        foreach (var id in waiting.Keys.Where(id => !pending.ContainsKey(id))) waiting.Remove(id);
        var ready = new List<Guid>();
        foreach (var (id, change) in pending)
        {
            if (!waiting.TryGetValue(id, out var last) || last.Change != change)
                waiting[id] = (change, now);
            else if (now - last.Since >= 5000)
                ready.Add(id);
        }
        return ready;
    }
}
