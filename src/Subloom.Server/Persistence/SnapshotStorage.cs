using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Subloom.Server;

internal static class SnapshotStorage
{
    // 旧版本与小快照保持明文。前缀中的控制字符不能出现在合法的原始节点 YAML 中。
    private const string Marker = "\u001fbr:";
    internal static string Encode(string value)
    {
        if (value.Length < 4096 && !value.StartsWith(Marker, StringComparison.Ordinal)) return value;
        using var buffer = new MemoryStream();
        using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, true))
            stream.Write(Encoding.UTF8.GetBytes(value));
        return Marker + Convert.ToBase64String(buffer.ToArray());
    }

    internal static string Decode(string value)
    {
        if (!value.StartsWith(Marker, StringComparison.Ordinal)) return value;
        using var buffer = new MemoryStream(Convert.FromBase64String(value[Marker.Length..]));
        using var reader = new StreamReader(new BrotliStream(buffer, CompressionMode.Decompress));
        return reader.ReadToEnd();
    }

    internal static async Task<Snapshot> Save(SubloomDbContext db, Snapshot input)
    {
        var bytes = Encoding.UTF8.GetBytes(input.Content + "\0" + input.UserInfo);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var existing = await db.Snapshots.FirstOrDefaultAsync(s => s.ResourceId == input.ResourceId && s.Digest == digest);
        if (existing != null) return existing;
        return db.Snapshots.Add(input with { Digest = digest }).Entity;
    }
}
