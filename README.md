# Subloom

Subloom 将本地或远程节点和规则碎片编排成 YAML 配置，通过独立的设备链接分发。管理端和 API 由同一个 .NET 服务提供，可选用 Agent 在另一台机器上拉取上游内容。

## 用 Docker Compose 启动

在支持 Linux 容器的主机上新建一个空目录，将以下内容保存为 `compose.yaml`。

```yaml
services:
  server:
    image: ghcr.io/etnatker/subloom:latest
    volumes:
      - ./data:/data
    ports:
      - "8080:8080"
    restart: unless-stopped
```

`latest` 跟随最近一次发布，包含预发布版。`stable` 只跟随正式版。如果[镜像仓库](https://github.com/etnAtker/Subloom/pkgs/container/subloom)中没有所选标签，请将 `image` 设为已发布的具体版本，例如 `ghcr.io/etnatker/subloom:v0.1.0-rc.1`。

端口 `8080` 对宿主机所有网络接口开放。请先限制访问范围，确保只有你能初始化管理员。公网访问请通过 [HTTPS 反向代理](docs/operations.md#对外提供-https-访问)。

在该目录启动服务。使用常规 Linux Docker 时，先执行 `sudo install -d -m 700 -o 1654 ./data`，让容器用户可以写入数据。使用 Docker Desktop 时可直接启动。

```sh
docker compose up -d
```

打开 [管理端](http://127.0.0.1:8080) 创建管理员。数据库、密钥、备份和日志保存在 `compose.yaml` 旁的 `./data`。远程访问、部署 Agent 和更新版本见 [GHCR 镜像启动指南](docs/how-to/ghcr.md)。

## 从源码启动

从源码启动需准备 PowerShell 7、符合 [global.json](global.json) 的 .NET 10 SDK、Node.js 22 和 Bun 1.2.23。在仓库根目录运行以下命令。

```powershell
./run.ps1
```

打开 [管理端](http://127.0.0.1:5180)，创建管理员。脚本每次发布都会清空 `dist/`，默认数据保存在仓库根目录的 `data/`。只构建用 `./build.ps1`。

## 文档

- [Release 压缩包](https://github.com/etnAtker/Subloom/releases) · [安装说明](docs/operations.md#从-github-release-启动)
- [在本机发布第一条订阅](docs/tutorial/first-subscription.md)
- [部署、接入 Agent 与备份恢复](docs/operations.md)
- [功能清单](docs/reference/features.md) · [运行参数](docs/reference/runtime.md) · [兼容性](docs/compatibility.md)
- [完整文档目录](docs/README.md)

## 许可

本项目使用 [MIT + NO CLAUDE License（MITNC-1.0）](LICENSE)，含额外使用限制。依赖许可见[第三方声明](THIRD-PARTY-NOTICES.txt)。
