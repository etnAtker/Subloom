using System.Reflection;

namespace Subloom.Contracts;

public static class BuildVersion
{
    public static string Informational { get; } = typeof(BuildVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public static string Display { get; } = Format(Informational);

    internal static string Format(string informational)
    {
        var parts = informational.Split('+', 2);
        if (parts is ["0.0.0-dev", var revision])
            return parts[0] + "+" + revision[..Math.Min(7, revision.Length)];
        return parts[0];
    }
}
