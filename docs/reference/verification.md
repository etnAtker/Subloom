# 示例和验证范围

[文档目录](../README.md) · [复现检查](../how-to/development.md)

验证环境为 Windows、PowerShell 7、.NET SDK 10.0.405、Node.js 22.19.0、Bun 1.2.23、Microsoft Edge、Docker Engine 28.0.4 和 Docker Compose 2.34.0。使用独立工作副本、空数据库、测试凭据和临时容器。

## 已验证

从受版本控制的文件建立干净副本，按锁文件安装依赖，运行后端测试、前端静态检查与单测、`./build.ps1` 和 Edge 端到端测试。用教程 YAML 和混合大小写的兜底规则验证发布与下载。对照开发环境 OpenAPI 逐项核查接口表，并比较重新生成的前端类型。Linux x64 源码镜像通过 Server 和 Agent 冒烟测试。

### 专项验证记录

下表也保留以往针对部署、恢复和跨平台打包的专项验证结果。

| 范围 | 结果 |
| --- | --- |
| 依赖、编译和启动 | 锁定安装、`dotnet tool restore`、`./build.ps1`、`./run.ps1` 和 DLL 启动通过 |
| [首次发布](../tutorial/first-subscription.md) | 使用教程中的 YAML 初始化管理员、建源、按来源建集合、加入 PROXY、添加 MATCH、预览、发布、建链接。下载返回 200，`If-None-Match` 列表中包含当前 ETag 时返回 304，吊销后返回 404 |
| [PowerShell 会话](../how-to/api.md) | 测试凭据替代交互输入，登录、刷新防伪令牌、预览和退出成功 |
| 输入示例 | [覆写](profile.md)和[本地规则](../compatibility.md)通过预览接口检查。使用 Cronos 核对[更新计划](resources.md#定时拉取)的间隔、每周多选、闰年月底和缺少指定日期的月份 |
| 后端 | Windows 下 `dotnet test -c Release` 通过 79 项，覆盖版本显示、登录后的 Server 版本、Agent 注册版本、按配置防抖、信息节点顺序、订阅名称与更新间隔、服务层资源权限、吊销链接清理、批量编辑、拉取期间修改设置、重连与离线结果交错、多值 ETag 条件请求、混合大小写的 MATCH、共享依赖撤权、规则过滤、原始行号、导入提示、快照保留、订阅拉取的 User-Agent 优先级、出口排队、任务查询、部分节点预览、撤权草稿和反代客户端 IP。EF Core 检查未发现待迁移的模型差异。独立测试库完成 8 次迁移，SQLite 完整性和外键检查通过 |
| 前端 | 模板和 ESLint、类型检查通过，Vitest 通过 22 项，覆盖全量与局部刷新乱序。Edge 端到端测试通过 21 项，包括保存期间继续输入、草稿变更取消预览、侧栏版本显示、长侧栏独立滚动、置顶置底、计划切换时的字段宽度、跨搜索结果选择和镜像部分匹配 |
| 开发模式 | 后端 5080 与 Vite 联调，首页和代理会话请求均为 200。重新生成的 `api.d.ts` 与仓库文件一致 |
| 数据恢复 | 在线备份与对应密钥恢复至独立目录。重新登录成功，原链接返回 200，正文可找到教程节点。SQLite 完整性和外键检查通过 |
| 容器 | 两份 Compose 配置均通过 `config --quiet`，README 示例与 Server 文件一致。使用 `v0.1.0-rc.1` 在 Docker Desktop 验证目录挂载、容器重建后登录和 Agent 连通。未在原生 Linux 主机验证目录权限命令 |
| 版本传递 | 本地验证正式、预发布和非发布标签的识别。用示例版本 `1.2.3` 生成四个平台的 ZIP，校验产品版本并验证标签不符时打包失败。用 `1.2.3-rc.1` 从源码构建 Linux x64 镜像，验证 Server 与 Agent 上报版本一致 |
| 发布压缩包 | Linux SDK 环境生成 Linux、Windows 各自的 x64 和 ARM64 ZIP。核对四份包的 SQLite 原生库架构、许可和管理端内容。Windows 本机打包的 win-x64 ZIP 解压后通过 13 项 Edge 测试 |
| 镜像 | Buildx 导出包含 `linux/amd64` 和 `linux/arm64` 的 OCI 镜像索引。Linux x64 通过从源码及从 ZIP 构建的容器冒烟测试 |
| 标签 | `actionlint` 静态检查通过。验证正式标签、预发布标签及非发布标签分流。用临时本地仓库验证分支与附注标签的原子推送 |
| Agent | 冒烟测试共享 Server 网络命名空间。Compose 验证另将 Agent 接入测试 Server 的 Docker 网络，使用容器私网 IP，确认上线和连接测试成功。两个独立的 Compose 项目需要另行确保网络可达 |

## 自动化测试的边界

- [导入](../../tests/Subloom.Tests/ImportTests.cs)、[节点选择](../../tests/Subloom.Tests/SelectionTests.cs)和[构建](../../tests/Subloom.Tests/BuildTests.cs)检查解析和输出，未调用外部代理内核。
- [远程更新](../../tests/Subloom.Tests/RemoteTests.cs)、[镜像](../../tests/Subloom.Tests/MirrorTests.cs)及 [Agent 测试](../../tests/Subloom.Tests/AgentTests.cs)使用受控环境验证请求、失败保留和连接行为。
- [业务服务](../../tests/Subloom.Tests/ServiceTests.cs)、[迁移](../../tests/Subloom.Tests/MigrationTests.cs)、[账户](../../tests/Subloom.Tests/AccountTests.cs)、[共享](../../tests/Subloom.Tests/SharingTests.cs)、[资源](../../tests/Subloom.Tests/LibraryTests.cs)和[日志](../../tests/Subloom.Tests/LoggingTests.cs)覆盖相应服务逻辑。
- [浏览器测试](../../web/e2e/local.spec.ts)覆盖发布、前缀变更、链接吊销和删除、批量操作、共享等场景。接口索引与本机 OpenAPI 对照，逐项匹配 74 个方法与路径组合。并未逐项人工发送所有请求。

## 未验证

- 示例域名、节点和镜像均为占位内容。没有使用真实订阅商、第三方镜像或实际家庭出口，未等待示例计划在指定时刻执行。
- 未在 Mihomo、Stash 等客户端实测协议、测速、链式代理、DNS 或流量展示。结构校验通过不代表真实网络可用。
- 未测试公网 HTTPS 反向代理、跨主机防火墙、真实移动设备、全新操作系统的工具链安装或所有可选日志级别。
- ARM64 在本机 QEMU 默认设置下出现运行时异常。仅在模拟测试中关闭 .NET 分层编译后，Server 和 Agent 冒烟测试通过。镜像保留默认设置。Linux ARM64 需由发布工作流在原生机器验证，Windows ARM64 未实机测试。
- 本地验证不包含托管运行器、GHCR 推送和 Release 发布。各版本的发布结果见 [GitHub Actions](https://github.com/etnAtker/Subloom/actions)。自动修复和格式化命令会改写源文件，不属于只读验证。
