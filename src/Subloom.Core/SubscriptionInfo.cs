using System.Globalization;

namespace Subloom.Core;

public record InfoOptions(bool GenerateUserInfoHeader, InfoGroup? Group, int? UpdateIntervalHours = null);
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

    public static IReadOnlyList<string> Labels(InfoGroup group, Source[] sources)
    {
        var lines = new List<string>();
        string Size(decimal bytes) => (bytes / 1073741824m).ToString("0.##", CultureInfo.InvariantCulture);
        void Append(string prefix, string? value)
        {
            var d = Fields(value);
            // 兼容已发布版本的五个显示开关。
            if ((group.Used || group.Total || group.Remaining) && d.TryGetValue("total", out var total)
                && d.TryGetValue("upload", out var up) && d.TryGetValue("download", out var down))
                lines.Add($"{prefix}{Size((decimal)up + down)}/{Size(total)} GiB");
            if ((group.Expire || group.Days) && d.TryGetValue("expire", out var expire))
            {
                var date = DateTimeOffset.FromUnixTimeSeconds(expire);
                var localDate = date > DateTimeOffset.MaxValue.AddHours(-8)
                    ? DateTimeOffset.MinValue : date.AddHours(8);
                lines.Add(prefix + localDate.ToString("MM/dd", CultureInfo.InvariantCulture));
            }
        }
        if (group.Mode != "source") Append("", Aggregate(sources.Select(s => s.UserInfo)));
        if (group.Mode != "total")
            foreach (var s in sources) Append(s.Name + " · ", s.UserInfo);
        return lines;
    }
}
