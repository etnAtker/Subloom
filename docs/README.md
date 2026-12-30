# Subloom 中文文档

从本地节点生成第一份订阅，请从[快速入门](tutorial/first-subscription.md)开始。要查某个功能在哪、谁能使用，打开[功能清单](reference/features.md)。

## 快速入门

[在本机发布第一条订阅](tutorial/first-subscription.md)带你启动服务、创建管理员、编排本地节点、发布配置并检查设备链接。无需真实上游。

## 操作指南

| 我想…… | 阅读 |
| --- | --- |
| 一次导入多份订阅或规则，设置定时刷新和镜像 | [添加、批量导入和更新资源](how-to/resources.md) |
| 筛选节点、设置中转、为规则建组、发布或恢复配置 | [编排节点、策略和分流规则](how-to/profiles.md) |
| 给用户共享资源，给设备创建或吊销链接 | [管理账户、共享资源和分发订阅](how-to/sharing.md) |
| 直接拉取镜像、用 Docker 或 Compose 启动和更新 | [用 GHCR 镜像启动](how-to/ghcr.md) |
| 安装 Server 或 Agent、配置反向代理、备份与恢复 | [部署与维护](operations.md) |
| 查明更新失败、发布冲突或下载异常的原因 | [定位更新、发布和下载问题](how-to/troubleshooting.md) |
| 核对 Server 和 Agent 的运行版本、检查升级结果 | [运行版本](operations.md#核对运行版本) · [备份与升级](operations.md#备份与升级) |
| 在脚本里调用管理接口 | [用 PowerShell 登录和预览配置](how-to/api.md) |
| 在本地开发、运行测试或推送标签发布版本 | [开发与发布](how-to/development.md) |

## 参考手册

- [功能清单与实现入口](reference/features.md) · [界面操作与快捷键](interface.md)
- [启动参数、环境变量、日志和数据保留](reference/runtime.md)
- [资源表单、请求头、更新计划和镜像参数](reference/resources.md) · [节点和规则输入格式](compatibility.md)
- [配置字段、基础预设、覆写、策略和订阅信息](reference/profile.md)
- [HTTP 接口](reference/api.md) · [数据目录和 SQLite 结构](reference/database.md)
- [示例和验证范围](reference/verification.md)

## 原理说明

[从上游资源到设备订阅](explanation/lifecycle.md)解释 Server 与 Agent 如何协作、快照和发布版本如何决定成品，以及哪些情况下设备仍能取得上一次成功的配置。

## 维护者入口

[文档维护指南](agents/documentation.md) · [UI/UX 设计指南](agents/ui-ux.md) · [项目规约](../AGENTS.md)
