using System.Globalization;

namespace Subloom.Core;

public record InfoOptions(bool GenerateUserInfoHeader, InfoGroup? Group);
public record InfoGroup(string Name, string Mode, bool Used, bool Total, bool Remaining, bool Expire, bool Days);

public static class SubscriptionInfo
{
    private static Dictionary<string, long> Fields(string? value)
    {
        var fields = new Dictionary<string, long>();
        foreach (var part in (value ?? "").Split(';'))
        {
            if (part.Split('=', 2, StringSplitOptions.TrimEntries) is not [var key, var raw] ||
                !long.TryParse(raw, out var number) || number < 0) continue;
            key = key.ToLowerInvariant();
            if (key is "total" or "upload" or "download" || key == "expire" && number is > 0 and <= 253402300799)
                fields[key] = number;
        }
        return fields;
    }

    public static string? Aggregate(IEnumerable<string?> values)
    {
        var stats = values.SelectMany(Fields).GroupBy(x => x.Key).OrderBy(x => x.Key)
            .Select(g => $"{g.Key}=" + (g.Key == "expire" ? g.Min(x => x.Value) : g.Sum(x => (decimal)x.Value)));
        var text = string.Join("; ", stats);
        return text.Length > 0 ? text : null;
    }

    public static IReadOnlyList<string> Labels(InfoGroup group, Source[] sources, DateTimeOffset now)
    {
        var lines = new List<string>();
        string Size(decimal bytes) => (bytes / 1073741824m).ToString("0.##", CultureInfo.InvariantCulture) + " GiB";
        void Append(string name, string? value)
        {
            var d = Fields(value);
            if (d.TryGetValue("total", out var total) && group.Total) lines.Add($"{name} · 总量 {Size(total)}");
            if (d.TryGetValue("upload", out var up) && d.TryGetValue("download", out var down))
            {
                var used = (decimal)up + down;
                if (group.Used) lines.Add($"{name} · 已用 {Size(used)}");
                if (group.Remaining && d.ContainsKey("total")) lines.Add($"{name} · 剩余 {Size(Math.Max(0,total-used))}");
            }
            if (d.TryGetValue("expire", out var expire))
            {
                var time = DateTimeOffset.FromUnixTimeSeconds(expire);
                if (group.Expire) lines.Add($"{name} · 到期 {time:yyyy-MM-dd HH:mm} UTC");
                if (group.Days) lines.Add($"{name} · 构建时剩余 {Math.Max(0, Math.Ceiling((time-now).TotalDays))} 天");
            }
        }
        if (group.Mode != "source") Append("汇总", Aggregate(sources.Select(s => s.UserInfo)));
        if (group.Mode != "total")
            foreach (var s in sources) Append(s.Name, s.UserInfo);
        return lines;
    }
}
