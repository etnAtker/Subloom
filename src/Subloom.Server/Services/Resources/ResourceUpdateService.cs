using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Subloom.Core;
using Subloom.Server.Services.Profiles;
using Subloom.Transport;
using YamlDotNet.Core;

namespace Subloom.Server.Services.Resources;

internal sealed class ResourceUpdateService(SubloomDbContext db, IOutlet outlet, AgentConnections connections,
    Limits limits, ILoggerFactory logs)
{
    private readonly ILogger logger = logs.CreateLogger("Subloom.Server.Updates");

    internal async Task RefreshAsync(ResourceState r, Guid task, string trigger, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        string stage = "拉取";
        Snapshot? candidate = null;
        string? mirrorName = null;
        var connection = r.AgentId is Guid id ? connections.Online.GetValueOrDefault(id) : null;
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
            var request = new Fetch(task, url, FetchHeaders.Create(r), DateTime.MaxValue,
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
        r.NextFetchAt = UpdateSchedule.Next(plan.Cron, plan.Zone);
        if (plan.Cron == null) r.RetryOnConnect = false;
        // 新连接可能已在离线结果入库前完成补拉扫描。
        if (r.RetryOnConnect && r.AgentId is Guid agent && connections.Online.TryGetValue(agent, out var live)
            && live != connection)
        {
            r.NextFetchAt = DateTime.UtcNow;
            r.RetryOnConnect = false;
        }
        if (candidate != null)
        {
            r.LastChangedAt = candidate.Created;
            candidate = await SnapshotStorage.Save(db, candidate);
            if (r.Source) db.Entry((await db.Sources.FindAsync(r.Id))!).Property(x => x.SnapshotId).CurrentValue = candidate.Id;
            else db.Entry((await db.Rulesets.FindAsync(r.Id))!).Property(x => x.SnapshotId).CurrentValue = candidate.Id;
            await DependencyService.Invalidate(db, r.Id);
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
