using System.Net;

namespace Subloom.Contracts;

public record Registration(int Protocol, string Version, int Capacity)
{
    public const int Current = 2;
    private static readonly IPNetwork[] LocalNetworks = new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7" }
        .Select(IPNetwork.Parse).ToArray();

    public static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return IPAddress.IsLoopback(ip) || LocalNetworks.Any(n => n.Contains(ip));
    }
}
