using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Services.Resources;

internal sealed class MirrorService(SubloomDbContext db)
{
    internal async Task DeleteAsync(Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Resources.Where(r => r.MirrorId == id).ExecuteUpdateAsync(u => u
            .SetProperty(r => r.MirrorId, (Guid?)null)
            .SetProperty(r => r.ETag, (string?)null)
            .SetProperty(r => r.Change, r => r.Change + 1));
        if (await db.Mirrors.Where(m => m.Id == id).ExecuteDeleteAsync() == 0) throw new EntityNotFoundException();
        await tx.CommitAsync();
    }

    internal async Task<Guid> SaveAsync(Guid? id, MirrorInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidInputException("请填写镜像名称");
        var mirror = new Mirror(id ?? Guid.NewGuid(), input.Name.Trim(), input.Original, input.Replacement);
        if ((!mirror.Universal && !Mirror.Usable(input.Original)) || !Mirror.Usable(input.Replacement))
            throw new InvalidInputException("请填写不含认证信息的 HTTPS 前缀");
        await using var tx = await db.Database.BeginTransactionAsync();
        if (id == null) db.Mirrors.Add(mirror);
        else
        {
            var old = await db.Mirrors.FindAsync(id);
            if (old == null) throw new EntityNotFoundException();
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
        return mirror.Id;
    }
}
