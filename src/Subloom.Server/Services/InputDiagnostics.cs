using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace Subloom.Server;

internal static class InputDiagnostics
{
    internal static bool InputError(Exception e) => e is InvalidDataException or YamlException or RegexParseException or RegexMatchTimeoutException;
    internal static Diagnostic Describe(Exception error, Guid? id = null) => error switch
    {
        YamlException e => new("invalid_yaml", $"YAML 第 {e.Start.Line} 行格式错误", id, "yaml", e.Start.Line),
        RegexParseException => new("invalid_regex", "正则表达式无效", id, "collections"),
        RegexMatchTimeoutException => new("regex_timeout", "正则匹配超时", id, "collections"),
        _ => new("invalid_input", error.Message, id)
    };
}
