namespace Subloom.Core;

public record Source(Guid Id, string Name, string Prefix, string Content, bool Remote = false, string? UserInfo = null);
public record Ruleset(Guid Id, string Name, string Content);
public record Input(string Kind, Guid? Id = null, string? Name = null,
    Guid? SourceId = null, string? NodeId = null);
public record Collection(Guid Id, string Name, Input[] Inputs, string? Include = null,
    string? Exclude = null, string[]? Protocols = null, bool IsDialer = false, Guid? DialerGroupId = null);
public record Group(Guid Id, string Name, string Kind, string Strategy, Input[] Members,
    Guid[]? TargetCollectionIds = null, string? ExtraYaml = null);
public record Binding(Guid RulesetId, Input Target);
public record Profile(int SchemaVersion, string BaseYaml, string OverrideYaml, Guid[] SourceIds,
    Collection[] Collections, Group[] Groups, Binding[] RuleBindings, InfoOptions? InfoOptions = null);
public record Node(Guid SourceId, string NodeId, string Name, string Type,
    YamlDotNet.RepresentationModel.YamlMappingNode Data);
