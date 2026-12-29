using Microsoft.AspNetCore.WebUtilities;
using Subloom.Contracts;

namespace Subloom.Server;

public record Mirror(Guid Id, string Name, string Original, string Replacement)
{
    internal static bool Usable(string url)
    {
        if (!PublicHttp.ValidUrl(url)) return false;
        var uri = new Uri(url);
        return uri.UserInfo.Length == 0 && !QueryHelpers.ParseQuery(uri.Query).Keys.Any(k =>
            k.ToLowerInvariant() is "token" or "access_token" or "auth" or "authorization" or "key" or "api_key"
                or "apikey" or "password" or "signature" or "sig" or "x-amz-signature");
    }

    // 仅填写协议时可将多个站点的完整地址放到同一个镜像前缀后。
    internal bool Universal => Original == "https://";

    internal bool Matches(string url) =>
        url.StartsWith(Original, StringComparison.Ordinal) && Usable(url) &&
        (Universal || new Uri(url).Authority == new Uri(Original).Authority);

    internal string? TryRewrite(string url)
    {
        if (!Matches(url)) return null;
        var target = Replacement + url[Original.Length..];
        return Usable(target) && new Uri(target).Authority == new Uri(Replacement).Authority ? target : null;
    }

    internal string Rewrite(string url) => TryRewrite(url) ??
        throw new InvalidDataException("上游地址与镜像不匹配、包含认证信息或替换后无效");
}
