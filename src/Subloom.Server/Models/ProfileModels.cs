using Subloom.Core;

namespace Subloom.Server;

public record Diagnostic(string Code, string Message, Guid? ResourceId = null, string? Field = null, long? Line = null);
public record Draft(Guid? Id, string Name, int Version, Profile Document);
public record PreviewNode(string NodeId, Guid SourceId, string Name, string Type, bool Bound);
public record SelectionPreview(PreviewNode[] Nodes, Dictionary<Guid, string[]> Matches, Dictionary<Guid, string> Errors,
    Guid[] UnavailableSources);
