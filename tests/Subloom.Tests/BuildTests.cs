using Subloom.Core;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace Subloom.Tests;

public class BuildTests
{
    internal static Source Local(string name) => new(Guid.NewGuid(), name, "",
        $"- {{name: {name}, type: ss, server: example.org, port: 443, cipher: aes-128-gcm, password: '0012'}}");

    [Fact]
    public void InfoNameIsReservedOnlyWhenThereAreLabels()
    {
        var source = Local("HK");
        var rules = new Ruleset(Guid.NewGuid(), "兜底", "MATCH");
        var profile = SharingTests.Document(source.Id, rules.Id) with
        {
            InfoOptions = new(true, new("代理", "total", true, true, true, true, true))
        };
        var yaml = YamlConfig.Mapping(ProfileBuilder.Build(profile, [source], [rules]));
        Assert.Single(((YamlSequenceNode)yaml["proxy-groups"]).Children);
        var remote = source with { Remote = true, UserInfo = "total=1000; upload=0; download=1" };
        Assert.Throws<InvalidDataException>(() => ProfileBuilder.Build(profile, [remote], [rules]));
    }

    [Fact]
    public void CompactInfoComesFirstAndUsesUtcPlusEight()
    {
        var source = Local("HK") with { Remote = true, UserInfo = "upload=1;download=1073741823;total=322122547200;expire=57600" };
        var rules = new Ruleset(Guid.NewGuid(), "兜底", "MATCH");
        var group = new InfoGroup("订阅信息", "source", true, true, true, true, true);
        var profile = SharingTests.Document(source.Id, rules.Id) with { InfoOptions = new(true, group) };
        var yaml = YamlConfig.Mapping(ProfileBuilder.Build(profile, [source], [rules]));
        Assert.Equal("订阅信息", yaml["proxy-groups"][0]["name"].ToString());
        Assert.Equal("HK · 1/300 GiB", yaml["proxies"][0]["name"].ToString());
        Assert.Equal("HK · 01/02", yaml["proxies"][1]["name"].ToString());
        Assert.Equal("HK", yaml["proxies"][2]["name"].ToString());
        Assert.Equal(["1/300 GiB", "01/02"], SubscriptionInfo.Labels(group with { Mode = "total" }, [source]));
        Assert.Empty(SubscriptionInfo.Labels(group, [source with { UserInfo = "total=123" }]));
    }

    [Fact]
    public void PreviewKeepsOtherCollectionsUsableAfterAnInvalidFilter()
    {
        var source = Local("HK-01");
        Collection invalid = new(Guid.NewGuid(), "错误", [new("all")], Include: "[");
        Collection good = new(Guid.NewGuid(), "香港", [new("allLocal"), new("source", source.Id)], Include: "^HK");
        var preview = new NodeSelection(new(1, "", "", [source.Id], [invalid, good], [], []), [source]);
        Assert.Throws<System.Text.RegularExpressions.RegexParseException>(() => preview.Expand(invalid.Id));
        Assert.Equal("HK-01", Assert.Single(preview.Expand(good.Id)).Name);
    }

    [Fact]
    public void Section62()
    {
        var hk = Local("HK-01") with { Remote = true };
        var sg = Local("SG-Exit");
        Collection normal = new(Guid.NewGuid(), "普通节点", [new("allRemote")]);
        Collection landing = new(Guid.NewGuid(), "落地节点", [new("source", sg.Id)]);
        Collection usable = new(Guid.NewGuid(), "全部可用", [new("collection", landing.Id), new("collection", normal.Id)]);
        Input direct = new("builtin", Name: "DIRECT");
        Group proxy = new(Guid.NewGuid(), "PROXY", "normal", "select", [direct, new("collection", usable.Id)]);
        Group games = new(Guid.NewGuid(), "Games", "normal", "select", [new("group", proxy.Id), direct]);
        Group dialer = new(Guid.NewGuid(), "Dialer proxy", "dialer", "select",
            [new("collection", normal.Id)], [landing.Id]);
        string[] lines = ["DOMAIN-SUFFIX,lan.example", "DOMAIN-SUFFIX,game.example", "GEOIP,CN", "MATCH"];
        var sets = lines.Select(x => new Ruleset(Guid.NewGuid(), x, x)).ToArray();
        Profile p = new(1, "mode: rule\ndns:\n  enable: true\n  fake-ip-filter: ['+.base.example']",
            "dns:\n  +fake-ip-filter: ['+.example.org']\n  fake-ip-filter+: ['+.tail.example']",
            [hk.Id, sg.Id], [normal, landing, usable], [proxy, games, dialer],
            [new(sets[0].Id, direct), new(sets[1].Id, new("group", games.Id)), new(sets[2].Id, direct),
                new(sets[3].Id, new("group", proxy.Id))]);
        var yaml = YamlConfig.Mapping(ProfileBuilder.Build(p, [hk, sg], sets));
        var extended = p with { Groups = [proxy with { ExtraYaml = "filter: HK" }, games, dialer] };
        Assert.Equal("HK", YamlConfig.Mapping(ProfileBuilder.Build(extended, [hk, sg], sets))["proxy-groups"][0]["filter"].ToString());
        Assert.Throws<InvalidDataException>(() => ProfileBuilder.Build(p with
            { Groups = [proxy with { ExtraYaml = "name: other" }, games, dialer] }, [hk, sg], sets));
        static string[] Values(YamlNode n) => ((YamlSequenceNode)n).Select(x => x.ToString()).ToArray();
        Assert.Equal(["+.example.org", "+.base.example", "+.tail.example"], Values(yaml["dns"]["fake-ip-filter"]));
        Assert.Equal(["DIRECT", "SG-Exit", "HK-01"], Values(yaml["proxy-groups"][0]["proxies"]));
        Assert.Equal(["PROXY", "DIRECT"], Values(yaml["proxy-groups"][1]["proxies"]));
        Assert.Equal(["HK-01"], Values(yaml["proxy-groups"][2]["proxies"]));
        Assert.Equal(["DOMAIN-SUFFIX,lan.example,DIRECT", "DOMAIN-SUFFIX,game.example,Games",
            "GEOIP,CN,DIRECT", "MATCH,PROXY"], Values(yaml["rules"]));
        Assert.Equal(2, Values(yaml["proxies"]).Length);
        Assert.Equal("Dialer proxy", yaml["proxies"][0]["dialer-proxy"].ToString());
        Assert.False(((YamlMappingNode)yaml["proxies"][1]).Children.ContainsKey("dialer-proxy"));
        Assert.Equal("0012", yaml["proxies"][1]["password"].ToString());
        var edited = p with { Groups = [games with { Name = "Play" }, proxy, dialer] };
        Assert.Equal("DOMAIN-SUFFIX,game.example,Play",
            Values(YamlConfig.Mapping(ProfileBuilder.Build(edited, [hk, sg], sets))["rules"])[1]);
        Assert.Throws<InvalidDataException>(() => ProfileBuilder.Build(p with { Groups = [proxy, games,
            dialer with { TargetCollectionIds = [normal.Id] }] }, [hk, sg], sets));
    }

    [Fact]
    public void CollectionDialerOverridesOnlyTheOutputAndRejectsConflictingRoutes()
    {
        var hk = Local("HK");
        var sg = Local("SG");
        sg = sg with { Content = sg.Content.Replace("}", ", dialer-proxy: old}") };
        Collection entry = new(Guid.NewGuid(), "入口", [new("source", hk.Id)]);
        Group transit = new(Guid.NewGuid(), "中转", "dialer", "select", [new("collection", entry.Id)]);
        Collection exit = new(Guid.NewGuid(), "落地", [new("source", sg.Id)], IsDialer: true, DialerGroupId: transit.Id);
        Group first = new(Guid.NewGuid(), "A", "normal", "select", [new("collection", exit.Id)]);
        var second = first with { Id = Guid.NewGuid(), Name = "B" };
        Ruleset rule = new(Guid.NewGuid(), "默认", "MATCH");
        Profile p = new(1, "", "", [hk.Id, sg.Id], [entry, exit], [first, second, transit], [new(rule.Id, new("group", first.Id))]);
        string Build(Profile profile) => ProfileBuilder.Build(profile, [hk, sg], [rule]);
        var yaml = YamlConfig.Mapping(Build(p));
        Assert.Equal(2, ((YamlSequenceNode)yaml["proxies"]).Children.Count);
        Assert.Equal("中转", yaml["proxies"][0]["dialer-proxy"].ToString());
        Assert.Contains("dialer-proxy: old", sg.Content);
        Assert.Throws<InvalidDataException>(() => Build(p with { Collections = [entry, exit with { DialerGroupId = null }] }));
        Assert.Throws<InvalidDataException>(() => Build(p with { RuleBindings = [new(rule.Id, new("group", transit.Id))] }));
        Assert.Throws<InvalidDataException>(() => Build(p with { Groups = [first with { Members = [new("group", transit.Id)] }, transit] }));
        var other = transit with { Id = Guid.NewGuid(), Name = "备用" };
        var overlap = exit with { Id = Guid.NewGuid(), Name = "重叠", DialerGroupId = other.Id };
        Assert.Throws<InvalidDataException>(() => Build(p with { Collections = [entry, exit, overlap], Groups = [first, transit, other] }));
    }

    [Theory]
    [InlineData("-rules: true")]
    [InlineData("+proxies: []")]
    [InlineData("proxy-groups+: []")]
    public void Protected(string patch) =>
        Assert.Throws<InvalidDataException>(() => YamlConfig.Settings("", patch));
}
