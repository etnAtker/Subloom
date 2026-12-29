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

internal static partial class LibraryEndpoints
{
    private static void MapMirrors(RouteGroupBuilder api)
    {
        api.MapGet("/mirrors", async (SubloomDbContext db, ClaimsPrincipal user) =>
        {
            var admin = user.IsInRole("admin");
            return await db.Mirrors.OrderBy(m => m.Name).Select(m => new
            {
                m.Id, m.Name, m.Original, m.Replacement,
                count = admin ? db.Resources.Count(r => r.MirrorId == m.Id) : (int?)null
            }).ToArrayAsync();
        });
        var admin = api.MapGroup("/mirrors").RequireAuthorization("admin");
        admin.MapPost("", (MirrorInput input, SubloomDbContext db) => SaveMirror(db, null, input));
        admin.MapPut("/{id:guid}", (Guid id, MirrorInput input, SubloomDbContext db) => SaveMirror(db, id, input));
        admin.MapDelete("/{id:guid}", async (Guid id, SubloomDbContext db) =>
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
        api.MapPut("/rulesets/mirror", (MirrorSelection input, SubloomDbContext db, ClaimsPrincipal user, Updates updates) =>
            EditRemote(db, Owner(user), new(input.Ids, false, MirrorId: input.MirrorId.ToString()), updates, requireMatch: true));
    }

    private static async Task<IResult> SaveMirror(SubloomDbContext db, Guid? id, MirrorInput input)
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
