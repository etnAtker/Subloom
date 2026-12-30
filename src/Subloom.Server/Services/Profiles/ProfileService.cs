using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Subloom.Core;
using Subloom.Server.Services.Sharing;

namespace Subloom.Server.Services.Profiles;

internal sealed class ProfileService(SubloomDbContext db, ProfileBuildService builder, SharingService sharing, GrantCleanup cleanup, ILogger<LibraryProfile> log)
{
    internal Task<ProfileSummary[]> ListAsync(Guid owner) => db.ListProfilesAsync(owner);

    internal async Task<SelectionPreview> PreviewNodesAsync(Guid owner, Profile profile)
    {
        var (document, sources) = await builder.ResolveSources(owner, profile with { RuleBindings = [] });
        var unavailable = sources.Where(s => s.Content == "").Select(s => s.Id).ToArray();
        if (unavailable.Length > 0) document = ProfileBuildService.ExcludeResources(document, unavailable);
        var selection = new NodeSelection(document, sources);
        var matches = new Dictionary<Guid, string[]>();
        var errors = new Dictionary<Guid, string>();
        foreach (var collection in document.Collections)
        {
            try { matches[collection.Id] = selection.Expand(collection.Id).Select(n => n.NodeId).ToArray(); }
            catch (Exception ex) when (InputDiagnostics.InputError(ex)) { errors[collection.Id] = InputDiagnostics.Describe(ex).Message; }
        }
        var nodes = selection.Nodes.Select(n => new PreviewNode(n.NodeId, n.SourceId, n.Name, n.Type,
            n.Data.Children.ContainsKey("interface-name"))).ToArray();
        return new SelectionPreview(nodes, matches, errors, unavailable);
    }

    internal async Task RebuildAsync(Guid owner, Guid id)
    {
        if (await db.Profiles.Where(p => p.OwnerId == owner && p.Id == id && p.PublishedRevisionId != null)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Pending, true)) == 0) throw new EntityNotFoundException();
        await builder.RebuildAsync([id], "手动");
    }

    internal async Task<List<object>> HistoryAsync(Guid owner, Guid id, int? offset = null, int? limit = null)
    {
        var p = await db.Profiles.Where(p => p.Id == id && p.OwnerId == owner)
            .Select(p => new { p.PublishedRevisionId }).SingleOrDefaultAsync() ?? throw new EntityNotFoundException();
        var visible = (await db.VisibleResources(owner)
            .Select(r => r.Id).ToArrayAsync()).ToHashSet();
        var skip = Math.Max(0, offset ?? 0);
        var page = new List<(Guid Id, DateTime Created)>();
        // 授权过滤后再分页，避免已撤销的依赖造成空页。
        await foreach (var r in db.Revisions.Where(r => r.ProfileId == id).OrderByDescending(r => r.Created)
            .ThenByDescending(r => r.Id).Select(r => new { r.Id, r.Created, r.Document }).AsAsyncEnumerable())
        {
            if (!DependencyService.References(JsonSerializer.Deserialize<Profile>(r.Document)!).All(visible.Contains)) continue;
            if (skip-- > 0) continue;
            page.Add((r.Id, r.Created));
            if (limit.HasValue && page.Count >= Math.Max(1, limit.Value)) break;
        }
        var ids = page.Select(r => r.Id).ToArray();
        var builds = (await db.Builds.Where(b => ids.Contains(b.RevisionId)).OrderByDescending(b => b.Created)
            .Select(b => new { b.RevisionId, b.Id, b.Created, b.Inputs }).ToArrayAsync()).ToLookup(b => b.RevisionId);
        return page.Select(r => (object)new
        {
            r.Id, r.Created, current = p.PublishedRevisionId == r.Id,
            builds = builds[r.Id].Select(b => new { b.Id, b.Created, b.Inputs })
        }).ToList();
    }

    internal async Task<Guid> RestoreAsync(Guid owner, Guid id, Guid revision, int version)
    {
        var p = await db.Profiles.SingleOrDefaultAsync(p => p.Id == id && p.OwnerId == owner);
        var r = await db.Revisions.SingleOrDefaultAsync(r => r.ProfileId == id && r.Id == revision);
        if (p == null || r == null) throw new EntityNotFoundException();
        var document = JsonSerializer.Deserialize<Profile>(r.Document)!;
        if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length > 0) throw new EntityNotFoundException();
        return await SaveDraftAsync(owner, new(id, p.Name, version, document));
    }

    internal async Task DeleteAsync(Guid owner, Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.Profiles.Where(p => p.Id == id && p.OwnerId == owner).ExecuteDeleteAsync() == 0)
            throw new EntityNotFoundException();
        await db.Grants.Where(g => g.ResourceId == id).ExecuteDeleteAsync();
        await cleanup.ReconcileAsync();
        await tx.CommitAsync();
    }

    internal async Task<Guid> SaveDraftAsync(Guid owner, Draft input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写配置名称");
        var p = input.Id == null ? new LibraryProfile { OwnerId = owner, Name = input.Name, Draft = "" }
            : await db.Profiles.SingleOrDefaultAsync(x => x.Id == input.Id && x.OwnerId == owner);
        if (p == null) throw new EntityNotFoundException();
        if (input.Version != p.Version) throw new WriteConflictException();
        await using var tx = await db.Database.BeginTransactionAsync();
        if ((await DependencyService.Missing(db, owner, DependencyService.References(input.Document))).Length > 0)
            throw new InvalidInputException("不能引用未获授权的依赖");
        if (input.Id == null) db.Profiles.Add(p);
        p.Version++;
        p.Name = input.Name;
        p.Draft = JsonSerializer.Serialize(input.Document);
        p.Diagnostic = null;
        try { await builder.Render(owner, input.Document); }
        catch (Exception ex) when (InputDiagnostics.InputError(ex)) { p.Diagnostic = InputDiagnostics.Describe(ex, p.Id); }
        await DependencyService.Index(db, p.Id, input.Document, false);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return p.Id;
    }

    internal async Task<(Guid? BuildId, Diagnostic? Error)> PublishAsync(Guid owner, Guid id, int version, PublishSharing? approval = null)
    {
        var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (p == null) throw new EntityNotFoundException();
        if (version != p.Version) throw new WriteConflictException();
        var document = JsonSerializer.Deserialize<Profile>(p.Draft)!;
        var started = DateTime.UtcNow;
        RenderedProfile result;
        try { result = await builder.Render(owner, document); }
        catch (Exception ex) when (InputDiagnostics.InputError(ex))
        {
            var diagnostic = InputDiagnostics.Describe(ex, id);
            db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, diagnostic.Message));
            await db.SaveChangesAsync();
            log.LogWarning("配置 {Profile} 发布失败，原因 {Code}，行 {Line}", id, diagnostic.Code, diagnostic.Line);
            return (null, diagnostic);
        }
        var revision = new Revision(Guid.NewGuid(), id, p.Draft, DateTime.UtcNow);
        await using var tx = await db.Database.BeginTransactionAsync();
        var latest = await builder.SnapshotIds(owner, document);
        if (latest != result.Inputs) throw new WriteConflictException();
        if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length != 0) throw new AccessDeniedException();
        await sharing.ConfirmPublicationAsync(owner, id, approval);
        await DependencyService.Index(db, p.Id, document, true);
        db.Revisions.Add(revision);
        builder.StoreBuild(p, revision, result);
        p.Diagnostic = null;
        db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, null));
        p.Version++;
        await db.SaveChangesAsync();
        await cleanup.ReconcileAsync();
        await tx.CommitAsync();
        // 双向共享的依赖可能在连锁撤权中失效，清理结果必须保留。
        if (p.CurrentBuildId == null)
        {
            log.LogWarning("配置 {Profile} 在共享依赖清理后已取消发布", id);
            return (null, new Diagnostic("sharing_unpublished",
                "共享依赖变更后无法重新发布，已清理失效引用并取消发布。" + p.Error, id));
        }
        log.LogInformation("配置 {Profile} 已发布，成品 {Build}", id, p.CurrentBuildId);
        return (p.CurrentBuildId, null);
    }

    internal async Task<string> PreviewAsync(Guid owner, Profile document) =>
        (await builder.Render(owner, document)).Yaml;
}
