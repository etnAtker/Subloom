using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Server.Services.Maintenance;

namespace Subloom.Server.Background;

internal sealed class MaintenanceWorker(IServiceScopeFactory scopes, ILoggerFactory logs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var logger = logs.CreateLogger("Subloom.Server.Maintenance");
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MaintenanceService>().CleanAsync();
            }
            catch (Exception ex) { logger.LogError("定时清理失败，原因 {Reason}", ex.GetBaseException().GetType().Name); }
        }
    }

}
