# 运行参数

[文档目录](../README.md) · [部署与恢复](../operations.md) · [拉取设置](resources.md)

## 启动方式

命令在仓库根目录执行。`dotnet ./dist/Subloom.Host.dll` 的首个位置参数区分大小写。

| 入口 | 默认值和约束 |
| --- | --- |
| `server` | 启动管理端、接口、数据库迁移和后台任务。省略模式或首参数以 `-` 开头也进入此模式 |
| `agent` | 启动拉取出口，不监听管理端口。其他位置模式会报错 |
| `./run.ps1 -Urls 'http://127.0.0.1:5180'` | 先构建，再把 `-Urls` 传给 Server 的 `--urls`。示例为脚本默认值 |
| `--urls`、`ASPNETCORE_URLS` | ASP.NET Core 监听地址，可用分号分隔多个地址。脚本显式传入 `--urls`。直接运行 DLL 时项目未指定本机端口，请看启动日志 |
| `ASPNETCORE_HTTP_PORTS` | 镜像和 Server Compose 文件均设为 `8080`。Compose 通过 `8080:8080` 发布到宿主机所有网络接口。Agent 不启用 HTTP 监听 |
| `ASPNETCORE_ENVIRONMENT` | 未设置时通常为 `Production`。`Development` 额外开放 `/openapi/v1.json`，只在开发环境使用 |

开发和测试参数 `BROWSER_CHANNEL`、`-Image`、`SkipWebBuild` 以及前端命令见[开发指南](../how-to/development.md)。

## 数据和代理

Server 从应用配置读取下列键。文件位于 DLL 所在目录，环境变量可覆盖文件，命令行可传 `--DATA_DIR` 等配置键。

| 键 | 默认值 | 含义 |
| --- | --- | --- |
| `DATA_DIR` | DLL 所在目录名为 `dist` 时取其同级 `data`，其他情况取 DLL 下的 `data`。容器为 `/data` | SQLite、密钥、备份、文件日志的根目录。需要可写，建议用绝对路径。Agent 不使用此目录 |

Server 按最右一跳读取 `X-Forwarded-For` 和 `X-Forwarded-Proto`。请按[反向代理说明](../operations.md#对外提供-https-访问)限制后端端口的访问来源。

两个 Compose 文件的 `image` 默认为 `ghcr.io/etnatker/subloom:latest`。Server 把 Compose 文件所在目录下的 `./data` 挂载到容器内的 `/data`。调整宿主机存储位置时，只改 `volumes` 中冒号左侧的路径。

## 拉取出口

以下参数直接读取**进程环境变量**。更改后重启对应进程。Compose 中要把变量传入容器，单独设置宿主机同名变量未必生效。

| 环境变量 | 默认值 | 适用范围与约束 |
| --- | --- | --- |
| `SERVER_URL` | 无，必填 | Agent 连接的 Server 绝对地址。优先用 HTTPS。连接路径固定为根路径下的 `/hub/agent`，地址里的子路径不起作用 |
| `AGENT_TOKEN` | 无，必填 | Agent 的独立凭据，不可为空白。填原始值，不加 `Bearer ` |
| `FETCH_CAPACITY` | `4` | 两端。单个出口同时执行的请求数。每个 Agent 的有效并发取两端较小值，Server 自己的出口另计 |
| `FETCH_TIMEOUT` | `30` 秒 | 两端。Server 取得出口并发名额后开始计时，派发给 Agent 时设置截止时间。Agent 取剩余时间与本机超时的较小值 |
| `FETCH_MAX_BYTES` | `16777216` 字节（16 MiB） | 两端。限制解压后正文，取两端较小值。Server 的 SignalR 消息接收上限另加 65,536 字节 |
| `FETCH_REDIRECTS` | `5` | 两端。最多跟随的重定向次数，取两端较小值。`0` 表示不跟随重定向 |

`FETCH_REDIRECTS` 接受非负整数，其他三项要求正整数。未设置、格式错误或超出对应的 32 位有符号整数取值范围时，使用默认值。Agent Compose 文件把四项直接写成表中默认值，Server 文件未传入四项。

Agent 只允许对回环地址或直接写出的内网 IP 使用 HTTP。内网范围为 `10.0.0.0/8`、`172.16.0.0/12`、`192.168.0.0/16` 和 `fc00::/7`。Server 也会检查非 HTTPS 连接的来源。HTTP 会明文传送令牌和数据。这个例外只适用于 Agent 连接，资源上游必须用 HTTPS。

## 日志

[默认配置](../../src/Subloom.Host/appsettings.json) 使用 `Logs` 节。下表给出环境变量名。在 JSON 中去掉 `Logs__` 前缀，放入 `Logs` 对象。

| 环境变量 | 默认值 | 作用 |
| --- | --- | --- |
| `Logs__MinimumLevel` | `Information` | 两端的应用日志起始级别 |
| `Logs__ConsoleLevel` | `Information` | 控制台的额外门槛，不能放行已过滤的事件 |
| `Logs__FileSizeMiB` | `20` | Server 单文件大小，单位 MiB。按整数读取，建议用正数 |
| `Logs__RetentionDays` | `14` | Server 主日志保留天数 |
| `Logs__ErrorRetentionDays` | `30` | Server 错误日志保留天数 |

级别从低到高为 `Verbose`、`Debug`、`Information`、`Warning`、`Error` 和 `Fatal`。`Microsoft` 与 `System` 的起始级别为 `Warning`，`Microsoft.Hosting.Lifetime` 为 `Information`。文件保留期按整数天配置，使用正值。数据库中“0 表示永久保留”的规则不适用于文件。

Server 在 `logs/` 下按天和大小滚动。`subloom-日期.log` 接收通过级别过滤的事件，`error-日期.log` 另存 `Error` 及以上事件。滚动时按时间清理。Agent 只输出到控制台。日志行包含带时区的时间、级别、模块和消息。

## 数据保留

管理员在“系统 → 数据保留”设置。字段均为非负整数，`0` 表示这一项不按数量或时间清理。接口提交的 `id` 固定为 `1`。

| 界面 | 字段 | 默认值 | 单位 |
| --- | --- | --- | --- |
| 发布版本 | `revisions` | 50 | 每份配置 |
| 成功成品 | `builds` | 5 | 每份配置，跨版本计数 |
| 来源快照 | `sources` | 3 | 每个订阅源 |
| 规则快照 | `rulesets` | 2 | 每个规则碎片 |
| 日志天数 | `days` | 30 | 任务记录按结束时间，订阅访问记录按访问时间 |

Server 启动后每隔一天清理一次。管理员也可点“立即清理”。当前成品、已发布版本、保留成品依赖的版本与快照、资源当前快照都受保护。实际数量可超过设置值。已删除资源留下且不再引用的快照不按保留份数保留。数据库备份需另行管理。

实现见 [启动入口](../../src/Subloom.Host/Program.cs)、[日志](../../src/Subloom.Host/Diagnostics.cs)、[请求限制](../../src/Subloom.Contracts/Transport/Limits.cs)、[Agent](../../src/Subloom.Agent/AgentWorker.cs)、[Server 配置](../../src/Subloom.Server/ServerSetup.cs)和[清理任务](../../src/Subloom.Server/Background/MaintenanceWorker.cs)。
