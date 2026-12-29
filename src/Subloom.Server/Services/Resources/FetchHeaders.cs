using Subloom.Contracts;

namespace Subloom.Server.Services.Resources;

internal static class FetchHeaders
{
    internal static Dictionary<string, string[]> Create(ResourceState r)
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (r.Headers ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = raw.Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || !PublicHttp.ValidHeader(pair[0], pair[1]))
                throw new InvalidDataException("请求头无效，请每行填写一个名称和值");
            if (r.MirrorId != null && !PublicHttp.CanForwardHeader(pair[0])) continue;
            headers[pair[0]] = [.. headers.GetValueOrDefault(pair[0]) ?? [], pair[1]];
        }
        if (!string.IsNullOrWhiteSpace(r.UserAgent)) headers["User-Agent"] = [r.UserAgent];
        else if (r.Source) headers.TryAdd("User-Agent", ["clash.meta/v1.19.36"]);
        if (r.ETag != null) headers["If-None-Match"] = [r.ETag];
        return headers;
    }
}
