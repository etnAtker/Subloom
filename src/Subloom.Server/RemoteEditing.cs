using Cronos;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

// 批量编辑只提交勾选的字段。省略时保留原值，空字符串表示清除。
public record RemotePatch(Guid[] Ids, bool Source, string? AgentId = null, string? MirrorId = null,
    string? Format = null, string? Cron = null, string? Zone = null, string? UserAgent = null, bool? Enabled = null);

internal static partial class LibraryEndpoints
{
    private static (bool Changed, bool Refresh) ApplyOptions(ResourceState r, RemoteInput input, bool enabled)
    {
        static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
        var fetch = r.Url != input.Url || r.AgentId != input.AgentId || r.MirrorId != input.MirrorId
            || r.Format != input.Format || Optional(r.UserAgent) != Optional(input.UserAgent)
            || Optional(r.Headers) != Optional(input.Headers);
        var schedule = Optional(r.Cron) != Optional(input.Cron) || r.Zone != input.Zone;
        var toggle = r.Enabled != enabled;
        if (!fetch && !schedule && !toggle) return (false, false);

        if (fetch)
        {
            r.Url = input.Url;
            r.AgentId = input.AgentId;
            r.MirrorId = input.MirrorId;
            r.Format = input.Format;
            r.UserAgent = Optional(input.UserAgent);
            r.Headers = Optional(input.Headers);
            r.ETag = null;
            Updates.Headers(r);
        }
        r.Enabled = enabled;
        if (schedule || toggle)
        {
            r.Cron = Optional(input.Cron);
            r.Zone = input.Zone;
            try
            {
                var next = Updates.Next(r.Cron, r.Zone);
                r.NextFetchAt = enabled ? next : null;
            }
            catch (Exception ex) when (ex is CronFormatException or TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            { throw new InvalidDataException("请检查更新计划和时区"); }
        }
        if (fetch || !enabled || r.Cron == null) r.RetryOnConnect = false;
        if (fetch || toggle) r.Change++;
        return (true, fetch && enabled);
    }

    private static async Task<IResult> EditRemote(SubloomDbContext db, Guid owner, RemotePatch patch, Updates updates,
        bool requireMatch = false)
    {
        if (patch.Source && (patch.MirrorId != null || patch.Format != null))
            return Results.BadRequest("镜像和规则格式仅适用于远程规则碎片");
        if (patch.Format is not (null or "auto" or "domain" or "classical" or "ipcidr"))
            return Results.BadRequest("规则格式无效");
        static Guid? Selection(string? value) => string.IsNullOrEmpty(value) ? null :
            Guid.TryParse(value, out var id) ? id : throw new InvalidDataException("出口或镜像 ID 无效");
        var agentId = Selection(patch.AgentId);
        var mirrorId = Selection(patch.MirrorId);
        await using var tx = await db.Database.BeginTransactionAsync();
        var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Source == patch.Source &&
            r.Url != null && patch.Ids.Contains(r.Id)).ToArrayAsync();
        if (rows.Length != patch.Ids.Distinct().Count()) return Results.NotFound();
        if (agentId != null && rows.Any(r => r.AgentId != agentId)
            && !await db.Agents.AnyAsync(a => a.Id == agentId && a.Enabled))
            return Results.BadRequest("出口已禁用或不存在");
        var mirror = mirrorId == null ? null : await db.Mirrors.FindAsync(mirrorId);
        if (mirrorId != null && mirror == null) return Results.NotFound();
        var changed = new List<Guid>();
        var unmatched = new List<Guid>();
        var refresh = new List<ResourceState>();
        foreach (var r in rows)
        {
            var selected = patch.MirrorId == null ? r.MirrorId : mirrorId;
            if (mirror != null && mirror.TryRewrite(r.Url!) == null)
            {
                if (requireMatch) return Results.BadRequest("地址与镜像不匹配");
                unmatched.Add(r.Id);
                selected = r.MirrorId;
            }
            var input = new RemoteInput("", r.Url!, UserAgent: patch.UserAgent ?? r.UserAgent, Headers: r.Headers,
                AgentId: patch.AgentId == null ? r.AgentId : agentId, Cron: patch.Cron ?? r.Cron,
                Zone: patch.Zone ?? r.Zone, Format: patch.Format ?? r.Format, MirrorId: selected);
            var enabled = r.Enabled;
            var change = ApplyOptions(r, input, patch.Enabled ?? enabled);
            if (!change.Changed) continue;
            changed.Add(r.Id);
            if (enabled != r.Enabled) await Invalidate(db, r.Id, !r.Enabled);
            if (change.Refresh) refresh.Add(r);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var tasks = refresh.ToDictionary(r => r.Id, updates.StartChanged);
        return requireMatch ? Results.NoContent() : Results.Ok(new { changed, unmatched, tasks });
    }
}
