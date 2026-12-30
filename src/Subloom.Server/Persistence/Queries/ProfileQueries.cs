using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

internal record ProfileSummary(LibraryProfile Profile, bool UnpublishedChanges);

internal static class ProfileQueries
{
    internal static IQueryable<Grant> MissingProfileGrants(this SubloomDbContext db) =>
        db.Grants.Where(g => db.Dependencies.Any(d => d.ProfileId == g.ResourceId && d.Published &&
            !db.Resources.Any(r => r.Id == d.ResourceId && (r.OwnerId == g.UserId ||
                db.Grants.Any(a => a.UserId == g.UserId && a.ResourceId == r.Id)))));

    internal static IQueryable<LibraryProfile> GrantedProfiles(this SubloomDbContext db, Guid user) =>
        db.Profiles.Where(p => p.PublishedRevisionId != null && db.Shared(user).Contains(p.Id));

    internal static IQueryable<LibraryProfile> SharedProfiles(this SubloomDbContext db, Guid user)
    {
        var missing = db.MissingProfileGrants().Where(g => g.UserId == user).Select(g => g.ResourceId);
        return db.GrantedProfiles(user).Where(p => !missing.Contains(p.Id));
    }

    internal static Task<ProfileSummary[]> ListProfilesAsync(this SubloomDbContext db, Guid owner) =>
        db.Profiles.AsNoTracking().Where(p => p.OwnerId == owner).OrderBy(p => p.Name)
            .Select(p => new ProfileSummary(p,
                db.Revisions.Any(r => r.Id == p.PublishedRevisionId && r.Document != p.Draft)))
            .ToArrayAsync();
}
