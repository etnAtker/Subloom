using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using YamlDotNet.RepresentationModel;

namespace Subloom.Core;

public static class Imports
{
    public static (string Content, string Format) Read(bool source, string input, string format = "auto") =>
        Read(source, input, format, out _);

    public static (string Content, string Format) Read(bool source, string input, string format, out string? notice)
    {
        notice = null;
        input = input.TrimStart('\uFEFF');
        var text = input.Trim();
        if (text.Length == 0 || text.StartsWith('<')) throw new InvalidDataException("上游返回空内容或 HTML");
        if (!source) return Rules(input, format, out notice);
        var first = text.Split('\n', 2)[0];
        var kind = "URI";
        if (!first.Contains("://") && text.All(c => char.IsAsciiLetterOrDigit(c) || "+/-_=".Contains(c) || char.IsWhiteSpace(c)))
        {
            try { text = Base64(text); }
            catch (Exception e) when (e is FormatException or ArgumentException)
            { throw new InvalidDataException("无效的 Base64 输入"); }
            kind = "Base64";
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(text, @"^\w+://"))
        {
            if (kind == "Base64") YamlConfig.Read(text);
            return (text, "YAML");
        }
        var output = new YamlSequenceNode();
        int line = 0;
        foreach (var item in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            line++;
            if (item.Length == 0) continue;
            try { output.Add(ParseUri(item)); }
            catch (Exception e) when (e is OverflowException or FormatException or InvalidDataException or JsonException
                or ArgumentException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                throw new InvalidDataException($"第 {line} 行 URI 无效或协议不支持");
            }
        }
        using var writer = new StringWriter();
        new YamlStream(new YamlDocument(output)).Save(writer, false);
        return (writer.ToString(), kind);
    }

    private static string Base64(string value)
    {
        var raw = string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Replace('-', '+').Replace('_', '/');
        return new UTF8Encoding(false, true).GetString(Convert.FromBase64String(raw.PadRight((raw.Length + 3) / 4 * 4, '=')));
    }

    private static YamlMappingNode ParseUri(string line)
    {
        var (scheme, raw) = line.Split("://", 2) switch { [var s, var r] => (s.ToLowerInvariant(), r), _ => throw new FormatException() };
        var type = scheme == "hy2" ? "hysteria2" : scheme;
        var node = new YamlMappingNode { { "type", type } };
        void Put(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) node.Children[key] = YamlConfig.Quoted(value);
        }
        void Endpoint(string name, string server, string port)
        {
            Put("name", name);
            Put("server", server.Trim('[', ']'));
            node.Add("port", ushort.Parse(port).ToString());
        }
        if (type == "vmess")
        {
            using var json = JsonDocument.Parse(Base64(raw));
            string Get(string key) => json.RootElement.TryGetProperty(key, out var field) ? field.ToString() : "";
            Endpoint(Get("ps"), Get("add"), Get("port"));
            Put("uuid", Get("id"));
            Put("cipher", Get("scy") == "" ? "auto" : Get("scy"));
            node.Add("alterId", Get("aid") == "" ? "0" : int.Parse(Get("aid")).ToString());
            if (Get("tls") == "tls") node.Add("tls", "true");
            Put("servername", Get("sni"));
            Transport(node, Get("net"), Get("host"), Get("path"), Get("path"));
            return node;
        }
        if (type == "ssr")
        {
            var decoded = Base64(raw).Split("/?", 2);
            var parts = decoded[0].Split(':');
            var opts = HttpUtility.ParseQueryString(decoded.Length == 2 ? decoded[1] : "");
            Endpoint(Base64(opts["remarks"] ?? ""), string.Join(':', parts[..^5]), parts[^5]);
            Put("protocol", parts[^4]);
            Put("cipher", parts[^3]);
            Put("obfs", parts[^2]);
            Put("password", Base64(parts[^1]));
            foreach (var key in new[] { "obfsparam", "protoparam" })
                if (opts[key] is string param) Put(key == "obfsparam" ? "obfs-param" : "protocol-param", Base64(param));
            return node;
        }
        if (type == "ss" && !raw.Split('#')[0].Contains('@'))
        {
            var pair = raw.Split('#', 2);
            var decoded = Base64(pair[0]);
            var index = decoded.LastIndexOf('@');
            line = "ss://" + Uri.EscapeDataString(decoded[..index]) + decoded[index..] + "#" + pair[1];
        }
        var uri = new Uri(line);
        var q = HttpUtility.ParseQueryString(uri.Query);
        var auth = Uri.UnescapeDataString(uri.UserInfo);
        var name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
        Endpoint(name, uri.Host, uri.Port.ToString());
        switch (type)
        {
            case "ss":
                var ss = (auth.Contains(':') ? auth : Base64(auth)).Split(':', 2);
                Put("cipher", ss[0]);
                Put("password", ss[1]);
                if (q["plugin"] is { Length: > 0 } plugin)
                {
                    var fields = plugin.Split(';', StringSplitOptions.RemoveEmptyEntries);
                    var obfs = fields[0] is "obfs-local" or "simple-obfs" or "obfs";
                    Put("plugin", obfs ? "obfs" : fields[0]);
                    var opts = new YamlMappingNode();
                    foreach (var field in fields.Skip(1))
                    {
                        var pair = field.Split('=', 2);
                        var key = obfs ? pair[0] switch { "obfs" => "mode", "obfs-host" => "host", _ => pair[0] } : pair[0];
                        opts.Children[key] = pair.Length == 1 ? new YamlScalarNode("true") : YamlConfig.Quoted(pair[1]);
                    }
                    node.Add("plugin-opts", opts);
                }
                break;
            case "vless":
                Put("uuid", auth);
                Put("flow", q["flow"]);
                if (q["security"] is "tls" or "reality") node.Add("tls", "true");
                if (q["security"] == "reality")
                {
                    if (string.IsNullOrEmpty(q["pbk"])) throw new InvalidDataException();
                    node.Add("reality-opts", new YamlMappingNode {
                        { "public-key", YamlConfig.Quoted(q["pbk"]!) }, { "short-id", YamlConfig.Quoted(q["sid"] ?? "") } });
                }
                Transport(node, q["type"], q["host"], q["path"], q["serviceName"]);
                break;
            case "tuic":
                var credentials = auth.Split(':', 2);
                Put("uuid", credentials[0]);
                Put("password", credentials[1]);
                Put("congestion-controller", q["congestion_control"]);
                Put("udp-relay-mode", q["udp_relay_mode"]);
                break;
            case "hysteria":
                Put("auth-str", q["auth"] ?? auth);
                Put("up", q["upmbps"] ?? q["up"]);
                Put("down", q["downmbps"] ?? q["down"]);
                Put("protocol", q["protocol"]);
                Put("obfs", q["obfs"]);
                break;
            case "trojan":
            case "anytls":
            case "hysteria2":
                Put("password", auth);
                if (type == "trojan") Transport(node, q["type"], q["host"], q["path"], q["serviceName"]);
                if (type == "hysteria2")
                {
                    Put("obfs", q["obfs"]);
                    Put("obfs-password", q["obfs-password"]);
                }
                break;
            default: throw new InvalidDataException();
        }
        Put(type == "vless" ? "servername" : "sni", q["sni"] ?? q["peer"]);
        Put("client-fingerprint", q["fp"]);
        if (q["alpn"] is string alpn) node.Add("alpn", new YamlSequenceNode(alpn.Split(',').Select(YamlConfig.Quoted)));
        if ((q["insecure"] ?? q["allowInsecure"]) is "1" or "true") node.Add("skip-cert-verify", "true");
        return node;
    }

    private static void Transport(YamlMappingNode node, string? network, string? host, string? path, string? service)
    {
        if (network is null or "" or "tcp") return;
        node.Add("network", network == "httpupgrade" ? "ws" : network);
        if (network is "ws" or "httpupgrade")
        {
            var ws = new YamlMappingNode { { "path", YamlConfig.Quoted(path ?? "/") } };
            if (!string.IsNullOrEmpty(host)) ws.Add("headers", new YamlMappingNode { { "Host", YamlConfig.Quoted(host) } });
            if (network == "httpupgrade") ws.Add("v2ray-http-upgrade", "true");
            node.Add("ws-opts", ws);
        }
        else if (network is "h2" or "http")
        {
            var opts = new YamlMappingNode();
            var route = YamlConfig.Quoted(string.IsNullOrEmpty(path) ? "/" : path);
            opts.Add("path", network == "h2" ? route : new YamlSequenceNode(route));
            if (!string.IsNullOrEmpty(host))
            {
                var hosts = new YamlSequenceNode(host.Split(',', StringSplitOptions.TrimEntries).Select(YamlConfig.Quoted));
                if (network == "h2") opts.Add("host", hosts);
                else opts.Add("headers", new YamlMappingNode { { "Host", hosts } });
            }
            node.Add(network + "-opts", opts);
        }
        else if (network == "grpc")
            node.Add("grpc-opts", new YamlMappingNode { { "grpc-service-name", YamlConfig.Quoted(service ?? "") } });
        else throw new InvalidDataException();
    }

    private static (string, string) Rules(string input, string format, out string? notice)
    {
        notice = null;
        var body = input.Split('\n', StringSplitOptions.TrimEntries)
            .Select((text, i) => (Text: text, Line: (long)i + 1))
            .Where(x => x.Text.Length > 0 && !x.Text.StartsWith('#')).ToArray();
        if (body.FirstOrDefault().Text?.StartsWith("payload:") == true || input.TrimStart().StartsWith('{'))
        {
            var map = YamlConfig.Mapping(input);
            if (!map.Children.TryGetValue("payload", out var payload) || payload is not YamlSequenceNode list)
                throw new InvalidDataException("缺少规则 payload");
            body = list.Select(n => n is YamlScalarNode { Value: string v } ? (v.Trim(), (long)n.Start.Line)
                : throw new InvalidDataException($"第 {n.Start.Line} 行：无效规则条目")).ToArray();
        }
        if (body.Length == 0) throw new InvalidDataException("空规则集");
        bool Cidr(string line) => IPNetwork.TryParse(line, out _);
        if (format == "auto")
        {
            if (body.Any(x => x.Text.Contains(',') || x.Text.Equals("MATCH", StringComparison.OrdinalIgnoreCase))) format = "classical";
            else if (body.All(x => Cidr(x.Text))) format = "ipcidr";
            else if (body.All(x => x.Text.Contains('.') && x.Text.IndexOfAny([',', '/', ':']) < 0)) format = "domain";
            else throw new InvalidDataException("格式不确定，请手动选择");
        }
        string ConvertRule(string x, long line)
        {
            if (format == "classical") return x;
            if (format == "ipcidr" && Cidr(x)) return (x.Contains(':') ? "IP-CIDR6," : "IP-CIDR,") + x;
            if (format == "domain")
            {
                if (x.IndexOfAny(['*', '?']) >= 0 && Uri.CheckHostName(x.Replace('*', 'x').Replace('?', 'x')) == UriHostNameType.Dns)
                    return "DOMAIN-WILDCARD," + x;
                var suffix = x.StartsWith("+.");
                var domain = suffix ? x[2..] : x;
                if (domain.IndexOfAny(['*', '+', '/', ',', ' ']) < 0 && Uri.CheckHostName(domain) == UriHostNameType.Dns)
                    return (suffix ? "DOMAIN-SUFFIX," : "DOMAIN,") + domain;
            }
            throw new InvalidDataException($"第 {line} 行：规则格式不符或包含不支持的通配符");
        }
        var accepted = new List<string>(body.Length);
        var skipped = new Dictionary<string, int>();
        foreach (var (text, line) in body)
        {
            var rule = ConvertRule(text, line);
            var parsed = RuleSyntax.Parse(rule, $"第 {line} 行");
            if (parsed.Unsupported is string type)
            {
                // 提示也会进入日志，未知字段不回显上游原文。
                var label = type is "URL-REGEX" or "RULE-SET" or "SUB-RULE" ? type : "其他不支持的规则";
                skipped[label] = skipped.GetValueOrDefault(label) + 1;
                continue;
            }
            accepted.Add(parsed.Condition + parsed.Options);
        }
        if (skipped.Count > 0)
        {
            var summary = string.Join("、", skipped.Select(pair => $"{pair.Value} 条 {pair.Key}"));
            if (accepted.Count == 0) throw new InvalidDataException($"没有可用规则，跳过 {summary}");
            notice = $"已导入 {accepted.Count} 条规则，跳过 {summary}";
        }
        return (string.Join('\n', accepted), format);
    }
}
