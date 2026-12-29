using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Subloom.Contracts;

namespace Subloom.Server;

public record MirrorInput(string Name, string Original, string Replacement);
public record MirrorSelection(Guid[] Ids, Guid? MirrorId);
public record Mirror(Guid Id, string Name, string Original, string Replacement)
{
    internal static bool Usable(string url)
    {
        if (!PublicHttp.ValidUrl(url)) return false;
        var uri = new Uri(url);
        return uri.UserInfo.Length == 0 && !QueryHelpers.ParseQuery(uri.Query).Keys.Any(k =>
            k.ToLowerInvariant() is "token" or "access_token" or "auth" or "authorization" or "key" or "api_key"
                or "apikey" or "password" or "signature" or "sig" or "x-amz-signature");
    }

    // 仅填写协议时可将多个站点的完整地址放到同一个镜像前缀后。
    internal bool Universal => Original == "https://";

    internal bool Matches(string url) =>
        url.StartsWith(Original, StringComparison.Ordinal) && Usable(url) &&
        (Universal || new Uri(url).Authority == new Uri(Original).Authority);

    internal string? TryRewrite(string url)
    {
        if (!Matches(url)) return null;
        var target = Replacement + url[Original.Length..];
        return Usable(target) && new Uri(target).Authority == new Uri(Replacement).Authority ? target : null;
    }

    internal string Rewrite(string url) => TryRewrite(url) ??
        throw new InvalidDataException("上游地址与镜像不匹配、包含认证信息或替换后无效");
}

internal static partial class LibraryEndpoints
{
    private static void MapMirrors(RouteGroupBuilder api)
    {
        api.MapGet("/mirrors", async (Accounts db, ClaimsPrincipal user) =>
        {
            var admin = user.IsInRole("admin");
            return await db.Mirrors.OrderBy(m => m.Name).Select(m => new
            {
                m.Id, m.Name, m.Original, m.Replacement,
                count = admin ? db.Resources.Count(r => r.MirrorId == m.Id) : (int?)null
            }).ToArrayAsync();
        });
        var admin = api.MapGroup("/mirrors").RequireAuthorization("admin");
        admin.MapPost("", (MirrorInput input, Accounts db) => SaveMirror(db, null, input));
        admin.MapPut("/{id:guid}", (Guid id, MirrorInput input, Accounts db) => SaveMirror(db, id, input));
        admin.MapDelete("/{id:guid}", async (Guid id, Accounts db) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Resources.Where(r => r.MirrorId == id).ExecuteUpdateAsync(u => u
                .SetProperty(r => r.MirrorId, (Guid?)null)
                .SetProperty(r => r.ETag, (string?)null)
                .SetProperty(r => r.Change, r => r.Change + 1));
            if (await db.Mirrors.Where(m => m.Id == id).ExecuteDeleteAsync() == 0) return Results.NotFound();
            await tx.CommitAsync();
            return Results.NoContent();
        });
        api.MapPut("/rulesets/mirror", (MirrorSelection input, Accounts db, ClaimsPrincipal user, Updates updates) =>
            EditRemote(db, Owner(user), new(input.Ids, false, MirrorId: input.MirrorId.ToString()), updates, requireMatch: true));
    }

    private static async Task<IResult> SaveMirror(Accounts db, Guid? id, MirrorInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("请填写镜像名称");
        var mirror = new Mirror(id ?? Guid.NewGuid(), input.Name.Trim(), input.Original, input.Replacement);
        if ((!mirror.Universal && !Mirror.Usable(input.Original)) || !Mirror.Usable(input.Replacement))
            return Results.BadRequest("请填写不含认证信息的 HTTPS 前缀");
        await using var tx = await db.Database.BeginTransactionAsync();
        if (id == null) db.Mirrors.Add(mirror);
        else
        {
            var old = await db.Mirrors.FindAsync(id);
            if (old == null) return Results.NotFound();
            if (old.Original != mirror.Original || old.Replacement != mirror.Replacement)
            {
                var resources = await db.Resources.Where(r => r.MirrorId == id).ToArrayAsync();
                foreach (var r in resources)
                {
                    if (!mirror.Matches(r.Url!)) r.MirrorId = null;
                    else mirror.Rewrite(r.Url!);
                    r.ETag = null;
                    r.Change++;
                }
            }
            db.Entry(old).CurrentValues.SetValues(mirror);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Results.Ok(mirror.Id);
    }

}
