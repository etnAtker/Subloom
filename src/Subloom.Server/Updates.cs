using System.Text;
using System.Text.Json;
using Cronos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Subloom.Core;
using YamlDotNet.Core;

namespace Subloom.Server;

public record RemoteInput(string Name, string Url, string Prefix = "", string? UserAgent = null,
    string? Headers = null, Guid? AgentId = null, string? Cron = null, string Zone = "UTC", string Format = "auto",
    Guid? MirrorId = null);

internal sealed class Updates(IServiceScopeFactory scopes, IOutlet outlet, Limits limits, ILogger<Updates> logger,
    ILogger<LibraryProfile> builds)
    : BackgroundService
{
    private sealed class Job(Guid owner)
    {
        public Guid Owner { get; } = owner;
        public Guid Id { get; } = Guid.NewGuid();
        public Task Completion { get; set; } = Task.CompletedTask;
        public int? Change { get; set; }
    }
    private readonly Dictionary<Guid, Job> running = new();
    internal static DateTime? Next(ResourceState r) => r.Enabled ? Next(r.Cron, r.Zone) : null;
    internal static DateTime? Next(string? cron, string zone) => string.IsNullOrWhiteSpace(cron) ? null :
        CronExpression.Parse(cron, cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length == 6
            ? CronFormat.IncludeSeconds : CronFormat.Standard).GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone));

    internal static Dictionary<string, string[]> Headers(ResourceState r)
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (r.Headers ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = raw.Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !PublicHttp.ValidHeader(pair[0], pair[1]))
                throw new InvalidDataException("请求头无效，请每行填写一个名称和值");
            if (r.MirrorId != null && !PublicHttp.CanForwardHeader(pair[0])) continue;
            headers[pair[0]] = [.. headers.GetValueOrDefault(pair[0]) ?? [], pair[1]];
        }
        if (!string.IsNullOrWhiteSpace(r.UserAgent)) headers["User-Agent"] = [r.UserAgent];
        else if (r.Source) headers.TryAdd("User-Agent", ["clash.meta/v1.19.36"]);
        if (r.ETag != null) headers["If-None-Match"] = [r.ETag];
        return headers;
    }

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
            job.Completion = Run(id, job, current?.Completion ?? Task.CompletedTask, trigger, stopping);
            return job.Id;
        }
    }

    private CancellationToken stopping;
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        stopping = stoppingToken;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SubloomDbContext>();
                var due = await db.Resources.Where(r => r.Enabled && r.Url != null && r.NextFetchAt <= DateTime.UtcNow)
                    .Select(r => new { r.Id, r.OwnerId }).ToArrayAsync(stoppingToken);
                foreach (var r in due) Start(r.Id, r.OwnerId, "定时");
                var pending = await db.Profiles.Where(p => p.Pending).Select(p => p.Id).ToArrayAsync(stoppingToken);
                await LibraryEndpoints.Rebuild(db, pending, "自动", builds);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("扫描任务失败，下轮重试，原因 {Reason}", ex.GetBaseException().GetType().Name);
            }
            await Task.Delay(500, stoppingToken);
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
            await Refresh(db, r, task, trigger, ct);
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

    private async Task Refresh(SubloomDbContext db, ResourceState r, Guid task, string trigger, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        string stage = "拉取";
        Snapshot? candidate = null;
        string? mirrorName = null;
        r.Error = null;
        try
        {
            var url = r.Url!;
            if (r.MirrorId is Guid mirrorId)
            {
                var mirror = await db.Mirrors.FindAsync([mirrorId], ct)
                    ?? throw new InvalidDataException("镜像不存在");
                mirrorName = mirror.Name;
                url = mirror.Rewrite(url);
            }
            // 直连在取得名额后计时，Agent 的截止时间在派发时确定。
            var request = new Fetch(task, url, Headers(r), DateTime.MaxValue,
                limits.MaxBytes, limits.Redirects);
            var result = await outlet.SendAsync(r.AgentId, request, ct);
            if (result.Describe() is { } error)
            {
                r.RetryOnConnect = trigger == "定时" && result.Failure == FetchError.Offline;
                throw new InvalidDataException(error);
            }
            var previousId = r.Source ? (await db.Sources.FindAsync(r.Id))!.SnapshotId
                : (await db.Rulesets.FindAsync(r.Id))!.SnapshotId;
            var previous = previousId == null ? null : await db.Snapshots.FindAsync(previousId);
            if (result.Status == 304 && previous != null) stage = "未变化";
            else
            {
                if (result.Status is not (>= 200 and < 300)) throw new InvalidDataException($"HTTP {result.Status}");
                stage = "解析";
                var (content, format) = Imports.Read(r.Source, new UTF8Encoding(false, true).GetString(result.Body), r.Format, out var importNotice);
                if (r.Source) YamlConfig.Parse(new(r.Id, "订阅源", "", content, true));
                r.Notice = importNotice;
                var info = r.Source ? SubscriptionInfo.Aggregate(result.Headers.GetValueOrDefault("Subscription-Userinfo") ?? []) : null;
                r.Detected = format;
                r.ETag = result.Headers.GetValueOrDefault("ETag")?.FirstOrDefault();
                if (previous?.Content != content || previous.UserInfo != info)
                {
                    candidate = new(Guid.NewGuid(), r.Id, content, DateTime.UtcNow, info);
                    stage = "快照";
                }
                else stage = "未变化";
            }
            r.LastSuccessAt = DateTime.UtcNow;
            r.RetryOnConnect = false;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            r.Error = ex switch
            {
                InvalidDataException e when stage == "拉取" => e.Message,
                InvalidDataException e when e.Message.StartsWith("第 ") || e.Message.StartsWith("格式不确定")
                    || e.Message.StartsWith("没有可用规则") || e.Message == "空规则集" => e.Message,
                YamlException e => $"YAML 第 {e.Start.Line} 行无效",
                _ => stage == "解析" ? "内容无效，已保留原快照" : "出口请求失败"
            };
        }
        r.LastCheckAt = DateTime.UtcNow;
        r.Change++;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // 拉取期间可以单独修改计划。使用提交时的计划，保留本次有效结果。
        var plan = await db.Resources.Where(x => x.Id == r.Id).Select(x => new { x.Cron, x.Zone }).SingleOrDefaultAsync(ct);
        if (plan == null) return;
        r.NextFetchAt = Next(plan.Cron, plan.Zone);
        if (plan.Cron == null) r.RetryOnConnect = false;
        if (candidate != null)
        {
            r.LastChangedAt = candidate.Created;
            candidate = await SnapshotStorage.Save(db, candidate);
            if (r.Source) db.Entry((await db.Sources.FindAsync(r.Id))!).Property(x => x.SnapshotId).CurrentValue = candidate.Id;
            else db.Entry((await db.Rulesets.FindAsync(r.Id))!).Property(x => x.SnapshotId).CurrentValue = candidate.Id;
            await LibraryEndpoints.Invalidate(db, r.Id);
        }
        var notice = r.Error == null ? r.Notice : null;
        db.Tasks.Add(new(task, r.OwnerId, r.Id, trigger, stage, started, DateTime.UtcNow, r.Error, mirrorName, notice));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var level = r.Error != null ? LogLevel.Warning :
            stage == "未变化" && trigger == "定时" ? LogLevel.Debug : LogLevel.Information;
        logger.Log(level, "任务 {Task} {Trigger}更新{Kind} {Resource}，出口 {Outlet}，镜像 {Mirror}，阶段 {Stage}，{Elapsed}ms，{Result}",
            task, trigger, r.Source ? "订阅源" : "规则碎片", r.Id, r.AgentId?.ToString() ?? "Server", mirrorName ?? "无",
            stage, (long)(r.LastCheckAt.Value - started).TotalMilliseconds, r.Error ?? notice ?? "成功");
    }
}
