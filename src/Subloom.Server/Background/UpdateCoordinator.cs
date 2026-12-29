using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Resources;

namespace Subloom.Server.Background;

internal sealed class UpdateCoordinator(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILoggerFactory logs)
{
    private readonly ILogger logger = logs.CreateLogger("Subloom.Server.Updates");
    private sealed class Job(Guid owner)
    {
        public Guid Owner { get; } = owner;
        public Guid Id { get; } = Guid.NewGuid();
        public Task Completion { get; set; } = Task.CompletedTask;
        public int? Change { get; set; }
    }
    private readonly Dictionary<Guid, Job> running = new();

    public Guid[] Running(Guid owner, Guid[] ids)
    {
        lock (running)
            return running.Values.Where(t => t.Owner == owner).Select(t => t.Id).Intersect(ids).ToArray();
    }

    public Guid StartChanged(ResourceState row) => Start(row.Id, row.OwnerId, "设置", row.Change);

    public Guid Start(Guid id, Guid owner, string trigger, int? change = null)
    {
        lock (running)
        {
            var current = running.GetValueOrDefault(id);
            // 尚未读取资源的排队任务会使用最新设置。旧请求已经发出时，等它结束再发一次。
            if (current != null && (change == null || current.Change == null || current.Change >= change))
                return current.Id;
            var job = running[id] = new Job(owner);
            job.Completion = Run(id, job, current?.Completion ?? Task.CompletedTask, trigger, lifetime.ApplicationStopping);
            return job.Id;
        }
    }

    private async Task Run(Guid id, Job job, Task previous, string trigger, CancellationToken ct)
    {
        await Task.Yield();
        var task = job.Id;
        try
        {
            await previous;
            lock (running) job.Change = -1;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
            var r = await db.Resources.FindAsync([id], ct);
            if (r is not { Enabled: true, Url: not null }) return;
            lock (running)
            {
                if (running[id] != job) return;
                job.Change = r.Change;
            }
            await scope.ServiceProvider.GetRequiredService<ResourceUpdateService>().RefreshAsync(r, task, trigger, ct);
        }
        catch (DbUpdateConcurrencyException) { logger.LogInformation("资源已变更，丢弃旧任务 {Task}", task); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError("任务 {Task} 资源 {Resource} 未能提交，原因 {Reason}", task, id, ex.GetBaseException().GetType().Name);
        }
        finally
        {
            lock (running)
                if (running[id] == job) running.Remove(id);
        }
    }
}
