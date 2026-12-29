using System.Security.Cryptography;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Subloom.Core;

public static class YamlConfig
{
    internal static YamlNode Read(string text)
    {
        var parser = new Parser(new StringReader(text));
        var open = new Stack<AnchorName>();
        while (parser.MoveNext())
        {
            if (parser.Current is MappingStart or SequenceStart)
                open.Push(((NodeEvent)parser.Current).Anchor);
            if (parser.Current is MappingEnd or SequenceEnd) open.Pop();
            if (parser.Current is AnchorAlias alias && open.Contains(alias.Value))
                throw new InvalidDataException("YAML 别名循环引用");
        }
        var yaml = new YamlStream();
        yaml.Load(new MergingParser(new Parser(new StringReader(text))));
        if (yaml.Documents.Count != 1) throw new InvalidDataException("需要单个 YAML 文档");
        return yaml.Documents[0].RootNode;
    }

    public static YamlMappingNode Mapping(string? text) => string.IsNullOrWhiteSpace(text)
        ? new() : Read(text) as YamlMappingNode ?? throw new InvalidDataException("需要 YAML 对象");

    public static YamlScalarNode Quoted(string value) => new(value) { Style = ScalarStyle.DoubleQuoted };

    public static string NodeContent(string content)
    {
        var node = Read(content);
        if (node is not YamlMappingNode mapping || !mapping.Children.TryGetValue("proxies", out var list))
            return content;
        using var writer = new StringWriter();
        new YamlStream(new YamlDocument(list)).Save(writer, false);
        return writer.ToString();
    }

    public static Node[] Parse(Source source)
    {
        var root = Read(source.Content);
        if (root is YamlMappingNode map && map.Children.TryGetValue("proxies", out var items)) root = items;
        if (root is not YamlSequenceNode list || list.Children.Count == 0)
            throw new InvalidDataException($"{source.Name} 缺少节点数组");
        var names = new HashSet<string>();
        var result = new List<Node>();
        foreach (var item in list)
        {
            if (item is not YamlMappingNode node) throw new InvalidDataException("节点必须是对象");
            string Field(string key) => node.Children.TryGetValue(key, out var value) &&
                value is YamlScalarNode { Value: string s } && !string.IsNullOrWhiteSpace(s)
                ? s : throw new InvalidDataException($"{source.Name} 第 {item.Start.Line} 行缺少 {key}");
            var original = Field("name");
            var type = Field("type");
            if (type is not ("direct" or "reject" or "dns" or "pass") && !node.Children.ContainsKey("peers"))
            {
                Field("server");
                if (!node.Children.ContainsKey("ports") && (!ushort.TryParse(Field("port"), out var port) || port == 0))
                    throw new InvalidDataException($"{original} 端口无效");
            }
            if (!names.Add(original)) throw new InvalidDataException($"{source.Name} 节点重名 {original}");
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{source.Id:D}\0{original}")));
            var name = source.Prefix + original;
            node.Children["name"] = Quoted(name);
            result.Add(new(source.Id, id, name, type, node));
        }
        return result.ToArray();
    }

    public static YamlMappingNode Settings(string basis, string changes)
    {
        var root = Mapping(basis);
        string[] reserved = ["proxies", "proxy-groups", "rules"];
        foreach (var key in reserved)
            if (root.Children.ContainsKey(key)) throw new InvalidDataException($"受保护字段 {key}");
        Merge(root, Mapping(changes), "");
        return root;

        void Merge(YamlMappingNode target, YamlMappingNode patch, string path)
        {
            foreach (var (raw, value) in patch.Children)
            {
                var field = raw.ToString();
                var key = field.TrimStart('-', '+').TrimEnd('+');
                if (path == "" && reserved.Contains(key)) throw new InvalidDataException($"受保护字段 {key}");
                target.Children.TryGetValue(key, out var current);
                if (field.StartsWith('-')) target.Children.Remove(key);
                else if (field != key)
                {
                    if (value is not YamlSequenceNode added || current is not (null or YamlSequenceNode))
                        throw new InvalidDataException($"{path}{key} 必须为数组");
                    var old = current as YamlSequenceNode ?? new();
                    target.Children[key] = new YamlSequenceNode(field.StartsWith('+')
                        ? added.Children.Concat(old.Children) : old.Children.Concat(added.Children));
                }
                else if (value is YamlMappingNode nested)
                {
                    var obj = current as YamlMappingNode ?? new();
                    Merge(obj, nested, path + key + ".");
                    target.Children[key] = obj;
                }
                else target.Children[key] = value;
            }
        }
    }
}
