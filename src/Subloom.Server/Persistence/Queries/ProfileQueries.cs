using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

internal record ProfileSummary(LibraryProfile Profile, bool UnpublishedChanges);

internal static class ProfileQueries
{
    internal static Task<ProfileSummary[]> ListProfilesAsync(this SubloomDbContext db, Guid owner) =>
        db.Profiles.AsNoTracking().Where(p => p.OwnerId == owner).OrderBy(p => p.Name)
            .Select(p => new ProfileSummary(p,
                db.Revisions.Any(r => r.Id == p.PublishedRevisionId && r.Document != p.Draft)))
            .ToArrayAsync();
}
