using System.Text.RegularExpressions;

namespace Subloom.Core;

public sealed class NodeSelection(Profile profile, Source[] sources)
{
    public Node[] Nodes { get; } = profile.SourceIds.SelectMany(id => YamlConfig.Parse(
        sources.FirstOrDefault(s => s.Id == id) ?? throw new InvalidDataException($"缺少来源 {id}"))).ToArray();
    private ILookup<string, Node>? exact;
    private Node? FindNode(Input input)
    {
        if (input.NodeId == null) return null;
        exact ??= Nodes.ToLookup(n => n.NodeId);
        return exact[input.NodeId].FirstOrDefault(n => n.SourceId == input.SourceId);
    }

    private readonly Dictionary<Guid, Node[]> expanded = new();
    private readonly List<Guid> path = [];
    public Node[] Expand(Guid? id)
    {
        var collection = profile.Collections.FirstOrDefault(c => c.Id == id)
            ?? throw new InvalidDataException($"找不到集合 {id}");
        if (expanded.TryGetValue(collection.Id, out var cached)) return cached;
        if (path.Contains(collection.Id)) throw new InvalidDataException($"集合「{collection.Name}」存在循环引用");
        path.Add(collection.Id);
        try
        {
            IEnumerable<Node> Select(Input input) => input.Kind switch
            {
                "all" => Nodes,
                "allLocal" or "allRemote" => Nodes.Where(n => sources.Any(s =>
                    s.Id == n.SourceId && s.Remote == (input.Kind == "allRemote"))),
                "collection" => Expand(input.Id),
                "source" when profile.SourceIds.Contains(input.Id ?? Guid.Empty) =>
                    Nodes.Where(n => n.SourceId == input.Id),
                "node" => [FindNode(input) ?? throw new InvalidDataException($"{collection.Name} 精确节点已失效")],
                _ => throw new InvalidDataException($"{collection.Name} 来源无效")
            };
            bool Matches(string name, string? pattern) => !string.IsNullOrEmpty(pattern) &&
            Regex.IsMatch(name, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
            var result = collection.Inputs.SelectMany(Select)
            .Where(n => (string.IsNullOrEmpty(collection.Include) || Matches(n.Name, collection.Include))
                && !Matches(n.Name, collection.Exclude)
                && (collection.Protocols is not { Length: > 0 } || collection.Protocols.Contains(n.Type)))
            .DistinctBy(n => n.NodeId).ToArray();
            return expanded[collection.Id] = result;
        }
        finally { path.RemoveAt(path.Count - 1); }
    }
}
