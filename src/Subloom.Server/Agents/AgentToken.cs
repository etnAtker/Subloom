using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Subloom.Server;

internal static class AgentToken
{
    internal static string Create() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    internal static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
