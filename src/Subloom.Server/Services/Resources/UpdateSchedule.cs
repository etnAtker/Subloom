using Cronos;

namespace Subloom.Server.Services.Resources;

internal static class UpdateSchedule
{
    internal static DateTime? Next(ResourceState r) => r.Enabled ? Next(r.Cron, r.Zone) : null;
    internal static DateTime? Next(string? cron, string zone) => string.IsNullOrWhiteSpace(cron) ? null :
        CronExpression.Parse(cron, cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length == 6
            ? CronFormat.IncludeSeconds : CronFormat.Standard).GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone));
}
