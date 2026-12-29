using Microsoft.EntityFrameworkCore;

namespace Subloom.Server.Persistence.Configurations;

internal static class AccountsConfiguration
{
    internal static void ConfigureAccounts(this ModelBuilder modelBuilder)
    {
        var user = modelBuilder.Entity<Account>();
        user.ToTable("users", table => table.HasCheckConstraint(
            "CK_AdminEnabled", "Admin = 0 OR DisabledAt IS NULL"));
        user.HasIndex(x => x.NormalizedName).IsUnique();
        user.HasIndex(x => x.Admin).IsUnique().HasFilter("Admin = 1");
        user.Property(x => x.SessionVersion).IsConcurrencyToken();
    }
}
