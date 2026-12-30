using Subloom.Core;
using YamlDotNet.RepresentationModel;
using Xunit;
using static Subloom.Tests.SharingTests;

namespace Subloom.Tests;

public class SelectionTests
{
    [Fact]
    public void ExactSelectionSurvivesPrefixAndPortButNotRename()
    {
        var source = BuildTests.Local("HK");
        var node = YamlConfig.Parse(source).Single();
        var rule = new Ruleset(Guid.NewGuid(), "默认", "MATCH");
        var profile = Document(source.Id, rule.Id);
        var list = profile.Collections[0];
        var input = new Input("node", SourceId: source.Id, NodeId: node.NodeId);
        profile = profile with { Collections = [list with { Inputs = [input, input] }] };
        var changed = source with { Prefix = "VIP-", Content = source.Content.Replace("443", "8443") +
            "\n" + BuildTests.Local("Unused").Content };
        var yaml = YamlConfig.Mapping(ProfileBuilder.Build(profile, [changed], [rule]));
        Assert.Single(((YamlSequenceNode)yaml["proxies"]).Children);
        var wrongSource = input with { SourceId = Guid.NewGuid() };
        var invalid = profile with { Collections = [list with { Inputs = [wrongSource] }] };
        Assert.Throws<InvalidDataException>(() => new NodeSelection(invalid, [changed]).Expand(list.Id));
        Assert.Equal("VIP-HK", yaml["proxies"][0]["name"].ToString());
        Assert.Throws<InvalidDataException>(() => ProfileBuilder.Build(profile,
            [changed with { Content = changed.Content.Replace("HK","JP") }], [rule]));
    }

    [Fact]
    public void RejectCyclesDuplicateBindingsAndMisplacedMatch()
    {
        var source = BuildTests.Local("HK");
        var match = new Ruleset(Guid.NewGuid(), "默认", "MATCH");
        var profile = Document(source.Id, match.Id);
        var list = profile.Collections.Single();
        var binding = profile.RuleBindings.Single();
        void Invalid(Profile p, Ruleset rule) =>
            Assert.Throws<InvalidDataException>(() => ProfileBuilder.Build(p, [source], [rule]));
        Invalid(profile with { Collections = [list with { Inputs = [new("collection",list.Id)] }] }, match);
        Invalid(profile with { RuleBindings = [binding,binding] }, match);
        Invalid(profile, match with { Content = "MATCH\nDOMAIN,test.org" });
        Invalid(profile, match with { Content = "DOMAIN,test.org" });
        Invalid(profile, match with { Content = "MATCH\nMATCH" });
    }

    [Theory]
    [InlineData("select")]
    [InlineData("url-test")]
    [InlineData("fallback")]
    [InlineData("load-balance")]
    public void StrategyAndInfoIsolation(string strategy)
    {
        var source = BuildTests.Local("Test") with { Remote = true, UserInfo = "download=10;upload=1;total=120" };
        var rule = new Ruleset(Guid.NewGuid(),"兜底","MATCH");
        var p = Document(source.Id,rule.Id);
        p = p with
        {
            Groups = [p.Groups.Single() with { Strategy = strategy }],
            InfoOptions = new(false, new("信息", "source", false, false, true, false, false))
        };
        var result = YamlConfig.Mapping(ProfileBuilder.Build(p, [source], [rule]));
        Assert.Equal(strategy, result["proxy-groups"][1]["type"].ToString());
        Assert.Single(((YamlSequenceNode)result["proxy-groups"][1]["proxies"]).Children);
        Assert.Equal("信息", result["proxy-groups"][0]["name"].ToString());
    }
}
