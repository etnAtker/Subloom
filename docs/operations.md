# 部署、接入 Agent 与恢复数据

[文档目录](README.md) · [运行参数](reference/runtime.md) · [排错](how-to/troubleshooting.md)

一套实例只运行一个 Server。它提供网页、API 和订阅下载，管理 SQLite 数据。只有需要从另一台机器访问上游时才需要部署 Agent。以下命令使用 PowerShell 7，在仓库根目录运行。

## 从 GitHub Release 启动

在仓库的 Releases 页面选择与运行环境匹配的 `Subloom-<版本>-<平台>.zip`。Windows 可选 `win-x64` 和 `win-arm64`，使用 glibc 的 Linux 可选 `linux-x64` 和 `linux-arm64`。每份包都包含 Server、Agent、管理端、依赖和许可文件。安装对应架构的 ASP.NET Core 10 运行时后即可使用，无需 SDK、Node.js 或 Bun。

把 ZIP 解压到空的 `dist/` 目录，在它的上级目录执行以下命令。第一条输出应包括 `Microsoft.AspNetCore.App 10.x`。

```powershell
dotnet --list-runtimes
dotnet ./dist/Subloom.Host.dll server --urls http://127.0.0.1:5180
```

## 从源码构建并启动

按[入门教程](tutorial/first-subscription.md)准备构建环境。先停止占用 `dist/` 的旧进程，再运行以下命令。

```powershell
./build.ps1
dotnet ./dist/Subloom.Host.dll server --urls http://127.0.0.1:5180
```

可将整个 `dist/` 部署到装有 .NET 10 ASP.NET Core 运行时的机器，保留 `wwwroot/`、配置文件和依赖。首次启动前确认数据目录可写。目录名为 `dist` 时数据默认在它的同级 `data/`。更名或移至其他位置时，建议用 `DATA_DIR` 指定发布目录以外的绝对路径。

在 [本机管理端](http://127.0.0.1:5180) 创建管理员后再开放外部入口。按 `Ctrl+C` 停止。仅重启时直接运行第二条命令。

## 用 Docker Compose 启动

[镜像](../Dockerfile)包含两种启动模式。镜像采用 Chiseled Extra，保留时区和 ICU 数据，没有交互式 Shell。查看日志使用 `docker compose logs`，导出文件使用 `docker compose cp`。

无需克隆仓库的启动方式见 [GHCR 镜像启动指南](how-to/ghcr.md)。已有仓库时可直接使用下面的命令。Docker 会为 Linux AMD64 或 ARM64 选择相应镜像。

```powershell
$env:SUBLOOM_IMAGE = 'ghcr.io/etnatker/subloom:v0.1.0-rc.1'
docker compose -p subloom-server -f deploy/server.compose.yaml pull
docker compose -p subloom-server -f deploy/server.compose.yaml up -d
```

首次正式发布后，`latest` 才可用于跟随正式版本。需要固定版本时使用具体版本标签。预发布镜像使用完整的预发布标签。Agent 与 Server 建议指定相同版本。

也可以在仓库根目录构建本地镜像，校验 [Server 配置](../deploy/server.compose.yaml)并启动。

```powershell
docker build -t subloom:local .
$env:SUBLOOM_IMAGE = 'subloom:local'
docker compose -p subloom-server -f deploy/server.compose.yaml config --quiet
docker compose -p subloom-server -f deploy/server.compose.yaml up -d
docker compose -p subloom-server -f deploy/server.compose.yaml logs --tail 50 server
```

打开 [容器管理端](http://127.0.0.1:8080)，先完成初始化。容器以非特权用户运行，用命名卷 `subloom-data` 挂载 `/data`。使用宿主机目录替换卷时，确认容器用户可读写。默认只在宿主机回环地址发布端口。

固定使用同一个项目名。更换 `-p` 可能让 Compose 使用新的空卷。两个 Compose 文件的重启策略都是 `unless-stopped`。可用 `docker compose -p subloom-server -f deploy/server.compose.yaml stop` 停止服务。保留数据时不要删除卷。

## 对外提供 HTTPS 访问

1. 在域名根路径反向代理整个站点，包括静态资源、`/api/`、`/sub/` 和 `/hub/agent`。保留 Host 和 Authorization，支持 WebSocket 升级。代理日志应隐藏订阅路径中的令牌。
2. 让入口代理覆盖来自外部的同名请求头，写入可信的 `X-Forwarded-For` 和 `X-Forwarded-Proto`。把 Server 实际看到的直连代理 IP 写入 `TRUSTED_PROXIES`。容器内看到的地址可能与宿主机不同。重启进程或重新执行 Compose 的 `up -d`。
3. 通过最终域名登录，从“配置 → 分发”复制订阅链接。在另一台设备验证域名、下载结果和访问记录里的来源地址。链接的域名取自浏览器地址栏，详见[分发指南](how-to/sharing.md)。

## 从另一台机器拉取

管理员进入“系统 → 订阅拉取出口”，填写可辨认的名称，点“创建 Agent”。立即保管显示的令牌。每个出口使用独立凭据，令牌只显示一次。Agent 主动发起连接，无需开放入站端口或挂载数据卷。示例地址需改成 Agent 可达的 Server 地址。

```powershell
$env:SERVER_URL = 'https://subloom.example.org'
$env:AGENT_TOKEN = Read-Host 'Agent 令牌' -MaskInput
dotnet ./dist/Subloom.Host.dll agent
```

若使用容器，先在 Agent 主机准备相同镜像并设置上述两个变量。下面以本地镜像为例，使用 GHCR 时将 `SUBLOOM_IMAGE` 换成同一版本的镜像地址，然后启动 [Agent 服务](../deploy/agent.compose.yaml)。单独使用一个项目名使它与同目录的 Server 配置互不干扰。

```powershell
$env:SUBLOOM_IMAGE = 'subloom:local'
docker compose -p subloom-agent -f deploy/agent.compose.yaml config --quiet
docker compose -p subloom-agent -f deploy/agent.compose.yaml up -d
docker compose -p subloom-agent -f deploy/agent.compose.yaml logs --tail 50 agent
```

> 两个 Compose 项目默认使用不同网络。Agent 容器的 `127.0.0.1` 指向它自己。实际部署请使用从容器内可达的 Server 域名。跨主机时，还要把镜像装载到目标主机或从有权限的镜像仓库拉取。

- 在系统页点“测试连接”，确认在线后到远程资源的“拉取出口”选择它，保存并手动刷新。连接测试只检查 Server 与 Agent 的通信。
- 同一凭据的新连接会取代旧连接。禁用或轮换凭据会断开当前出口。轮换后使用新令牌重新启动进程。容器部署需更新环境变量并再次执行 `up -d` 以重建容器。不要把令牌写入仓库。
- 出口离线不会改用 Server。连接条件、HTTP 例外和超时见[运行参数](reference/runtime.md)。拉取失败时查看[任务与日志](how-to/troubleshooting.md)。

## 备份与升级

1. 管理员在“系统”点“备份数据库”。Server 使用 SQLite 在线备份，文件写在 `DATA_DIR/backups/`，页面显示文件名。将它与同实例的 `keys/` 分别复制到受保护的存储。容器部署可按下方命令导出。
2. 记录当前程序或镜像、数据路径和运行参数。备份文件包含节点凭据、链接和授权，不随自动清理删除。
3. 停止旧 Server，使用原数据目录启动新版本。启动时自动执行数据库迁移，等待启动完成。检查管理员登录、当前发布版、订阅下载和 Agent 在线状态。
4. 在“系统 → 数据保留”设置各类保存份数或天数。点“立即清理”会删除超过范围且未受保护的记录。先确认[保留范围](reference/runtime.md)。

在 Docker 宿主机的仓库根目录执行以下命令。请事先准备好仓库以外的空目录，确认当前账户有写入权限。

```powershell
$backupPath = Read-Host '外部备份目录的绝对路径'
docker compose -p subloom-server -f deploy/server.compose.yaml cp server:/data/backups (Join-Path $backupPath 'backups')
docker compose -p subloom-server -f deploy/server.compose.yaml cp server:/data/keys (Join-Path $backupPath 'keys')
```

## 从备份恢复

1. 暂停外部访问，停止 Server，保留原目录或原卷。准备空的可写目录或新卷。
2. 把所选备份复制到新目录，命名为 `subloom.db`。恢复对应的 `keys/` 子目录。不要带入旧库的 `-wal` 或 `-shm` 文件。
3. 将 `DATA_DIR` 指向新目录，或把新卷挂到 `/data`。用兼容的程序版本启动。确认看到登录页。若要求重新创建管理员，先检查路径和卷。
4. 登录后核对已发布配置，用原链接下载，检查节点、规则和 ETag。**恢复会让备份时仍有效的凭据和授权重新生效**。核对用户、Agent、共享授权和已吊销的设备链接，再恢复外部访问。

文件与表的关系见[数据存储](reference/database.md)。
