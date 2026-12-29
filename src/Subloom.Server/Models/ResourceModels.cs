namespace Subloom.Server;

public record ResourceInput(string Name, string Content, string Prefix = "");
public record RemoteInput(string Name, string Url, string Prefix = "", string? UserAgent = null,
    string? Headers = null, Guid? AgentId = null, string? Cron = null, string Zone = "UTC", string Format = "auto",
    Guid? MirrorId = null);

// 批量编辑只提交勾选的字段。省略时保留原值，空字符串表示清除。
public record RemotePatch(Guid[] Ids, bool Source, string? AgentId = null, string? MirrorId = null,
    string? Format = null, string? Cron = null, string? Zone = null, string? UserAgent = null, bool? Enabled = null);
