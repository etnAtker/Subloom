# 用 PowerShell 登录和预览配置

[文档目录](../README.md) · [接口索引](../reference/api.md) · [配置结构](../reference/profile.md)

下面的请求面向已初始化的本机 Server 和 PowerShell 7。示例只读取当前账户的配置并预览第一份草稿。请用测试账户，避免在终端输出节点凭据。

## 保持会话

在同一终端执行两段命令。`Get-Credential` 提示你输入用户名和密码。第一个请求同时取得防伪 Cookie 和请求令牌。登录后身份改变，必须重新取得令牌。

```powershell
$root = 'http://127.0.0.1:5180'
$web = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
$session = Invoke-RestMethod "$root/api/auth/session" -WebSession $web
$cred = Get-Credential
$write = @{
    Method = 'Post'
    WebSession = $web
    ContentType = 'application/json'
    Headers = @{ 'X-CSRF' = $session.csrf }
}
$body = @{ name = $cred.UserName; password = $cred.GetNetworkCredential().Password } | ConvertTo-Json
Invoke-RestMethod "$root/api/auth/login" @write -Body $body
Remove-Variable body, cred
$session = Invoke-RestMethod "$root/api/auth/session" -WebSession $web
$write.Headers['X-CSRF'] = $session.csrf
$session.user.name
```

## 预览和退出

`GET /api/profiles` 只列出自己的配置。预览接口接收 `document`，请保留数组和嵌套层级。示例仅显示返回文本的长度。

```powershell
$profiles = Invoke-RestMethod "$root/api/profiles" -WebSession $web
if ($profiles.Count -gt 0) {
    $document = $profiles[0].document | ConvertTo-Json -Depth 64
    $yaml = Invoke-RestMethod "$root/api/profiles/preview" @write -Body $document
    $yaml.Length
}
Invoke-RestMethod "$root/api/auth/logout" @write -Body '{}'
```

空账户会跳过预览。草稿不符合构建条件时，预览返回 400。检查响应中的 `message`，修正草稿后再试。实际订阅下载使用单独的链接，无需这套管理会话。
