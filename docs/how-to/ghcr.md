# 用 GHCR 镜像启动

[GHCR 镜像](https://github.com/etnAtker/Subloom/pkgs/container/subloom)支持 Linux AMD64 和 ARM64，可匿名拉取。Server 和 Agent 使用同一个镜像，建议选择相同标签。

| 标签 | 用途 |
| --- | --- |
| `latest` | Compose 默认值，跟随最近一次发布，包含预发布版 |
| `stable` | 跟随最近一次正式发布，适合只使用正式版的实例 |
| `v0.1.0-rc.5` 等版本号 | 固定到对应版本 |

部署前核对[可用标签](https://github.com/etnAtker/Subloom/pkgs/container/subloom/versions)。如果所选标签尚不可用，将 `image` 设为已发布的具体版本，例如 `ghcr.io/etnatker/subloom:v0.1.0-rc.5`。

## 用 Docker Compose 启动 Server

在空目录中将 [Server 配置](../../deploy/server.compose.yaml) 保存为 `compose.yaml`，也可以直接复制 [README 的示例](../../README.md#用-docker-compose-启动)。已克隆仓库时可按[部署指南](../operations.md#用-docker-compose-启动)直接使用仓库内的文件。

Server 将数据库、密钥、备份和日志写入 `compose.yaml` 旁的 `./data`。镜像中的 `app` 用户 UID 为 `1654`。使用常规 Linux Docker 时，在首次启动前运行 `sudo install -d -m 700 -o 1654 ./data`。Docker Desktop 可直接启动。若启用了用户命名空间映射，请按映射后的宿主机 UID 授予写权限。

端口 `8080` 通过宿主机所有网络接口发布。首次启动前限制访问来源，避免其他人抢先创建管理员。在 `compose.yaml` 所在目录执行以下命令。

```sh
docker compose up -d
docker compose logs --tail 50 server
```

用 `docker compose stop` 停止服务，`docker compose start` 再次启动。`docker compose down` 会移除容器和项目网络，保留宿主机上的 `./data`。

### 仅使用 Docker

如果不使用 Compose，按上文准备好 `./data` 后，在 Bash 或 PowerShell 7 中运行以下命令。同一数据目录只运行一个 Server。

```sh
docker run -d --name subloom --restart unless-stopped -p 8080:8080 -v "${PWD}/data:/data" ghcr.io/etnatker/subloom:latest server
docker logs --tail 50 subloom
```

## 首次登录

在 Docker 主机打开 [管理端](http://127.0.0.1:8080)，创建管理员，再按[入门教程](../tutorial/first-subscription.md)创建订阅。教程中本机启动的 `5180` 端口在这里对应 `8080`。

远程访问请按[部署指南](../operations.md#对外提供-https-访问)配置 HTTPS，并限制后端端口只允许反向代理访问。通过对外域名登录后再复制订阅链接。

## 可选的 Agent

在“系统 → 订阅拉取出口”创建 Agent。在另一台主机的空目录将 [Agent 配置](../../deploy/agent.compose.yaml) 保存为 `compose.yaml`。在该目录用 Bash 执行以下命令，将域名替换成 Agent 能访问的 Server 地址，按提示输入令牌。

```bash
export SERVER_URL=https://subloom.example.org
read -rsp 'Agent 令牌: ' AGENT_TOKEN
export AGENT_TOKEN
docker compose up -d
unset AGENT_TOKEN
```

回到“订阅拉取出口”确认 Agent 在线并测试连接。Agent 无需挂载数据目录或映射端口。下次执行 Compose 命令前需再次设置这两个变量。PowerShell 示例见[接入 Agent](../operations.md#从另一台机器拉取)。

## 更新版本

1. [备份数据库和密钥](../operations.md#备份与升级)。使用默认挂载时，将 `./data/backups/` 下的备份和 `./data/keys/` 分别复制到受保护的存储。
2. 使用 Compose 时，选择目标标签并保留数据挂载路径。在原部署目录依次执行 `docker compose pull` 和 `docker compose up -d`。跟随 `latest` 或 `stable` 时无需改写文件，运行中的容器不会自动更新。
3. 使用 `docker run` 时，先用 `docker pull` 拉取目标镜像。成功后执行 `docker stop subloom` 和 `docker rm subloom`，再从原目录用目标镜像执行上面的 `docker run`。
4. 登录核对配置。若部署了 Agent，在 Agent 主机设置连接变量，核对镜像标签，依次执行 `docker compose pull` 和 `docker compose up -d`，确认出口在线。
5. [核对 Server 和 Agent 的运行版本](../operations.md#核对运行版本)。从 rc.4 升级时，参阅[订阅信息和更新间隔的变化](../operations.md#从-rc4-升级到-rc5)。
