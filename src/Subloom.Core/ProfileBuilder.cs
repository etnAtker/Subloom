using YamlDotNet.RepresentationModel;
using static Subloom.Core.YamlConfig;

namespace Subloom.Core;

public static class ProfileBuilder
{
    private static readonly string[] Builtins = ["DIRECT", "REJECT", "REJECT-DROP"];

    public static string[] Rules(Ruleset set, string target)
    {
        string[] supported = ["DOMAIN-WILDCARD", "DOMAIN", "DOMAIN-SUFFIX", "DOMAIN-KEYWORD", "PROCESS-NAME",
            "PROCESS-PATH", "GEOIP", "GEOSITE", "IP-CIDR", "IP-CIDR6", "SRC-IP-CIDR",
            "DST-PORT", "SRC-PORT", "NETWORK", "IP-ASN"];
        var rules = new List<string>();
        var line = 0;
        foreach (var raw in set.Content.Split('\n'))
        {
            line++;
            var text = raw.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            if (text == "MATCH") rules.Add("MATCH," + target);
            else
            {
                var fields = text.Split(',', StringSplitOptions.TrimEntries);
                if (!supported.Contains(fields[0]) || fields.Length is < 2 or > 3 ||
                    fields[1] == "" || fields.Length == 3 && (fields[2] != "no-resolve" ||
                        fields[0] is not ("GEOIP" or "IP-CIDR" or "IP-CIDR6" or "IP-ASN" or "SRC-IP-CIDR")))
                    throw new InvalidDataException($"{set.Name} 第 {line} 行规则无效或已含目标");
                rules.Add($"{fields[0]},{fields[1]},{target}" + (fields.Length == 3 ? ",no-resolve" : ""));
            }
        }
        if (rules.Count == 0) throw new InvalidDataException($"{set.Name} 没有有效规则");
        return rules.ToArray();
    }

    public static string Build(Profile profile, Source[] sources, Ruleset[] rulesets, DateTimeOffset? builtAt = null)
    {
        if (profile.SchemaVersion != 1) throw new InvalidDataException("不支持此配置版本");
        var root = Settings(profile.BaseYaml, profile.OverrideYaml);
        var selection = new NodeSelection(profile, sources);
        var used = new Dictionary<string, Node>();
        var path = new List<string>();
        var groups = new YamlSequenceNode();
        var names = Builtins.ToHashSet();
        foreach (var group in profile.Groups)
            if (string.IsNullOrWhiteSpace(group.Name) || group.Name.Any(char.IsControl) || group.Name.Contains(',') || !names.Add(group.Name))
                throw new InvalidDataException($"组名无效或冲突 {group.Name}");

        void Enter(string name)
        {
            if (path.Contains(name)) throw new InvalidDataException("循环引用 " + string.Join(" → ", path.Append(name)));
            path.Add(name);
        }

        foreach (var collection in profile.Collections) selection.Expand(collection.Id);

        string Target(Input input) => input.Kind switch
        {
            "builtin" when Builtins.Contains(input.Name) => input.Name!,
            "group" => profile.Groups.FirstOrDefault(g => g.Kind == "normal" && g.Id == input.Id)?.Name
                ?? throw new InvalidDataException("目标必须是普通组"),
            _ => throw new InvalidDataException("无效目标")
        };

        var checkedGroups = new HashSet<Guid>();
        void CheckCycle(Group group)
        {
            if (checkedGroups.Contains(group.Id)) return;
            Enter(group.Name);
            foreach (var member in group.Members.Where(m => m.Kind == "group"))
                CheckCycle(profile.Groups.First(g => g.Name == Target(member)));
            path.RemoveAt(path.Count - 1);
            checkedGroups.Add(group.Id);
        }

        var bindings = profile.Collections.Where(c => c.IsDialer).ToLookup(c => c.DialerGroupId);
        foreach (var binding in bindings)
            if (!profile.Groups.Any(g => g.Id == binding.Key && g.Kind == "dialer"))
                throw new InvalidDataException($"落地集合「{binding.First().Name}」请选择中转组");

        var candidates = new HashSet<string>();
        var landings = new HashSet<string>();
        foreach (var group in profile.Groups)
        {
            CheckCycle(group);
            if (group.Strategy is not ("select" or "url-test" or "fallback" or "load-balance")
                || group.Kind is not ("normal" or "dialer"))
                throw new InvalidDataException($"{group.Name} 类型或策略无效");
            var members = new List<string>();
            foreach (var input in group.Members)
            {
                if (input.Kind == "collection")
                {
                    foreach (var n in selection.Expand(input.Id))
                    {
                        used[n.NodeId] = n;
                        members.Add(n.Name);
                        if (group.Kind == "dialer") candidates.Add(n.NodeId);
                    }
                }
                else if (group.Kind == "normal") members.Add(Target(input));
                else throw new InvalidDataException("中转候选必须是集合");
            }
            if (members.Count == 0) throw new InvalidDataException($"{group.Name} 没有候选成员");
            if (group.Kind == "dialer")
            {
                // 旧版中转链把落地集合记录在组上。
                var targets = bindings[group.Id].Select(c => c.Id).Concat(group.TargetCollectionIds ?? []);
                foreach (var n in targets.SelectMany(id => selection.Expand(id)).DistinctBy(n => n.NodeId))
                {
                    if (!landings.Add(n.NodeId))
                        throw new InvalidDataException($"节点「{n.Name}」所属的落地集合选择了不同的中转组");
                    if (n.Data.Children.ContainsKey("interface-name"))
                        throw new InvalidDataException($"落地节点「{n.Name}」指定了 interface-name，无法同时设置 dialer-proxy");
                    n.Data.Children["dialer-proxy"] = Quoted(group.Name);
                    used[n.NodeId] = n;
                }
            }
            var data = Mapping(group.ExtraYaml);
            foreach (var key in new[] { "name", "type", "proxies" })
                if (data.Children.ContainsKey(key)) throw new InvalidDataException($"受保护的组字段 {key}");
            data.Add("name", Quoted(group.Name));
            data.Add("type", group.Strategy);
            data.Add("proxies", new YamlSequenceNode(members.Distinct().Select(Quoted)));
            groups.Add(data);
        }
        if (candidates.Overlaps(landings)) throw new InvalidDataException("落地节点不能充当中转候选");
        foreach (var node in used.Values)
            if (!names.Add(node.Name)) throw new InvalidDataException($"节点名称冲突 {node.Name}");

        var rules = new List<string>();
        var bound = new HashSet<Guid>();
        foreach (var binding in profile.RuleBindings)
        {
            if (!bound.Add(binding.RulesetId)) throw new InvalidDataException("规则碎片重复绑定");
            var set = rulesets.FirstOrDefault(r => r.Id == binding.RulesetId)
                ?? throw new InvalidDataException($"缺少规则碎片 {binding.RulesetId}");
            rules.AddRange(Rules(set, Target(binding.Target)));
        }
        if (rules.Count == 0 || rules.FindIndex(r => r.StartsWith("MATCH,")) != rules.Count - 1)
            throw new InvalidDataException("需要且只能有一条 MATCH，并置于末尾");
        var proxies = new YamlSequenceNode(used.Values.Select(n => n.Data));
        if (profile.InfoOptions?.Group is InfoGroup info)
        {
            var lines = SubscriptionInfo.Labels(info, sources.Where(s =>
                s.Remote && profile.SourceIds.Contains(s.Id)).ToArray(), builtAt ?? DateTimeOffset.UnixEpoch);
            if (lines.Count > 0 && (string.IsNullOrWhiteSpace(info.Name) || !names.Add(info.Name)))
                throw new InvalidDataException("信息组名称为空或冲突");
            var labels = new YamlSequenceNode();
            foreach (var label in lines)
            {
                var name = label;
                for (var i = 2; !names.Add(name); i++) name = $"{label} ({i})";
                labels.Add(Quoted(name));
                proxies.Add(new YamlMappingNode { { "name", Quoted(name) }, { "type", "socks5" },
                    { "server", "127.0.0.1" }, { "port", "1" } });
            }
            if (labels.Children.Count > 0) groups.Add(new YamlMappingNode { { "name", Quoted(info.Name) },
                { "type", "select" }, { "proxies", labels } });
        }
        root.Add("proxies", proxies);
        root.Add("proxy-groups", groups);
        root.Add("rules", new YamlSequenceNode(rules.Select(Quoted)));
        using var writer = new StringWriter();
        new YamlStream(new YamlDocument(root)).Save(writer, false);
        return writer.ToString();
    }
}
