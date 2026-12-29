using Subloom.Server.Services.Profiles;
using Subloom.Server.Background;
using Microsoft.EntityFrameworkCore;
using Cronos;
using Subloom.Contracts;

namespace Subloom.Server.Services.Resources;

internal record RemoteEditResult(List<Guid> Changed, List<Guid> Unmatched, Dictionary<Guid, Guid> Tasks);

internal sealed class RemoteResourceService(SubloomDbContext db, UpdateCoordinator coordinator)
{
    internal async Task<Guid> RefreshAsync(Guid owner, Guid id, bool source)
    {
        if (!await db.Resources.AnyAsync(r => r.Id == id && r.OwnerId == owner && r.Source == source &&
            r.Url != null && r.Enabled)) throw new EntityNotFoundException();
        return coordinator.Start(id, owner, "手动");
    }

    internal async Task<Guid[]> RefreshManyAsync(Guid owner, Guid[] ids)
    {
        var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Enabled && r.Url != null && ids.Contains(r.Id))
            .Select(r => r.Id).ToArrayAsync();
        return rows.Select(id => coordinator.Start(id, owner, "批量")).ToArray();
    }

    internal async Task<(Guid Id, Guid? RefreshTask)> ConfigureAsync(
        Guid owner, bool source, Guid? id, RemoteInput input)
    {
        if (!PublicHttp.ValidUrl(input.Url) || string.IsNullOrWhiteSpace(input.Name))
            throw new InvalidInputException("请填写名称和有效的 HTTPS 地址");
        await using var tx = await db.Database.BeginTransactionAsync();
        var r = id == null ? new ResourceState { Id = Guid.NewGuid(), OwnerId = owner, Source = source }
            : await db.Resources.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner && x.Source == source && x.Url != null);
        if (r == null) throw new EntityNotFoundException();
        if (input.AgentId != r.AgentId && input.AgentId != null &&
            !await db.Agents.AnyAsync(a => a.Enabled && a.Id == input.AgentId))
            throw new InvalidInputException("出口已禁用或不存在");
        var change = ApplyOptions(r, input, r.Enabled);
        if (r.MirrorId is Guid mirrorId)
        {
            if (source) throw new InvalidInputException("仅远程规则碎片支持镜像加速");
            var mirror = await db.Mirrors.FindAsync(mirrorId);
            if (mirror == null) throw new InvalidInputException("镜像不存在");
            mirror.Rewrite(input.Url);
        }
        if (id == null)
        {
            db.Resources.Add(r);
            if (source) db.Sources.Add(new(r.Id, owner, input.Name, input.Prefix, null));
            else db.Rulesets.Add(new(r.Id, owner, input.Name, null));
        }
        else if (source)
        {
            var row = (await db.Sources.FindAsync(id))!;
            if (row.Prefix != input.Prefix || row.Name != input.Name) await DependencyService.Invalidate(db, r.Id);
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, Prefix = input.Prefix });
        }
        else await db.Rulesets.Where(x => x.Id == id && x.Name != input.Name).ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, input.Name));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (r.Id, id != null && change.Refresh ? coordinator.StartChanged(r) : null);
    }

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
            FetchHeaders.Create(r);
        }
        r.Enabled = enabled;
        if (schedule || toggle)
        {
            r.Cron = Optional(input.Cron);
            r.Zone = input.Zone;
            try
            {
                var next = UpdateSchedule.Next(r.Cron, r.Zone);
                r.NextFetchAt = enabled ? next : null;
            }
            catch (Exception ex) when (ex is CronFormatException or TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            { throw new InvalidDataException("请检查更新计划和时区"); }
        }
        if (fetch || !enabled || r.Cron == null) r.RetryOnConnect = false;
        if (fetch || toggle) r.Change++;
        return (true, fetch && enabled);
    }

    internal async Task<RemoteEditResult> EditAsync(Guid owner, RemotePatch patch, bool requireMatch = false)
    {
        if (patch.Source && (patch.MirrorId != null || patch.Format != null))
            throw new InvalidInputException("镜像和规则格式仅适用于远程规则碎片");
        if (patch.Format is not (null or "auto" or "domain" or "classical" or "ipcidr"))
            throw new InvalidInputException("规则格式无效");
        static Guid? Selection(string? value) => string.IsNullOrEmpty(value) ? null :
            Guid.TryParse(value, out var id) ? id : throw new InvalidDataException("出口或镜像 ID 无效");
        var agentId = Selection(patch.AgentId);
        var mirrorId = Selection(patch.MirrorId);
        await using var tx = await db.Database.BeginTransactionAsync();
        var rows = await db.Resources.Where(r => r.OwnerId == owner && r.Source == patch.Source &&
            r.Url != null && patch.Ids.Contains(r.Id)).ToArrayAsync();
        if (rows.Length != patch.Ids.Distinct().Count()) throw new EntityNotFoundException();
        if (agentId != null && rows.Any(r => r.AgentId != agentId)
            && !await db.Agents.AnyAsync(a => a.Id == agentId && a.Enabled))
            throw new InvalidInputException("出口已禁用或不存在");
        var mirror = mirrorId == null ? null : await db.Mirrors.FindAsync(mirrorId);
        if (mirrorId != null && mirror == null) throw new EntityNotFoundException();
        var changed = new List<Guid>();
        var unmatched = new List<Guid>();
        var refresh = new List<ResourceState>();
        foreach (var r in rows)
        {
            var selected = patch.MirrorId == null ? r.MirrorId : mirrorId;
            if (mirror != null && mirror.TryRewrite(r.Url!) == null)
            {
                if (requireMatch) throw new InvalidInputException("地址与镜像不匹配");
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
            if (enabled != r.Enabled) await DependencyService.Invalidate(db, r.Id, !r.Enabled);
            if (change.Refresh) refresh.Add(r);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var tasks = refresh.ToDictionary(r => r.Id, coordinator.StartChanged);
        return new(changed, unmatched, tasks);
    }
}
