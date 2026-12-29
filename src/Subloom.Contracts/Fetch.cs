using System.Net.Sockets;

namespace Subloom.Contracts;

public record Fetch(Guid RequestId, string Url, Dictionary<string, string[]> Headers, DateTime Deadline,
    int MaxBytes, int Redirects);
public record FetchResult(Guid RequestId, int Status, byte[] Body, Dictionary<string, string[]> Headers,
    long Elapsed, FetchError Failure = FetchError.None, SocketError? Socket = null, HttpRequestError? Http = null)
{
    public string? Describe() => Failure switch
    {
        FetchError.None => null,
        FetchError.Timeout => "请求超时",
        FetchError.HttpsRequired => "上游地址仅支持 HTTPS",
        FetchError.Header => "请求头无效",
        FetchError.Redirect => "重定向异常",
        FetchError.Downgrade => "不允许降级到 HTTP",
        FetchError.TooLarge => "响应正文超限",
        FetchError.Canceled => "请求超时或已取消",
        FetchError.Dns => "DNS 解析失败",
        FetchError.Tls => "TLS 握手失败",
        FetchError.Read => "读取响应失败",
        FetchError.Invalid => "请求参数无效",
        FetchError.Offline => "Agent 离线",
        FetchError.AgentTimeout => "Agent 超时",
        FetchError.Connection => $"连接失败 ({Socket})",
        FetchError.Request => $"HTTP 请求失败 ({Http})",
        _ => "出口请求失败"
    };
}

public enum FetchError
{
    None, Timeout, HttpsRequired, Header, Redirect, Downgrade, TooLarge, Canceled,
    Dns, Tls, Read, Invalid, Offline, AgentTimeout, Connection, Request
}
