using System.Text;
using Subloom.Core;
using Subloom.Transport;
using Xunit;

namespace Subloom.Tests;

public class ImportTests
{
    [Fact]
    public void DetectMixedCaseMatch() => Assert.Equal(("MATCH", "classical"), Imports.Read(false, "mAtCh"));

    private static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=');
    private static Node Parse(string line)
    {
        var (content, _) = Imports.Read(true, line);
        return Assert.Single(YamlConfig.Parse(new Source(Guid.NewGuid(), "source", "", content)));
    }

    [Theory]
    [InlineData("ss://YWVzLTEyOC1nY206MDAxMg@example.org:443#%E6%B8%AF", "ss")]
    [InlineData("trojan://0012@example.org:443?type=ws&path=%2Fws#港", "trojan")]
    [InlineData("hysteria://example.org:443?auth=0012&upmbps=20&downmbps=50#港", "hysteria")]
    [InlineData("hy2://0012@example.org:443?sni=test.example#港", "hysteria2")]
    [InlineData("hysteria2://0012@example.org:443#港", "hysteria2")]
    [InlineData("tuic://ad79d08f-ff47-4197-af65-46000abfe83c:0012@example.org:443#港", "tuic")]
    [InlineData("anytls://0012@example.org:443#港", "anytls")]
    public void Protocols(string uri, string type)
    {
        var node = Parse(Encode(uri));
        Assert.Equal(type, node.Type);
        Assert.Equal("港", node.Name);
        Assert.Equal("0012", node.Data[type == "hysteria" ? "auth-str" : "password"].ToString());
        Assert.Throws<InvalidDataException>(() => Parse(uri.Split('#')[0]));
    }

    [Fact]
    public void StructuredParameters()
    {
        var node = Parse("vless://ad79d08f-ff47-4197-af65-46000abfe83c@[2001:db8::1]:443?security=reality&pbk=abc&sid=0012#Test");
        Assert.Equal("2001:db8::1", node.Data["server"].ToString());
        Assert.Equal("0012", node.Data["reality-opts"]["short-id"].ToString());
        var vm = Parse("vmess://" + Encode("""{"ps":"VM","add":"example.org","port":"443","id":"123","net":"ws","path":"/p"}"""));
        Assert.Equal("/p", vm.Data["ws-opts"]["path"].ToString());
        var ssr = Parse("ssr://" + Encode($"example.org:443:origin:aes-256-cfb:plain:{Encode("pass")}/?remarks={Encode("SSR")}"));
        Assert.Equal("SSR", ssr.Name);
        Assert.Equal("pass", ssr.Data["password"].ToString());
    }

    [Theory]
    [InlineData("ssr://invalid")]
    [InlineData("vmess://invalid")]
    [InlineData("vless://id@example.org:443?security=reality#name")]
    [InlineData("trojan://secret@example.org:443#a\nunknown://invalid")]
    [InlineData("<html>")]
    public void RejectBatch(string line) => Assert.Throws<InvalidDataException>(() => Parse(line));

    [Fact]
    public void ExtendedFormats()
    {
        Assert.Equal("direct", Parse(Encode("- {name: Local, type: direct}")).Type);
        var plugin = Parse("ss://YWVzLTEyOC1nY206MDAxMg@example.org:443?plugin=obfs-local%3Bobfs%3Dhttp#Plugin");
        Assert.Equal("http", plugin.Data["plugin-opts"]["mode"].ToString());
        var node = Parse("vless://uuid@example.org:443?type=h2&path=%2Ftest#Example");
        Assert.Equal("/test", node.Data["h2-opts"]["path"].ToString());
        Assert.Equal("example.org", Parse("base: &a {server: example.org, port: 443}\nproxies: [{<<: *a, name: N, type: ss}]").Data["server"].ToString());
        Assert.Throws<InvalidDataException>(() => YamlConfig.Mapping("a: &a [*a]"));
    }

    [Fact]
    public void SkipOnlyUnsupportedRemoteRulesAndKeepOriginalLocations()
    {
        var (content, format) = Imports.Read(false,
            "# title\nPROCESS-NAME,app\nURL-REGEX,foo\nURL-REGEX,bar\nDOMAIN,example.org", "auto", out var notice);
        Assert.Equal("classical", format);
        Assert.Equal("PROCESS-NAME,app\nDOMAIN,example.org", content);
        Assert.Equal("已导入 2 条规则，跳过 2 条 URL-REGEX", notice);
        var yaml = Imports.Read(false, "payload:\n  - 'URL-REGEX,foo'\n  - 'DOMAIN,example.org'", "classical", out notice);
        Assert.Equal("DOMAIN,example.org", yaml.Content);
        Assert.Equal("已导入 1 条规则，跳过 1 条 URL-REGEX", notice);
        Assert.Contains("第 5 行", Assert.Throws<InvalidDataException>(() =>
            Imports.Read(false, "\n# header\nURL-REGEX,test\n\nDOMAIN,example.org,DIRECT")).Message);
        Assert.Contains("第 3 行", Assert.Throws<InvalidDataException>(() =>
            Imports.Read(false, "payload:\n  - 'URL-REGEX,foo'\n  - 'DOMAIN,'")).Message);
        Assert.Contains("没有可用规则", Assert.Throws<InvalidDataException>(() =>
            Imports.Read(false, "URL-REGEX,foo")).Message);
        Assert.Throws<InvalidDataException>(() =>
            ProfileBuilder.Rules(new(Guid.NewGuid(), "本地", "URL-REGEX,foo"), "DIRECT"));
    }

    [Fact]
    public void BindExtendedMihomoConditionsWithoutSplittingTheirPayloads()
    {
        const string nested = "AND,((NETWORK,TCP),(OR,((DST-PORT,443),(NOT,((IN-TYPE,HTTP))))))";
        const string regex = @"DOMAIN-REGEX,^node[0-9]{1,3}\.example$";
        var (content, _) = Imports.Read(false, string.Join('\n', nested, regex,
            "IP-SUFFIX,::1/128,src,no-resolve", "PROCESS-PATH-WILDCARD,*/demo", "IN-PORT,8080",
            "OR,((DOMAIN,keep.example),(URL-REGEX,skip))"), "auto", out var notice);
        Assert.Equal("已导入 5 条规则，跳过 1 条 URL-REGEX", notice);
        var rules = ProfileBuilder.Rules(new(Guid.NewGuid(), "扩展", content), "Media");
        Assert.Equal([nested + ",Media", regex + ",Media", "IP-SUFFIX,::1/128,Media,src,no-resolve",
            "PROCESS-PATH-WILDCARD,*/demo,Media", "IN-PORT,8080,Media"], rules);
    }

    [Theory]
    [InlineData("MATCH,DIRECT")]
    [InlineData("DOMAIN,example.org,no-resolve")]
    [InlineData("IP-CIDR,192.0.2.0/24,DIRECT")]
    [InlineData("NOT,((NETWORK,TCP),(NETWORK,UDP))")]
    [InlineData("AND,((NETWORK,TCP),(DOMAIN,invalid)")]
    [InlineData("AND,((MATCH),(NETWORK,UDP))")]
    public void RejectMalformedConditionsEvenAlongsideUnsupportedRules(string invalid)
    {
        Assert.Contains("第 3 行", Assert.Throws<InvalidDataException>(() =>
            Imports.Read(false, "DOMAIN,ok.org\nURL-REGEX,foo\n" + invalid)).Message);
    }

    [Fact]
    public void Rules()
    {
        Assert.Equal(("DOMAIN-SUFFIX,example.org\nDOMAIN,test.org", "domain"),
            Imports.Read(false, "payload:\n  - '+.example.org'\n  - test.org"));
        Assert.Equal(("IP-CIDR6,2001:db8::/32", "ipcidr"), Imports.Read(false, "payload: ['2001:db8::/32']"));
        Assert.Equal("DOMAIN-WILDCARD,*.example.org", Imports.Read(false, "payload: ['*.example.org']").Content);
        Assert.Equal("IP-CIDR,192.0.2.0/24,DIRECT,no-resolve", Assert.Single(ProfileBuilder.Rules(
            new(Guid.NewGuid(), "rules", "IP-CIDR,192.0.2.0/24,no-resolve"), "DIRECT")));
    }

    [Theory]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://198.18.1.1/")]
    [InlineData("https://user:pass@localhost/")]
    public void LocalHttps(string url)
    {
        Assert.True(PublicHttp.ValidUrl(url));
        Assert.False(PublicHttp.ValidUrl(url.Replace("https:", "http:")));
    }
}
