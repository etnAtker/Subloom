using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Subloom.Server.Services.Profiles;

internal sealed class ProfileService(SubloomDbContext db, ILogger<LibraryProfile> log)
{
    internal Task<ProfileSummary[]> ListAsync(Guid owner) => db.ListProfilesAsync(owner);

    internal async Task<SelectionPreview> PreviewNodesAsync(Guid owner, Profile profile)
    {
        var (document, sources) = await ProfileBuildService.ResolveSources(db, owner, profile with { RuleBindings = [] });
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
        await ProfileBuildService.Rebuild(db, [id], "手动", log);
    }

    internal async Task<List<object>> HistoryAsync(Guid owner, Guid id)
    {
        var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (p == null) throw new EntityNotFoundException();
        var revisions = await db.Revisions.Where(r => r.ProfileId == id).OrderByDescending(r => r.Created).ToListAsync();
        var rows = new List<object>();
        foreach (var r in revisions)
        {
            var document = JsonSerializer.Deserialize<Profile>(r.Document)!;
            if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length > 0) continue;
            var builds = await db.Builds.Where(b => b.RevisionId == r.Id).OrderByDescending(b => b.Created)
                .Select(b => new { b.Id, b.Created, b.Inputs }).ToArrayAsync();
            rows.Add(new { r.Id, r.Created, current = p.PublishedRevisionId == r.Id, builds });
        }
        return rows;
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
        await tx.CommitAsync();
    }

    internal async Task<Guid> SaveDraftAsync(Guid owner, Draft input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写配置名称");
        var p = input.Id == null ? new LibraryProfile { OwnerId = owner, Name = input.Name, Draft = "" }
            : await db.Profiles.SingleOrDefaultAsync(x => x.Id == input.Id && x.OwnerId == owner);
        if (p == null) throw new EntityNotFoundException();
        if (input.Version != p.Version) throw new WriteConflictException();
        var existing = input.Id == null ? [] : DependencyService.References(JsonSerializer.Deserialize<Profile>(p.Draft)!);
        var added = DependencyService.References(input.Document).Except(existing).ToArray();
        if (added.Length > 0 && (await DependencyService.Missing(db, owner, added)).Length > 0)
            throw new InvalidInputException("不能新增未获授权的依赖");
        if (input.Id == null) db.Profiles.Add(p);
        p.Version++;
        p.Name = input.Name;
        p.Draft = JsonSerializer.Serialize(input.Document);
        p.Diagnostic = null;
        try { await ProfileBuildService.Render(db, owner, input.Document); }
        catch (Exception ex) when (InputDiagnostics.InputError(ex)) { p.Diagnostic = InputDiagnostics.Describe(ex, p.Id); }
        await DependencyService.Index(db, p.Id, input.Document, false);
        await db.SaveChangesAsync();
        return p.Id;
    }

    internal async Task<(Guid? BuildId, Diagnostic? Error)> PublishAsync(Guid owner, Guid id, int version)
    {
        var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (p == null) throw new EntityNotFoundException();
        if (version != p.Version) throw new WriteConflictException();
        var document = JsonSerializer.Deserialize<Profile>(p.Draft)!;
        var started = DateTime.UtcNow;
        (string Yaml, string Inputs, string? Header) result;
        try { result = await ProfileBuildService.Render(db, owner, document); }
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
        var latest = await ProfileBuildService.SnapshotIds(db, owner, document);
        if (latest != result.Inputs) throw new WriteConflictException();
        if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length != 0) throw new AccessDeniedException();
        foreach (var recipient in await db.Grants.Where(g => g.ResourceId == id).Select(g => g.UserId).ToListAsync())
            if ((await DependencyService.Missing(db, recipient, DependencyService.References(document))).Length > 0)
                throw new InvalidInputException("共享接收者缺少依赖授权");
        await DependencyService.Index(db, p.Id, document, true);
        db.Revisions.Add(revision);
        ProfileBuildService.StoreBuild(db, p, revision, result);
        p.Diagnostic = null;
        db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, null));
        p.Version++;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        log.LogInformation("配置 {Profile} 已发布，成品 {Build}", id, p.CurrentBuildId);
        return (p.CurrentBuildId, null);
    }

    internal async Task<string> PreviewAsync(Guid owner, Profile document) =>
        (await ProfileBuildService.Render(db, owner, document)).Yaml;
}
