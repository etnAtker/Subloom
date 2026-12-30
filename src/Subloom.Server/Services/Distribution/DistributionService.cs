using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Subloom.Server.Services.Profiles;

namespace Subloom.Server.Services.Distribution;

internal record DownloadResult(int Status, string? ETag = null, string? UserInfo = null, byte[]? Content = null, string? Name = null, int? UpdateIntervalHours = null);

internal sealed class DistributionService(SubloomDbContext db)
{
    internal async Task<Guid> CreateAsync(Guid owner, Guid id, TokenInput input)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var own = await db.Profiles.AnyAsync(x => x.Id == id && x.OwnerId == owner);
        if (!own && !await db.SharedProfiles(owner).AnyAsync(p => p.Id == id)) throw new EntityNotFoundException();
        var link = new Link(Guid.NewGuid(), id, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)),
            input.Note, false, own ? null : owner);
        db.Links.Add(link);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return link.Id;
    }

    internal Task<Access[]> LogsAsync(Guid owner, Guid id, int? offset, int? limit)
    {
        var links = OwnedLinks(owner);
        return db.AccessLogs.Where(a => a.TokenId == id && links.Any(x => x.Id == a.TokenId))
            .OrderByDescending(a => a.Created).ThenByDescending(x => x.Id)
            .Skip(Math.Max(0, offset ?? 0)).Take(Math.Clamp(limit ?? 100, 1, 100)).ToArrayAsync();
    }

    internal async Task<bool> RevokeAsync(Guid owner, Guid id) =>
        await OwnedLinks(owner).Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Revoked, true)) == 1;

    internal async Task<bool> PurgeAsync(Guid owner, Guid id) =>
        await OwnedLinks(owner).Where(x => x.Id == id && x.Revoked).ExecuteDeleteAsync() == 1;


    internal IQueryable<Link> OwnedLinks(Guid owner) =>
        from t in db.Links join p in db.Profiles on t.ProfileId equals p.Id where (t.UserId ?? p.OwnerId) == owner select t;

    private async Task<int> DistributionStatus(Guid owner, Build build, bool blocked)
    {
        var snapshots = JsonSerializer.Deserialize<Guid[]>(build.Inputs)!;
        var ids = await db.Snapshots.Where(s => snapshots.Contains(s.Id)).Select(s => s.ResourceId).ToArrayAsync();
        if (ids.Length != snapshots.Length || (await DependencyService.Missing(db, owner, ids)).Length > 0) return 404;
        if (blocked || await db.Resources.AnyAsync(s => ids.Contains(s.Id) && !s.Enabled)) return 503;
        return 200;
    }

    internal async Task<DownloadResult> DownloadAsync(string token, string? ip, string agent, IEnumerable<string?> etags)
    {
        var entry = await (from t in db.Links
                           join p in db.Profiles on t.ProfileId equals p.Id
                           join u in db.Users on p.OwnerId equals u.Id
                           where t.Token == token
                           select new { t.Id, t.Revoked, t.UserId, t.ProfileId, p.CurrentBuildId, p.Name, p.OwnerId, p.Blocked, u.DisabledAt }).SingleOrDefaultAsync();
        if (entry == null) return new(404);
        var allowed = !entry.Revoked && entry.DisabledAt == null;
        var missing = false;
        if (allowed && entry.UserId is Guid recipient)
        {
            var unavailable = db.MissingProfileGrants().Where(g => g.UserId == recipient).Select(g => g.ResourceId);
            var grant = await db.GrantedProfiles(recipient).Where(p => p.Id == entry.ProfileId &&
                db.Users.Any(u => u.Id == recipient && u.DisabledAt == null))
                .Select(p => new { Missing = unavailable.Contains(p.Id) }).SingleOrDefaultAsync();
            allowed = grant != null;
            missing = grant?.Missing == true;
        }
        var build = allowed && !missing && entry.CurrentBuildId != null ? await db.Builds.FindAsync(entry.CurrentBuildId) : null;
        var status = !allowed ? 404 : build == null ? 503 : await DistributionStatus(entry.OwnerId, build, entry.Blocked);
        if (status == 200 && build != null && etags.Contains(build.ETag)) status = 304;
        db.AccessLogs.Add(new Access(Guid.NewGuid(), entry.Id, DateTime.UtcNow, ip, agent, status));
        await db.SaveChangesAsync();
        if (status is not (200 or 304)) return new(status);
        if (status == 304) return new(status, build!.ETag, build.UserInfo, UpdateIntervalHours: build.UpdateIntervalHours);
        using var gzip = new GZipStream(new MemoryStream(build!.Content), CompressionMode.Decompress);
        using var content = new MemoryStream();
        await gzip.CopyToAsync(content);
        return new(status, build.ETag, build.UserInfo, content.ToArray(), entry.Name, build.UpdateIntervalHours);
    }
}
