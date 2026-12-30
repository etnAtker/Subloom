# 部署、接入 Agent 与恢复数据

[文档目录](README.md) · [运行参数](reference/runtime.md) · [排错](how-to/troubleshooting.md)

一套实例只运行一个 Server。它提供网页、API 和订阅下载，管理 SQLite 数据。只有需要从另一台机器访问上游时才需要部署 Agent。以下命令使用 PowerShell 7，在仓库根目录运行。

## 从 GitHub Release 启动

在仓库的 [Releases 页面](https://github.com/etnAtker/Subloom/releases)选择与运行环境匹配的 `Subloom-<版本>-<平台>.zip`。Windows 可选 `win-x64` 和 `win-arm64`，使用 glibc 的 Linux 可选 `linux-x64` 和 `linux-arm64`。每份包都包含 Server、Agent、管理端、依赖和许可文件。安装对应架构的 ASP.NET Core 10 运行时后即可使用，无需 SDK、Node.js 或 Bun。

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

无需克隆仓库时，按 [README](../README.md#用-docker-compose-启动) 保存 `compose.yaml` 并启动。已有仓库时，在仓库根目录使用 [Server 配置](../deploy/server.compose.yaml)。

Server 和 Agent 默认使用 `latest`，包括预发布版。选择其他版本见[镜像标签](how-to/ghcr.md)。端口 `8080` 对所有宿主机网络接口开放，首次启动前请限制访问来源。

宿主机的 `./data` 相对于 Compose 文件解析。因此以下命令会把 `deploy/data/` 挂载到容器内的 `/data`。首次使用常规 Linux Docker 时，先运行 `sudo install -d -m 700 -o 1654 ./deploy/data`。已有数据请先核对目录和写入权限。

```powershell
docker compose -p subloom-server -f deploy/server.compose.yaml up -d
docker compose -p subloom-server -f deploy/server.compose.yaml logs --tail 50 server
```

打开 [管理端](http://127.0.0.1:8080) 完成初始化。用 `docker compose -p subloom-server -f deploy/server.compose.yaml stop` 停止服务。两个 Compose 文件的重启策略都是 `unless-stopped`。

如需使用本地构建的镜像，执行 `docker build -t subloom:local .`，将部署副本中对应服务的 `image` 改为 `subloom:local`，再运行 `up -d`。移动 Server 配置文件时，请同时核对数据目录。

## 对外提供 HTTPS 访问

1. 在域名根路径反向代理整个站点，包括静态资源、`/api/`、`/sub/` 和 `/hub/agent`。保留 Host 和 Authorization，支持 WebSocket 升级。代理日志应隐藏订阅路径中的令牌。
2. 只允许反向代理访问后端端口。Server 读取 `X-Forwarded-For` 和 `X-Forwarded-Proto` 最右侧的一项，分别用于识别客户端 IP 和原始协议。能直接访问后端的客户端可以自行填写这两个头。直接面向客户端的 Nginx 应覆盖它们，在反代的 `location` 中加入以下指令。

   ```nginx
   proxy_set_header Host $http_host;
   proxy_set_header X-Forwarded-For $remote_addr;
   proxy_set_header X-Forwarded-Proto $scheme;
   ```

3. 通过最终域名登录，从“配置 → 分发”复制订阅链接。在另一台设备验证域名、下载结果和访问记录里的来源地址。链接的域名取自浏览器地址栏，详见[分发指南](how-to/sharing.md)。

## 核对运行版本

登录后在[侧栏底部](interface.md#切换页面和对象)查看 Server 版本。管理员可在“系统 → 订阅拉取出口”查看 Agent 最近上报的版本。例如使用 `v0.1.0` 的镜像或 ZIP 时，两处应显示 `0.1.0`。启动日志还会记录构建时可用的提交哈希。

离线出口保留上次注册的版本。升级 Agent 后，等待它重新连接再核对。旧版 Agent 可能仍显示 `1.0.0.0`，无法据此判断发布标签。连接兼容性由独立的[通信协议版本](../src/Subloom.Contracts/Registration.cs)决定。

## 从另一台机器拉取

管理员进入“系统 → 订阅拉取出口”，填写可辨认的名称，点“创建 Agent”。立即保管显示的令牌。每个出口使用独立凭据，令牌只显示一次。Agent 主动发起连接，无需开放入站端口或挂载数据卷。示例地址需改成 Agent 可达的 Server 地址。

```powershell
$env:SERVER_URL = 'https://subloom.example.org'
$env:AGENT_TOKEN = Read-Host 'Agent 令牌' -MaskInput
dotnet ./dist/Subloom.Host.dll agent
```

若使用容器，在 Agent 主机设置上面的 `SERVER_URL` 和 `AGENT_TOKEN`，跳过 `dotnet` 命令，直接启动 [Agent 服务](../deploy/agent.compose.yaml)。Server 和 Agent 的 `image` 应使用相同版本。

```powershell
docker compose -p subloom-agent -f deploy/agent.compose.yaml config --quiet
docker compose -p subloom-agent -f deploy/agent.compose.yaml up -d
docker compose -p subloom-agent -f deploy/agent.compose.yaml logs --tail 50 agent
```

> 两个 Compose 项目默认使用不同网络。Agent 容器的 `127.0.0.1` 指向它自己。实际部署请使用从容器内可达的 Server 域名。

- 在系统页点“测试连接”，确认在线后到远程资源的“拉取出口”选择它，保存并手动刷新。连接测试只检查 Server 与 Agent 的通信。
- 同一凭据的新连接会取代旧连接。禁用或轮换凭据会断开当前出口。轮换后使用新令牌重新启动进程。容器部署需更新环境变量并再次执行 `up -d` 以重建容器。不要把令牌写入仓库。
- 出口离线不会改用 Server。连接条件、HTTP 例外和超时见[运行参数](reference/runtime.md)。拉取失败时查看[任务与日志](how-to/troubleshooting.md)。

## 备份与升级

1. 管理员在“系统”点“备份数据库”。Server 使用 SQLite 在线备份，文件写在 `DATA_DIR/backups/`，页面显示文件名。将它与同实例的 `keys/` 分别复制到受保护的存储。容器部署可按下方命令导出。
2. 记录当前程序或镜像、数据路径和运行参数。备份文件包含节点凭据、链接和授权，不随自动清理删除。
3. 停止旧 Server，使用原数据目录启动新版本。容器部署见[更新镜像版本](how-to/ghcr.md#更新版本)。启动时自动执行数据库迁移，等待启动完成。检查管理员登录、当前发布版、订阅下载和 Agent 在线状态。
4. 在“系统 → 数据保留”设置各类保存份数或天数。点“立即清理”会删除超过范围且未受保护的记录。先确认[保留范围](reference/runtime.md)。

在 Docker 宿主机的仓库根目录执行以下命令。请事先准备好仓库以外的空目录，确认当前账户有写入权限。

```powershell
$backupPath = Read-Host '外部备份目录的绝对路径'
docker compose -p subloom-server -f deploy/server.compose.yaml cp server:/data/backups (Join-Path $backupPath 'backups')
docker compose -p subloom-server -f deploy/server.compose.yaml cp server:/data/keys (Join-Path $backupPath 'keys')
```

### 从 rc.5 升级到 0.1.0

从 `v0.1.0-rc.5` 升级到 `v0.1.0` 无需新增数据库迁移。按上文备份数据库和密钥，更新 Server 和 Agent 后[核对运行版本](#核对运行版本)。刷新已打开的管理页面，加载新版前端。

### 从 rc.4 升级到 rc.5

首次启动会给 `Builds` 表添加可空的 `UpdateIntervalHours` 列。旧成品不下发客户端更新间隔，原订阅链接继续有效。若需回退，使用升级前的数据库备份和对应密钥。

- **沿用原展示范围，更新信息节点格式**。在“配置 → 分发与历史”点“重新构建”。已有 YAML 成品不会在升级时自动改写。
- **改成按来源展示或设置客户端更新间隔**。在[基础设置 → 订阅信息](how-to/profiles.md#调整客户端看到的订阅信息)调整后点“保存并发布”。新配置默认按来源展示，已有配置保留原展示范围。
- **核对设备上的订阅名称**。下载响应不再自动追加 `.yaml`。若设备仍显示旧名称，检查[客户端设置和缓存](how-to/troubleshooting.md#设备拿不到最新配置)。

## 从备份恢复

1. 暂停外部访问，停止 Server，保留原目录或原卷。准备空的可写目录或新卷。
2. 把所选备份复制到新目录，命名为 `subloom.db`。恢复对应的 `keys/` 子目录。不要带入旧库的 `-wal` 或 `-shm` 文件。
3. 直接运行时将 `DATA_DIR` 指向新目录。使用 Compose 时将新目录挂到容器内的 `/data`。用兼容的程序版本启动。确认看到登录页。若要求重新创建管理员，先检查路径和卷。
4. 登录后核对已发布配置，用原链接下载，检查节点、规则和 ETag。**恢复会让备份时仍有效的凭据和授权重新生效**。核对用户、Agent、共享授权和已吊销的设备链接，再恢复外部访问。

文件与表的关系见[数据存储](reference/database.md)。
