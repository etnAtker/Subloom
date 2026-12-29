using System.Text;
using Subloom.Core;
using Subloom.Contracts;
using Xunit;

namespace Subloom.Tests;

public class ImportTests
{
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
