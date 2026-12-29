# 用 GHCR 镜像启动

使用支持 Linux 容器的 Docker，可直接部署到 AMD64 或 ARM64 主机，无需安装 .NET、Node.js 或 Bun。Server 和 Agent 使用同一份[镜像](https://github.com/users/etnAtker/packages/container/package/subloom)。

以下命令固定使用预发布版 `v0.1.0-rc.1`。选择其他[已发布版本](https://github.com/etnAtker/Subloom/releases)时，请一并替换镜像标签和 Compose 文件下载地址中的版本号。预发布版不会更新 `latest`。

## 启动 Server

以下两种方式任选一种。它们默认使用不同的数据卷。已有实例请沿用原来的启动方式和卷名。

### 使用 Docker

```sh
docker pull ghcr.io/etnatker/subloom:v0.1.0-rc.1
docker run -d --name subloom --restart unless-stopped -p 127.0.0.1:8080:8080 -v subloom-data:/data ghcr.io/etnatker/subloom:v0.1.0-rc.1 server
docker logs --tail 50 subloom
```

服务数据、密钥和日志保存在 `subloom-data` 卷。使用 `docker stop subloom` 停止服务，使用 `docker start subloom` 启动已有容器。

### 使用 Docker Compose

在空目录下载[部署文件](../../deploy/server.compose.yaml)。以下命令使用 Bash。若使用 PowerShell 7，请把第一行的 `curl` 换成 `curl.exe`（Windows），把第二行换成 `$env:SUBLOOM_IMAGE = 'ghcr.io/etnatker/subloom:v0.1.0-rc.1'`。

```bash
curl -fL https://raw.githubusercontent.com/etnAtker/Subloom/v0.1.0-rc.1/deploy/server.compose.yaml -o server.compose.yaml
export SUBLOOM_IMAGE=ghcr.io/etnatker/subloom:v0.1.0-rc.1
docker compose -p subloom-server -f server.compose.yaml pull
docker compose -p subloom-server -f server.compose.yaml up -d
docker compose -p subloom-server -f server.compose.yaml logs --tail 50 server
```

后续操作请在同一目录使用相同的项目名 `subloom-server`，以便复用 `subloom-server_subloom-data` 卷。新终端需要重新设置 `SUBLOOM_IMAGE`，也可以将 `SUBLOOM_IMAGE=ghcr.io/etnatker/subloom:v0.1.0-rc.1` 写入同目录的 `.env`。

## 首次登录

在 Docker 主机打开 [管理端](http://127.0.0.1:8080)，创建管理员，再按[入门教程](../tutorial/first-subscription.md)创建订阅。教程中本机启动的 `5180` 端口在这里对应 `8080`。

默认端口只对宿主机开放。远程部署时可在自己的电脑执行 `ssh -L 8080:127.0.0.1:8080 user@host`，将 `user@host` 换成实际 SSH 账号和主机，保持连接并打开上面的地址。初始化后按[部署指南](../operations.md#对外提供-https-访问)配置 HTTPS，再通过对外域名登录并复制订阅链接。

## 可选的 Agent

需要通过另一台机器拉取内容时，在“系统 → 订阅拉取出口”创建 Agent。在另一台主机的 Bash 中执行以下命令，将域名替换成容器能访问的 Server 地址，按提示输入令牌。

```bash
read -rsp 'Agent 令牌: ' AGENT_TOKEN
export AGENT_TOKEN
docker run -d --name subloom-agent --restart unless-stopped -e SERVER_URL=https://subloom.example.org -e AGENT_TOKEN ghcr.io/etnatker/subloom:v0.1.0-rc.1 agent
unset AGENT_TOKEN
```

回到“订阅拉取出口”确认 Agent 在线并测试连接。Agent 无需映射端口。使用 PowerShell 或 Compose 时，参见[接入 Agent](../operations.md#从另一台机器拉取)。

## 更新版本

1. [备份数据库和密钥](../operations.md)。使用 `docker run` 部署时，可用 `docker cp subloom:/data/backups/. ./backups` 和 `docker cp subloom:/data/keys/. ./keys` 分别导出，妥善保管。
2. 使用 Docker 时，先用新标签执行 `docker pull`。成功后执行 `docker stop subloom` 和 `docker rm subloom`，再用原来的卷、端口和新标签执行上面的 `docker run`。
3. 使用 Compose 时，只需更新 `SUBLOOM_IMAGE` 并重新执行 `pull` 和 `up -d`。保留数据时不要执行 `down -v`。
4. 登录检查原有配置。若部署了 Agent，用同版本镜像重新创建 Agent 容器并确认连接。
