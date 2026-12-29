using Microsoft.Extensions.Logging;
using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Subloom.Core;
using YamlDotNet.Core;

namespace Subloom.Server;

public record Diagnostic(string Code, string Message, Guid? ResourceId = null, string? Field = null, long? Line = null);
public record Draft(Guid? Id, string Name, int Version, Profile Document);
public record ResourceInput(string Name, string Content, string Prefix = "");
public record PreviewNode(string NodeId, Guid SourceId, string Name, string Type, bool Bound);
public record SelectionPreview(PreviewNode[] Nodes, Dictionary<Guid, string[]> Matches, Dictionary<Guid, string> Errors,
    Guid[] UnavailableSources);
public record TokenInput(string Note);

internal static partial class LibraryEndpoints
{
    private static Guid Owner(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static bool InputError(Exception e) => e is InvalidDataException or YamlException or RegexParseException or RegexMatchTimeoutException;
    private static Diagnostic Describe(Exception error, Guid? id = null) => error switch
    {
        YamlException e => new("invalid_yaml", $"YAML 第 {e.Start.Line} 行格式错误", id, "yaml", e.Start.Line),
        RegexParseException => new("invalid_regex", "正则表达式无效", id, "collections"),
        RegexMatchTimeoutException => new("regex_timeout", "正则匹配超时", id, "collections"),
        _ => new("invalid_input", error.Message, id)
    };

    public static void MapLibrary(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api").RequireAuthorization();
        api.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (Exception ex) when (InputError(ex))
            {
                Guid? id = Guid.TryParse(ctx.HttpContext.Request.RouteValues["id"]?.ToString(), out var key) ? key : null;
                return Results.BadRequest(Describe(ex, id));
            }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
        });
        MapAgents(api);
        MapMirrors(api);
        MapSharing(api);
        MapMaintenance(api);
        MapResources(api);
        api.MapGet("/sources", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var me = Owner(user);
            var own = await db.Sources.Where(s => s.OwnerId == me).Select(s => s.Id).ToListAsync();
            var rows = await db.OwnedSources(me).ToListAsync();
            return rows.Select(s => own.Contains(s.Id) || s.Content == "" ? s :
                s with { Content = YamlConfig.NodeContent(s.Content) }).ToArray();
        });
        api.MapGet("/rulesets", (SubloomDbContext db, ClaimsPrincipal user) => db.OwnedRules(Owner(user)).ToListAsync());
        api.MapPost("/sources", (ResourceInput input, SubloomDbContext db, ClaimsPrincipal user) =>
            CreateResource(input, db, Owner(user), true));
        api.MapPost("/rulesets", (ResourceInput input, SubloomDbContext db, ClaimsPrincipal user) =>
            CreateResource(input, db, Owner(user), false));
        api.MapPut("/sources/{id:guid}", (Guid id, ResourceInput input, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
            UpdateResource(id, input, db, Owner(user), true, log));
        api.MapPut("/rulesets/{id:guid}", (Guid id, ResourceInput input, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log) =>
            UpdateResource(id, input, db, Owner(user), false, log));
        api.MapGet("/profiles", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            var items = await db.Profiles.Where(x => x.OwnerId == owner).OrderBy(x => x.Name)
                .Select(p => new
                {
                    p.Id, p.Name, p.Version, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked, p.Draft,
                    UnpublishedChanges = db.Revisions.Any(r => r.Id == p.PublishedRevisionId && r.Document != p.Draft)
                }).ToArrayAsync();
            return items.Select(p => new { p.Id, p.Name, p.Version, p.CurrentBuildId, p.Error, p.Diagnostic, p.Pending, p.Blocked, p.UnpublishedChanges,
                document = JsonSerializer.Deserialize<Profile>(p.Draft) });
        });
        api.MapPost("/profiles", SaveDraft);
        api.MapPost("/profiles/nodes", async (Profile profile, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var (document, sources) = await ResolveSources(db, Owner(user), profile with { RuleBindings = [] });
            var unavailable = sources.Where(s => s.Content == "").Select(s => s.Id).ToArray();
            if (unavailable.Length > 0) document = ExcludeResources(document, unavailable);
            var selection = new NodeSelection(document, sources);
            var matches = new Dictionary<Guid, string[]>();
            var errors = new Dictionary<Guid, string>();
            foreach (var collection in document.Collections)
            {
                try { matches[collection.Id] = selection.Expand(collection.Id).Select(n => n.NodeId).ToArray(); }
                catch (Exception ex) when (InputError(ex)) { errors[collection.Id] = Describe(ex).Message; }
            }
            var nodes = selection.Nodes.Select(n => new PreviewNode(n.NodeId, n.SourceId, n.Name, n.Type,
                n.Data.Children.ContainsKey("interface-name"))).ToArray();
            return new SelectionPreview(nodes, matches, errors, unavailable);
        });
        api.MapPost("/profiles/preview", async (Profile document, SubloomDbContext db, ClaimsPrincipal user) =>
            Results.Text((await Render(db, Owner(user), document)).Yaml));
        api.MapPost("/profiles/{id:guid}/publish", Publish);
        api.MapGet("/profiles/{id:guid}/tokens", (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            OwnedLinks(db, Owner(user)).Where(t => t.ProfileId == id)
                .Select(t => new { t.Id, t.Note, t.Revoked }).ToArrayAsync());
        api.MapPost("/profiles/{id:guid}/tokens", async (Guid id, TokenInput input, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = Owner(user);
            if (!await db.Profiles.AnyAsync(x => x.Id == id && x.OwnerId == owner)) return Results.NotFound();
            var link = new Link(Guid.NewGuid(), id, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)),
                input.Note, false);
            db.Links.Add(link);
            await db.SaveChangesAsync();
            return Results.Ok(link.Id);
        });
        api.MapGet("/tokens/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var link = await OwnedLinks(db, Owner(user)).SingleOrDefaultAsync(x => x.Id == id && !x.Revoked);
            return link is null ? Results.NotFound() : Results.Text("/sub/" + link.Token);
        });
        api.MapDelete("/tokens/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            await OwnedLinks(db, Owner(user)).Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Revoked, true))
                == 1 ? Results.NoContent() : Results.NotFound());
        api.MapDelete("/tokens/{id:guid}/purge", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            await OwnedLinks(db, Owner(user)).Where(x => x.Id == id && x.Revoked).ExecuteDeleteAsync()
                == 1 ? Results.NoContent() : Results.NotFound());
        api.MapGet("/tokens/{id:guid}/logs", (int? offset, int? limit, Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var links = OwnedLinks(db, Owner(user));
            return db.AccessLogs.Where(a => a.TokenId == id && links.Any(x => x.Id == a.TokenId))
                .OrderByDescending(a => a.Created).ThenByDescending(x => x.Id)
                .Skip(Math.Max(0, offset ?? 0)).Take(Math.Clamp(limit ?? 100, 1, 100)).ToArrayAsync();
        });
        routes.MapGet("/sub/{token}", Download);
    }

    private static IQueryable<Link> OwnedLinks(SubloomDbContext db, Guid owner) =>
        from t in db.Links join p in db.Profiles on t.ProfileId equals p.Id where p.OwnerId == owner select t;

    private static async Task<IResult> CreateResource(ResourceInput input, SubloomDbContext db, Guid owner, bool source)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写名称");
        var id = Guid.NewGuid();
        var snapshot = await SnapshotStorage.Save(db, new(Guid.NewGuid(), id, input.Content, DateTime.UtcNow));
        if (source)
        {
            YamlConfig.Parse(new Source(id, input.Name, input.Prefix, input.Content));
            db.Sources.Add(new(id, owner, input.Name, input.Prefix, snapshot.Id));
        }
        else
        {
            ProfileBuilder.Rules(new Ruleset(id, input.Name, input.Content), "DIRECT");
            db.Rulesets.Add(new(id, owner, input.Name, snapshot.Id));
        }
        db.Resources.Add(new() { Id = id, OwnerId = owner, Source = source, LastChangedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return Results.Ok(id);
    }

    private static async Task<IResult> UpdateResource(Guid id, ResourceInput input, SubloomDbContext db, Guid owner, bool source, ILogger<LibraryProfile> log)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写名称");
        if (source) YamlConfig.Parse(new Source(id, input.Name, input.Prefix, input.Content));
        else ProfileBuilder.Rules(new Ruleset(id, input.Name, input.Content), "DIRECT");

        await using var tx = await db.Database.BeginTransactionAsync();
        var state = await db.Resources.SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == owner);
        if (state == null || state.Url != null || state.Source != source) return Results.NotFound();
        var snapshot = await SnapshotStorage.Save(db, new(Guid.NewGuid(), id, input.Content, DateTime.UtcNow));
        state.LastChangedAt = DateTime.UtcNow;
        state.Change++;
        if (source)
        {
            var row = await db.Sources.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) return Results.NotFound();
            if (row.Prefix == input.Prefix && row.Name == input.Name &&
                (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return Results.NoContent();
            db.Entry(row).CurrentValues.SetValues(row with
                { Name = input.Name, Prefix = input.Prefix, SnapshotId = snapshot.Id });
        }
        else
        {
            var row = await db.Rulesets.SingleOrDefaultAsync(x => x.OwnerId == owner && x.Id == id);
            if (row == null) return Results.NotFound();
            if (row.Name == input.Name && (await db.Snapshots.FindAsync(row.SnapshotId))!.Content == input.Content)
                return Results.NoContent();
            db.Entry(row).CurrentValues.SetValues(row with { Name = input.Name, SnapshotId = snapshot.Id });
        }
        await db.SaveChangesAsync();
        var affected = await Invalidate(db, id);
        await tx.CommitAsync();
        await Rebuild(db, affected, "本地修改", log);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveDraft(Draft input, SubloomDbContext db, ClaimsPrincipal user)
    {
        var owner = Owner(user);
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写配置名称");
        var p = input.Id == null ? new LibraryProfile { OwnerId = owner, Name = input.Name, Draft = "" }
            : await db.Profiles.SingleOrDefaultAsync(x => x.Id == input.Id && x.OwnerId == owner);
        if (p == null) return Results.NotFound();
        if (input.Version != p.Version) return Results.Conflict();
        var existing = input.Id == null ? [] : References(JsonSerializer.Deserialize<Profile>(p.Draft)!);
        var added = References(input.Document).Except(existing).ToArray();
        if (added.Length > 0 && (await Missing(db, owner, added)).Length > 0)
            return Results.BadRequest("不能新增未获授权的依赖");
        if (input.Id == null) db.Profiles.Add(p);
        p.Version++;
        p.Name = input.Name;
        p.Draft = JsonSerializer.Serialize(input.Document);
        p.Diagnostic = null;
        try { await Render(db, owner, input.Document); }
        catch (Exception ex) when (InputError(ex)) { p.Diagnostic = Describe(ex, p.Id); }
        await Index(db, p.Id, input.Document, false);
        await db.SaveChangesAsync();
        return Results.Ok(p.Id);
    }

    private static async Task<IResult> Publish(Guid id, int version, SubloomDbContext db, ClaimsPrincipal user, ILogger<LibraryProfile> log)
    {
        var owner = Owner(user);
        var p = await db.Profiles.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == owner);
        if (p == null) return Results.NotFound();
        if (version != p.Version) return Results.Conflict();
        var document = JsonSerializer.Deserialize<Profile>(p.Draft)!;
        var started = DateTime.UtcNow;
        (string Yaml, string Inputs, string? Header) result;
        try { result = await Render(db, owner, document); }
        catch (Exception ex) when (InputError(ex))
        {
            var diagnostic = Describe(ex, id);
            db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, diagnostic.Message));
            await db.SaveChangesAsync();
            log.LogWarning("配置 {Profile} 发布失败，原因 {Code}，行 {Line}", id, diagnostic.Code, diagnostic.Line);
            return Results.BadRequest(diagnostic);
        }
        var revision = new Revision(Guid.NewGuid(), id, p.Draft, DateTime.UtcNow);
        await using var tx = await db.Database.BeginTransactionAsync();
        var latest = await SnapshotIds(db, owner, document);
        if (latest != result.Inputs) return Results.Conflict();
        if ((await Missing(db, owner, References(document))).Length != 0) return Results.Forbid();
        foreach (var recipient in await db.Grants.Where(g => g.ResourceId == id).Select(g => g.UserId).ToListAsync())
            if ((await Missing(db, recipient, References(document))).Length > 0)
                return Results.BadRequest("共享接收者缺少依赖授权");
        await Index(db, p.Id, document, true);
        db.Revisions.Add(revision);
        StoreBuild(db, p, revision, result);
        p.Diagnostic = null;
        db.Tasks.Add(new(Guid.NewGuid(), owner, id, "发布", "构建", started, DateTime.UtcNow, null));
        p.Version++;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        log.LogInformation("配置 {Profile} 已发布，成品 {Build}", id, p.CurrentBuildId);
        return Results.Ok(p.CurrentBuildId);
    }

    private static void StoreBuild(SubloomDbContext db, LibraryProfile p, Revision revision, (string Yaml, string Inputs, string? Header) result)
    {
        var bytes = Encoding.UTF8.GetBytes(result.Yaml);
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, true)) gzip.Write(bytes);
        var build = new Build(Guid.NewGuid(), revision.Id, result.Inputs, buffer.ToArray(),
            "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result.Yaml + "\0" + result.Header))) + "\"", DateTime.UtcNow, result.Header);
        p.Pending = false;
        p.Blocked = false;
        p.Error = null;
        db.Builds.Add(build);
        p.PublishedRevisionId = revision.Id;
        p.CurrentBuildId = build.Id;
    }

    private static async Task<IResult> Download(string token, SubloomDbContext db, HttpContext ctx)
    {
        var entry = await (from t in db.Links
                           join p in db.Profiles on t.ProfileId equals p.Id
                           join u in db.Users on p.OwnerId equals u.Id
                           where t.Token == token
                           select new { t.Id, t.Revoked, p.CurrentBuildId, p.Name, p.OwnerId, p.Blocked, u.DisabledAt }).SingleOrDefaultAsync();
        ctx.Response.Headers.CacheControl = "private, no-cache";
        if (entry == null) return Results.NotFound();
        var allowed = !entry.Revoked && entry.DisabledAt == null;
        var build = allowed && entry.CurrentBuildId != null ? await db.Builds.FindAsync(entry.CurrentBuildId) : null;
        int status = !allowed ? 404 : build == null ? 503 :
            await DistributionStatus(db, entry.OwnerId, build, entry.Blocked);
        if (status == 200 && build != null)
        {
            ctx.Response.Headers.ETag = build.ETag;
            if (build.UserInfo != null) ctx.Response.Headers["Subscription-Userinfo"] = build.UserInfo;
            if (ctx.Request.Headers.IfNoneMatch.Contains(build.ETag)) status = 304;
        }
        db.AccessLogs.Add(new Access(Guid.NewGuid(), entry.Id, DateTime.UtcNow,
            ctx.Connection.RemoteIpAddress?.ToString(), ctx.Request.Headers.UserAgent.ToString(), status));
        await db.SaveChangesAsync();
        if (status != 200) return Results.StatusCode(status);
        using var gzip = new GZipStream(new MemoryStream(build!.Content), CompressionMode.Decompress);
        using var content = new MemoryStream();
        await gzip.CopyToAsync(content);
        return Results.File(content.ToArray(), "application/yaml; charset=utf-8",
            Regex.Replace(entry.Name, @"[^\p{L}\p{N}._-]", "_") + ".yaml");
    }
}
