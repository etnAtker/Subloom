using System.Diagnostics;
using System.Net;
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

public record Registration(int Protocol, string Version, int Capacity)
{
    public const int Current = 2;
    private static readonly IPNetwork[] LocalNetworks = new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7" }
        .Select(IPNetwork.Parse).ToArray();

    public static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return IPAddress.IsLoopback(ip) || LocalNetworks.Any(n => n.Contains(ip));
    }
}

public sealed record Limits(int Capacity = 4, int Timeout = 30, int MaxBytes = 16 * 1024 * 1024, int Redirects = 5)
{
    public static Limits Read()
    {
        int Value(string name, int fallback, int minimum = 1) => int.TryParse(Environment.GetEnvironmentVariable(name), out var n)
            && n >= minimum ? n : fallback;
        return new(Value("FETCH_CAPACITY", 4), Value("FETCH_TIMEOUT", 30), Value("FETCH_MAX_BYTES", 16777216),
            Value("FETCH_REDIRECTS", 5, 0));
    }
}

public sealed class PublicHttp : IDisposable
{
    private readonly Limits limits;
    private readonly SemaphoreSlim slots;
    private readonly HttpClient http;

    public PublicHttp(Limits limits) : this(limits, new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { }

    internal PublicHttp(Limits limits, HttpMessageHandler handler)
    {
        this.limits = limits;
        slots = new(limits.Capacity);
        http = new(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static bool ValidUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;

    public static bool CanForwardHeader(string name) =>
        name.ToLowerInvariant() is "user-agent" or "accept" or "accept-language" or "accept-encoding";

    public static bool ValidHeader(string name, string value) =>
        name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c)) &&
        name.ToLowerInvariant() is not ("connection" or "transfer-encoding" or "content-length"
            or "upgrade" or "te" or "trailer" or "keep-alive" or "proxy-authorization") &&
        value.All(c => !char.IsControl(c) || c == '\t');

    public async Task<FetchResult> SendAsync(Fetch job, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        FetchResult Fail(FetchError error, SocketError? socket = null, HttpRequestError? code = null) =>
            new(job.RequestId, 0, [], [], watch.ElapsedMilliseconds, error, socket, code);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var ct = timeout.Token;
        try
        {
            await slots.WaitAsync(ct);
            try
            {
                var remaining = (job.Deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0) return Fail(FetchError.Timeout);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(limits.Timeout * 1000d, remaining)));
                var uri = new Uri(job.Url);
                var credentials = uri.UserInfo;
                if (credentials.Length > 0) uri = new UriBuilder(uri) { UserName = "", Password = "" }.Uri;
                var forward = true;
                for (int hop = 0; ; hop++)
                {
                    if (!ValidUrl(uri.AbsoluteUri)) return Fail(FetchError.HttpsRequired);
                    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    foreach (var (key, values) in job.Headers)
                    {
                        if (!forward && !CanForwardHeader(key)) continue;
                        if (values.Any(value => !ValidHeader(key, value)) || !request.Headers.TryAddWithoutValidation(key, values))
                            return Fail(FetchError.Header);
                    }
                    if (forward && credentials.Length > 0 && !request.Headers.Contains("Authorization"))
                    {
                        var bytes = System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(credentials));
                        request.Headers.Authorization = new("Basic", Convert.ToBase64String(bytes));
                    }
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                    if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                    {
                        if (hop >= Math.Min(job.Redirects, limits.Redirects) || response.Headers.Location is not Uri location)
                            return Fail(FetchError.Redirect);
                        var next = new Uri(uri, location);
                        if (uri.Scheme == "https" && next.Scheme != "https") return Fail(FetchError.Downgrade);
                        forward &= next.GetLeftPart(UriPartial.Authority) == uri.GetLeftPart(UriPartial.Authority);
                        uri = next;
                        continue;
                    }
                    var headers = new Dictionary<string, string[]>();
                    foreach (var key in new[] { "ETag", "Subscription-Userinfo", "Last-Modified" })
                        if (response.Headers.TryGetValues(key, out var values)) headers[key] = values.ToArray();
                    using var buffer = new MemoryStream();
                    if (response.IsSuccessStatusCode)
                    {
                        await using var body = await response.Content.ReadAsStreamAsync(ct);
                        var chunk = new byte[65536];
                        int count;
                        while ((count = await body.ReadAsync(chunk, ct)) > 0)
                        {
                            if (buffer.Length + count > Math.Min(limits.MaxBytes, job.MaxBytes))
                                return Fail(FetchError.TooLarge);
                            buffer.Write(chunk, 0, count);
                        }
                    }
                    return new(job.RequestId, (int)response.StatusCode, buffer.ToArray(), headers, watch.ElapsedMilliseconds);
                }
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) { return Fail(FetchError.Canceled); }
        catch (HttpRequestException ex)
        {
            return ex.GetBaseException() switch
            {
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => Fail(FetchError.Dns),
                SocketException socket => Fail(FetchError.Connection, socket.SocketErrorCode),
                _ when ex.HttpRequestError == HttpRequestError.SecureConnectionError => Fail(FetchError.Tls),
                _ when ex.HttpRequestError == HttpRequestError.NameResolutionError => Fail(FetchError.Dns),
                _ => Fail(FetchError.Request, code: ex.HttpRequestError)
            };
        }
        catch (IOException) { return Fail(FetchError.Read); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        { return Fail(FetchError.Invalid); }
    }

    public void Dispose()
    {
        http.Dispose();
        slots.Dispose();
    }
}
