# Subloom

Subloom 将本地或远程节点和规则碎片编排成 YAML 配置，通过独立的设备链接分发。管理端和 API 由同一个 .NET 服务提供，可选用 Agent 在另一台机器上拉取上游内容。

## 用 Docker 启动

在支持 Linux 容器的主机上运行以下命令。

```sh
docker run -d --name subloom --restart unless-stopped -p 127.0.0.1:8080:8080 -v subloom-data:/data ghcr.io/etnatker/subloom:v0.1.0-rc.1 server
```

打开 [管理端](http://127.0.0.1:8080) 创建管理员。数据保存在 `subloom-data` 卷中。使用 Compose 或部署 Agent 见 [GHCR 镜像启动指南](docs/how-to/ghcr.md)。也可以下载 [Release 压缩包](https://github.com/etnAtker/Subloom/releases)并按[部署指南](docs/operations.md)启动。

## 从源码启动

从源码启动需准备 PowerShell 7、符合 [global.json](global.json) 的 .NET 10 SDK、Node.js 22 和 Bun 1.2.23。在仓库根目录运行以下命令。

```powershell
./run.ps1
```

打开 [管理端](http://127.0.0.1:5180)，创建管理员。脚本每次发布都会清空 `dist/`，默认数据保存在仓库根目录的 `data/`。只构建用 `./build.ps1`。

## 文档

- [在本机发布第一条订阅](docs/tutorial/first-subscription.md)
- [部署、接入 Agent 与备份恢复](docs/operations.md)
- [功能清单](docs/reference/features.md) · [运行参数](docs/reference/runtime.md) · [兼容性](docs/compatibility.md)
- [完整文档目录](docs/README.md)

## 许可

本项目使用 [MIT + NO CLAUDE License（MITNC-1.0）](LICENSE)，含额外使用限制。依赖许可见[第三方声明](THIRD-PARTY-NOTICES.txt)。
