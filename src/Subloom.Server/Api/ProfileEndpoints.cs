using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Subloom.Server.Api;

internal static class ProfileEndpoints
{
    internal static void MapProfiles(this RouteGroupBuilder api)
    {
        api.MapGet("/profiles", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            var items = await db.Profiles.Where(x => x.OwnerId == owner).OrderBy(x => x.Name)
                .Select(p => new
                {
                    p.Id, p.Name, p.Version, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked, p.Draft,
                    UnpublishedChanges = db.Revisions.Any(r => r.Id == p.PublishedRevisionId && r.Document != p.Draft)
                }).ToArrayAsync();
            return items.Select(p => new { p.Id, p.Name, p.Version, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked, p.UnpublishedChanges,
                document = JsonSerializer.Deserialize<Profile>(p.Draft) });
        });
        api.MapPost("/profiles", SaveDraft).WithTags("LibraryEndpoints");
        api.MapPost("/profiles/nodes", async (Profile profile, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var (document, sources) = await ProfileBuildService.ResolveSources(db, user.GetUserId(), profile with { RuleBindings = [] });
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
        });
        api.MapPost("/profiles/preview", async (Profile document, SubloomDbContext db, ClaimsPrincipal user) =>
            Results.Text((await ProfileBuildService.Render(db, user.GetUserId(), document)).Yaml));
        api.MapPost("/profiles/{id:guid}/publish", Publish).WithTags("LibraryEndpoints");
        api.MapPost("/profiles/{id:guid}/rebuild", async (Guid id, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
        {
            var owner = user.GetUserId();
            if (await db.Profiles.Where(p => p.OwnerId == owner && p.Id == id && p.PublishedRevisionId != null)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Pending, true)) == 0) return Results.NotFound();
            await ProfileBuildService.Rebuild(db, [id], "手动", log);
            return Results.NoContent();
        });
        api.MapGet("/profiles/{id:guid}/history", async (Guid id, ClaimsPrincipal user, SubloomDbContext db) =>
        {
            var owner = user.GetUserId();
            var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
            if (p == null) return Results.NotFound();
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
            return Results.Ok(rows);
        });
        api.MapPost("/profiles/{id:guid}/restore/{revision:guid}", async (Guid id, Guid revision, int version,
            SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            var p = await db.Profiles.SingleOrDefaultAsync(p => p.Id == id && p.OwnerId == owner);
            var r = await db.Revisions.SingleOrDefaultAsync(r => r.ProfileId == id && r.Id == revision);
            if (p == null || r == null) return Results.NotFound();
            var document = JsonSerializer.Deserialize<Profile>(r.Document)!;
            if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length > 0) return Results.NotFound();
            return await SaveDraft(new(id, p.Name, version, document), db, user);
        });
        api.MapDelete("/profiles/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = user.GetUserId();
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await db.Profiles.Where(p => p.Id == id && p.OwnerId == me).ExecuteDeleteAsync() == 0)
                return Results.NotFound();
            await db.Grants.Where(g => g.ResourceId == id).ExecuteDeleteAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });
    }

    private static async Task<IResult> SaveDraft(Draft input, SubloomDbContext db, ClaimsPrincipal user)
    {
        var owner = user.GetUserId();
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写配置名称");
        var p = input.Id == null ? new LibraryProfile { OwnerId = owner, Name = input.Name, Draft = "" }
            : await db.Profiles.SingleOrDefaultAsync(x => x.Id == input.Id && x.OwnerId == owner);
        if (p == null) return Results.NotFound();
        if (input.Version != p.Version) return Results.Conflict();
        var existing = input.Id == null ? [] : DependencyService.References(JsonSerializer.Deserialize<Profile>(p.Draft)!);
        var added = DependencyService.References(input.Document).Except(existing).ToArray();
        if (added.Length > 0 && (await DependencyService.Missing(db, owner, added)).Length > 0)
            return Results.BadRequest("不能新增未获授权的依赖");
        if (input.Id == null) db.Profiles.Add(p);
        p.Version++;
        p.Name = input.Name;
        p.Draft = JsonSerializer.Serialize(input.Document);
        p.Diagnostic = null;
        try { await ProfileBuildService.Render(db, owner, input.Document); }
        catch (Exception ex) when (InputDiagnostics.InputError(ex)) { p.Diagnostic = InputDiagnostics.Describe(ex, p.Id); }
        await DependencyService.Index(db, p.Id, input.Document, false);
        await db.SaveChangesAsync();
        return Results.Ok(p.Id);
    }

    private static async Task<IResult> Publish(Guid id, int version, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log)
    {
        var owner = user.GetUserId();
        var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (p == null) return Results.NotFound();
        if (version != p.Version) return Results.Conflict();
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
            return Results.BadRequest(diagnostic);
        }
        var revision = new Revision(Guid.NewGuid(), id, p.Draft, DateTime.UtcNow);
        await using var tx = await db.Database.BeginTransactionAsync();
        var latest = await ProfileBuildService.SnapshotIds(db, owner, document);
        if (latest != result.Inputs) return Results.Conflict();
        if ((await DependencyService.Missing(db, owner, DependencyService.References(document))).Length != 0) return Results.Forbid();
        foreach (var recipient in await db.Grants.Where(g => g.ResourceId == id).Select(g => g.UserId).ToListAsync())
            if ((await DependencyService.Missing(db, recipient, DependencyService.References(document))).Length > 0)
                return Results.BadRequest("共享接收者缺少依赖授权");
        await DependencyService.Index(db, p.Id, document, true);
        db.Revisions.Add(revision);
        ProfileBuildService.StoreBuild(db, p, revision, result);
        p.Diagnostic = null;
        db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, null));
        p.Version++;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        log.LogInformation("配置 {Profile} 已发布，成品 {Build}", id, p.CurrentBuildId);
        return Results.Ok(p.CurrentBuildId);
    }
}
