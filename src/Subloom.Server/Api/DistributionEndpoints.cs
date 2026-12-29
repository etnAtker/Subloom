using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace Subloom.Server.Api;

internal static class DistributionEndpoints
{
    internal static void MapDistribution(this RouteGroupBuilder api, IEndpointRouteBuilder routes)
    {
        api.MapGet("/profiles/{id:guid}/tokens", (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            OwnedLinks(db, user.GetUserId()).Where(t => t.ProfileId == id)
                .Select(t => new { t.Id, t.Note, t.Revoked }).ToArrayAsync());
        api.MapPost("/profiles/{id:guid}/tokens", async (Guid id, TokenInput input, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var owner = user.GetUserId();
            if (!await db.Profiles.AnyAsync(x => x.Id == id && x.OwnerId == owner)) return Results.NotFound();
            var link = new Link(Guid.NewGuid(), id, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)),
                input.Note, false);
            db.Links.Add(link);
            await db.SaveChangesAsync();
            return Results.Ok(link.Id);
        });
        api.MapGet("/tokens/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var link = await OwnedLinks(db, user.GetUserId()).SingleOrDefaultAsync(x => x.Id == id && !x.Revoked);
            return link is null ? Results.NotFound() : Results.Text("/sub/" + link.Token);
        });
        api.MapDelete("/tokens/{id:guid}", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            await OwnedLinks(db, user.GetUserId()).Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Revoked, true))
                == 1 ? Results.NoContent() : Results.NotFound());
        api.MapDelete("/tokens/{id:guid}/purge", async (Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
            await OwnedLinks(db, user.GetUserId()).Where(x => x.Id == id && x.Revoked).ExecuteDeleteAsync()
                == 1 ? Results.NoContent() : Results.NotFound());
        api.MapGet("/tokens/{id:guid}/logs", (int? offset, int? limit, Guid id, SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var links = OwnedLinks(db, user.GetUserId());
            return db.AccessLogs.Where(a => a.TokenId == id && links.Any(x => x.Id == a.TokenId))
                .OrderByDescending(a => a.Created).ThenByDescending(x => x.Id)
                .Skip(Math.Max(0, offset ?? 0)).Take(Math.Clamp(limit ?? 100, 1, 100)).ToArrayAsync();
        });
        routes.MapGet("/sub/{token}", Download).WithTags("LibraryEndpoints");
    }

    private static IQueryable<Link> OwnedLinks(SubloomDbContext db, Guid owner) =>
        from t in db.Links join p in db.Profiles on t.ProfileId equals p.Id where p.OwnerId == owner select t;

    private static async Task<int> DistributionStatus(SubloomDbContext db, Guid owner, Build build, bool blocked)
    {
        var snapshots = JsonSerializer.Deserialize<Guid[]>(build.Inputs)!;
        var ids = await db.Snapshots.Where(s => snapshots.Contains(s.Id)).Select(s => s.ResourceId).ToArrayAsync();
        if (ids.Length != snapshots.Length || (await DependencyService.Missing(db, owner, ids)).Length > 0) return 404;
        if (blocked || await db.Resources.AnyAsync(s => ids.Contains(s.Id) && !s.Enabled)) return 503;
        return 200;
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
