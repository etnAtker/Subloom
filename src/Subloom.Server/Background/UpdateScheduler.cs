using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Background;

internal sealed class UpdateScheduler(IServiceScopeFactory scopes, UpdateCoordinator coordinator, ILoggerFactory logs)
    : BackgroundService
{
    private readonly ILogger logger = logs.CreateLogger("Subloom.Server.Updates");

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
                var pending = await db.Profiles.Where(p => p.Pending).Select(p => p.Id).ToArrayAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<ProfileBuildService>().RebuildAsync(pending, "自动");
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("扫描任务失败，下轮重试，原因 {Reason}", ex.GetBaseException().GetType().Name);
            }
            await Task.Delay(500, stoppingToken);
        }
    }
}
