namespace Subloom.Core;

// 规则碎片只包含匹配条件。构建时把目标插入条件与可选参数之间。
internal readonly record struct RuleSyntax(string Condition, string Options = "", string? Unsupported = null)
{
    public static RuleSyntax Parse(string text, string location)
    {
        if (text.Contains('\n')) throw new InvalidDataException($"{location}：每条规则只能占一行");
        var pending = new Stack<string>();
        var rule = ParseCondition(text, location, pending);
        while (pending.TryPop(out var part))
        {
            var child = ParseCondition(part, location, pending);
            if (child.Condition == "MATCH") throw new InvalidDataException($"{location}：逻辑规则内不能使用 MATCH");
            if (child.Unsupported != null) rule = rule with { Unsupported = child.Unsupported };
        }
        return rule;
    }

    private static RuleSyntax ParseCondition(string text, string location, Stack<string> pending)
    {
        InvalidDataException Invalid(string reason) => new($"{location}：{reason}");
        var comma = text.IndexOf(',');
        var type = (comma < 0 ? text : text[..comma]).Trim().ToUpperInvariant();
        if (type == "MATCH")
        {
            if (comma >= 0) throw Invalid("MATCH 不应包含目标或参数");
            return new("MATCH");
        }
        if (type.Length == 0 || !type.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw Invalid("规则类型无效");
        if (comma < 0) throw Invalid("缺少逗号和匹配条件");
        var body = text[(comma + 1)..].Trim();
        if (body.Length == 0) throw Invalid("匹配条件为空");
        var condition = $"{type},{body}";
        switch (type)
        {
            case "DOMAIN-REGEX" or "PROCESS-NAME-REGEX" or "PROCESS-PATH-REGEX":
                // 正则表达式本身可以包含逗号，例如 {1,3}。
                return new(condition);
            case "AND" or "OR" or "NOT":
                var before = pending.Count;
                AddChildren(body, location, pending);
                if (type == "NOT" && pending.Count != before + 1) throw Invalid("NOT 只接受一个子条件");
                return new(condition);
            case "DOMAIN" or "DOMAIN-SUFFIX" or "DOMAIN-KEYWORD" or "DOMAIN-WILDCARD" or "GEOSITE"
                or "PROCESS-NAME" or "PROCESS-PATH" or "PROCESS-NAME-WILDCARD" or "PROCESS-PATH-WILDCARD"
                or "DST-PORT" or "SRC-PORT" or "IN-PORT" or "NETWORK" or "DSCP" or "UID"
                or "IN-TYPE" or "IN-USER" or "IN-NAME" or "REMATCH-NAME":
                if (body.Contains(',')) throw Invalid("多余的参数或已包含分流目标");
                return new(condition);
            case "GEOIP" or "IP-CIDR" or "IP-CIDR6" or "IP-ASN" or "IP-SUFFIX"
                or "SRC-GEOIP" or "SRC-IP-CIDR" or "SRC-IP-ASN" or "SRC-IP-SUFFIX":
                var fields = body.Split(',', StringSplitOptions.TrimEntries);
                if (fields[0].Length == 0) throw Invalid("匹配条件为空");
                var options = fields[1..];
                if (options.Any(p => p is not ("no-resolve" or "src")) || options.Distinct().Count() != options.Length)
                    throw Invalid("参数无效、重复或已包含分流目标");
                return new($"{type},{fields[0]}", options.Length == 0 ? "" : "," + string.Join(',', options));
            default:
                // RULE-SET 需要外部 provider，SUB-RULE 的目标是子规则而非分流目标。
                return new(condition, Unsupported: type);
        }
    }

    private static void AddChildren(string body, string location, Stack<string> pending)
    {
        InvalidDataException Invalid() => new($"{location}：逻辑规则需要用括号包裹各个子条件");
        if (!body.StartsWith('(') || !body.EndsWith(')')) throw Invalid();
        var rest = body.AsSpan(1, body.Length - 2).Trim();
        while (true)
        {
            if (rest.IsEmpty || rest[0] != '(') throw Invalid();
            int depth = 1, i = 1;
            for (; i < rest.Length && depth != 0; i++)
            {
                if (rest[i] == '(') depth++;
                if (rest[i] == ')') depth--;
            }
            if (depth != 0) throw Invalid();
            pending.Push(rest[1..(i - 1)].Trim().ToString());
            rest = rest[i..].TrimStart();
            if (rest.IsEmpty) return;
            if (rest[0] != ',') throw Invalid();
            rest = rest[1..].TrimStart();
        }
    }
}
