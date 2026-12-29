using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Persistence.Configurations;

internal static class ProfilesConfiguration
{
    internal static void ConfigureProfiles(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LibraryProfile>().Property(p => p.Diagnostic).HasConversion(
            value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<Diagnostic>(json, JsonSerializerOptions.Default));
        modelBuilder.Entity<Dependency>().HasIndex(d => d.ResourceId);
        modelBuilder.Entity<Dependency>().HasOne<LibraryProfile>().WithMany().HasForeignKey(d => d.ProfileId);
        modelBuilder.Entity<Link>().HasIndex(x => x.Token).IsUnique();
        modelBuilder.Entity<Access>().HasIndex(x => new { x.TokenId, x.Created });
        modelBuilder.Entity<LibraryProfile>().HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Revision>().HasOne<LibraryProfile>().WithMany().HasForeignKey(x => x.ProfileId);
        modelBuilder.Entity<Build>().HasOne<Revision>().WithMany().HasForeignKey(x => x.RevisionId);
        modelBuilder.Entity<Link>().HasOne<LibraryProfile>().WithMany().HasForeignKey(x => x.ProfileId);
        modelBuilder.Entity<Access>().HasOne<Link>().WithMany().HasForeignKey(x => x.TokenId);
    }
}
