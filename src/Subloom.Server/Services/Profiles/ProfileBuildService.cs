using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Subloom.Core;

namespace Subloom.Server.Services.Profiles;

internal record RenderedProfile(string Yaml, string Inputs, string? Header, int? UpdateIntervalHours);

internal sealed class ProfileBuildService(SubloomDbContext db, ILogger<LibraryProfile> log)
{
    internal async Task<RenderedProfile> Render(Guid owner, Profile p)
    {
        if (p.InfoOptions?.UpdateIntervalHours is <= 0) throw new InvalidDataException("客户端更新间隔必须为正整数小时");
        var inputs = await SnapshotIds(owner, p);
        var (document, sources) = await ResolveSources(owner, p);
        if (sources.Any(s => s.Content == "")) throw new InvalidDataException("依赖尚无有效快照，请先刷新");
        var rules = await db.OwnedRules(owner, document.RuleBindings.Select(b => b.RulesetId).ToArray()).ToArrayAsync();
        if (rules.Any(r => r.Content == "")) throw new InvalidDataException("依赖尚无有效快照，请先刷新");
        var header = p.InfoOptions?.GenerateUserInfoHeader == true
            ? SubscriptionInfo.Aggregate(sources.Where(s => s.Remote).Select(s => s.UserInfo)) : null;
        return new(ProfileBuilder.Build(document, sources, rules), inputs, header, p.InfoOptions?.UpdateIntervalHours);
    }

    internal async Task<(Profile, Source[])> ResolveSources(Guid owner, Profile p)
    {
        var ids = DependencyService.References(p);
        if ((await DependencyService.Missing(db, owner, ids)).Length > 0) throw new InvalidDataException("依赖缺失或未获授权");
        var disabled = await db.Resources.Where(r => ids.Contains(r.Id) && !r.Enabled).Select(r => r.Id).ToArrayAsync();
        var document = ExcludeResources(p, disabled);
        var sources = await db.OwnedSources(owner, document.SourceIds).ToArrayAsync();
        return (document, sources);
    }

    internal static Profile ExcludeResources(Profile p, Guid[] excluded) => p with
    {
        SourceIds = p.SourceIds.Except(excluded).ToArray(),
        RuleBindings = p.RuleBindings.Where(b => !excluded.Contains(b.RulesetId)).ToArray(),
        Collections = p.Collections.Select(c => c with
        {
            Inputs = c.Inputs.Where(i => !excluded.Contains(i.SourceId ?? Guid.Empty)
                && !(i.Kind == "source" && excluded.Contains(i.Id ?? Guid.Empty))).ToArray()
        }).ToArray()
    };

    internal async Task<string> SnapshotIds(Guid owner, Profile p)
    {
        var ids = DependencyService.References(p);
        var shared = db.Shared(owner);
        var enabled = db.Resources.Where(r => r.Enabled && ids.Contains(r.Id) &&
            (r.OwnerId == owner || shared.Contains(r.Id))).Select(r => r.Id);
        var inputs = await db.Sources.Where(s => enabled.Contains(s.Id)).Select(s => s.SnapshotId)
            .Concat(db.Rulesets.Where(s => enabled.Contains(s.Id)).Select(s => s.SnapshotId)).ToArrayAsync();
        return JsonSerializer.Serialize(inputs.Order());
    }

    internal async Task RebuildAsync(IEnumerable<Guid> ids, string trigger)
    {
        foreach (var id in ids.Distinct())
        {
            db.ChangeTracker.Clear();
            var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id);
            if (p?.PublishedRevisionId == null || !p.Pending) continue;
            var revision = (await db.Revisions.FindAsync(p.PublishedRevisionId))!;
            var document = JsonSerializer.Deserialize<Profile>(revision.Document)!;
            var started = DateTime.UtcNow;
            try
            {
                var result = await Render(p.OwnerId, document);
                StoreBuild(p, revision, result);
            }
            catch (Exception ex) when (InputDiagnostics.InputError(ex))
            {
                p.Error = InputDiagnostics.Describe(ex, id).Message;
            }
            p.Pending = false;
            p.Change++;
            db.Tasks.Add(new(Guid.NewGuid(), p.OwnerId, p.Id, trigger, "构建", started, DateTime.UtcNow, p.Error));
            try
            {
                await db.SaveChangesAsync();
                log.Log(p.Error == null ? LogLevel.Information : LogLevel.Warning,
                    "配置 {Profile} {Trigger}重建{Result}，{Elapsed}ms", id, trigger,
                    p.Error == null ? "成功" : "失败，详见任务记录", (long)(DateTime.UtcNow - started).TotalMilliseconds);
            }
            catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
        }
    }

    internal void StoreBuild(LibraryProfile p, Revision revision, RenderedProfile result)
    {
        var bytes = Encoding.UTF8.GetBytes(result.Yaml);
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, true)) gzip.Write(bytes);
        var metadata = result.Yaml + "\0" + result.Header;
        if (result.UpdateIntervalHours is int hours) metadata += "\0" + hours;
        var etag = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(metadata)));
        var build = new Build(Guid.NewGuid(), revision.Id, result.Inputs, buffer.ToArray(),
            $"\"{etag}\"", DateTime.UtcNow, result.Header, result.UpdateIntervalHours);
        p.Pending = false;
        p.Blocked = false;
        p.Error = null;
        db.Builds.Add(build);
        p.PublishedRevisionId = revision.Id;
        p.CurrentBuildId = build.Id;
    }
}
