# 功能清单

[文档目录](../README.md) · [界面操作](../interface.md) · [验证范围](verification.md)

按使用目标查找入口。表中的“自己的”包括管理员自己创建的对象。管理员访问其他用户的业务资源也需要授权。

## 登录与日常管理

| 要完成的任务 | 入口及范围 | 说明 | 实现依据 |
| --- | --- | --- | --- |
| 初始化唯一管理员、登录、退出、普通用户改密 | 登录页、导航工具区 | [账户](../how-to/sharing.md) | [账户接口](../../src/Subloom.Server/Api/AccountEndpoints.cs) |
| 添加普通用户、改名、重置密码、强制注销、启停 | 管理员 → 用户 | [权限](../how-to/sharing.md) | [用户表单](../../web/src/features/users/UserView.vue) |
| 核对 Server 版本和 Agent 最近上报的版本 | 登录后侧栏、管理员 → 系统 | [运行版本](../operations.md#核对运行版本) · [构建版本号](../how-to/development.md#构建版本号) | [产品版本](../../src/Subloom.Contracts/BuildVersion.cs) · [出口注册](../../src/Subloom.Agent/AgentWorker.cs) |
| 查看数量、打开对象列表、检查异常和离线状态 | 概览 → 刷新状态 | [界面](../interface.md) | [概览](../../web/src/features/overview/OverviewView.vue) |
| 按对象、阶段和时间筛选，翻页查看更新和构建 | 任务，管理员可看所有任务 | [排错](../how-to/troubleshooting.md) | [任务筛选](../../web/src/features/tasks/TaskView.vue) · [记录列表](../../web/src/components/HistoryList.vue) |

## 节点和规则

| 要完成的任务 | 入口及范围 | 说明 | 实现依据 |
| --- | --- | --- | --- |
| 搜索、新建、编辑、连续添加、查看内容和复制全文 | 订阅源、规则碎片 | [资源操作](../how-to/resources.md) | [资源页](../../web/src/features/resources/ResourceView.vue) |
| 输入本地节点、调整前缀、导入远程 YAML、URI 或 Base64 | 订阅源 | [节点格式](../compatibility.md) | [导入器](../../src/Subloom.Core/Imports.cs) |
| 写原始条件、按类型逐行简写、使用快捷条件、指定远程格式 | 规则碎片 | [输入方式](resources.md) | [表单](../../web/src/features/resources/ResourceEditor.vue) |
| 批量创建远程资源或本地规则、解析名称、覆盖公共设置、重试失败项 | 批量添加 | [批量操作](../how-to/resources.md) | [批量表单](../../web/src/features/resources/BatchResources.vue) |
| 选择出口、计划、时区、User-Agent 和请求头 | 远程资源 | [拉取参数](resources.md) | [远程选项](../../web/src/features/resources/RemoteOptions.vue) |
| 单条或全部刷新、定时更新、重连补拉、查看识别结果、失败保留快照 | 自有远程资源、任务 | [更新原理](../explanation/lifecycle.md) | [更新服务](../../src/Subloom.Server/Services/Resources/ResourceUpdateService.cs) · [出口注册](../../src/Subloom.Server/Agents/AgentHub.cs) |
| 修改出口、计划、时区、User-Agent、启用状态及规则的镜像和格式 | 批量编辑 | [批量编辑](../how-to/resources.md#批量编辑远程资源) | [批量表单](../../web/src/features/resources/BatchEdit.vue)、[保存与拉取](../../src/Subloom.Server/Services/Resources/RemoteResourceService.cs) |
| 选择镜像、预览请求地址、批量设置或清除 | 远程规则碎片 | [镜像示例](../how-to/resources.md) | [镜像匹配](../../web/src/features/resources/mirror.ts) |
| 检查草稿与发布引用、禁用、启用和删除 | 自有资源 → 更多操作 | [删除条件](../how-to/resources.md) | [资源接口](../../src/Subloom.Server/Api/ResourceEndpoints.cs) |
| 授权或撤销资源、独立复制可见规则碎片 | 共享管理、复制规则碎片 | [复制范围](../how-to/sharing.md) | [共享服务](../../src/Subloom.Server/Services/Sharing/SharingService.cs) |

## 编排与交付

| 要完成的任务 | 入口及范围 | 说明 | 实现依据 |
| --- | --- | --- | --- |
| 创建、命名、检查状态、编辑或删除配置 | 配置列表 | [配置操作](../how-to/profiles.md) | [配置页](../../web/src/features/profiles/ProfileStudio.vue) |
| 勾选来源、恢复基础预设、合并和删改 YAML | 基础设置 | [覆写](profile.md) | [YAML 合并](../../src/Subloom.Core/YamlConfig.cs) |
| 缩进、注释、格式化、撤销、定位语法错误和全屏编辑 | 节点、基础和覆写 YAML | [快捷键](../interface.md) | [编辑器](../../web/src/components/YamlEditor.vue) |
| 下发客户端更新间隔、合并流量头，按汇总、来源或两者显示订阅信息 | 基础设置 | [信息字段](profile.md#订阅信息) | [信息设置](../../web/src/features/profiles/InfoSettings.vue) · [统计](../../src/Subloom.Core/SubscriptionInfo.cs) |
| 独立滚动集合和代理组列表，拖动、置顶或置底代理组、成员和规则 | 节点集合、代理组、分流规则 | [排序操作](../interface.md#选择排序和预览) | [排序按钮](../../web/src/features/profiles/OrderButtons.vue) · [拖动](../../web/src/components/SortList.vue) |
| 组合来源、集合和精确节点，正则及协议筛选、预览匹配 | 节点集合 | [选择规则](profile.md) | [节点选择](../../src/Subloom.Core/NodeSelection.cs) |
| 按来源补齐集合、按未关联碎片建组并指定初始成员 | 节点集合、代理组 | [批量编排](../how-to/profiles.md) | [创建逻辑](../../web/src/features/profiles/profileSetup.ts) |
| 搜索候选项、排列组和成员、配置中转组和落地集合 | 节点集合、代理组 | [Dialer](../how-to/profiles.md) | [编排区](../../web/src/features/profiles/nodes/NodeWorkspace.vue) |
| 手动选择、延迟测试、故障转移、负载均衡 | 代理组 → 策略 | [参数](profile.md) | [策略表单](../../web/src/features/profiles/nodes/GroupOptions.vue) |
| 关联或新建碎片、更改目标、预览、排序、添加 MATCH | 代理组、分流规则 | [规则顺序](../how-to/profiles.md) | [规则页](../../web/src/features/profiles/ProfileRules.vue) · [绑定顺序](../../web/src/features/profiles/order.ts) |
| 预览 YAML、保存草稿、查看诊断、发布 | 编辑页操作栏 | [发布语义](../explanation/lifecycle.md) | [发布接口](../../src/Subloom.Server/Api/ProfileEndpoints.cs) |
| 查看发布和构建历史、检查快照、恢复草稿、手动重建或合并自动重建 | 分发与历史、后台任务 | [版本与成品](../explanation/lifecycle.md) | [历史](../../src/Subloom.Server/Api/ProfileEndpoints.cs) · [调度](../../src/Subloom.Server/Background/UpdateScheduler.cs) · [重建](../../src/Subloom.Server/Services/Profiles/ProfileBuildService.cs) |
| 创建、显示、复制和吊销链接，查看访问记录、删除已吊销链接 | 配置列表或分发与历史 → 分发 | [设备链接](../how-to/sharing.md) | [分发抽屉](../../web/src/features/distribution/DistributionDrawer.vue) |
| 用令牌下载成品，读取订阅名，按 ETag 检查更新 | 客户端访问 `/sub/{token}` | [响应头](api.md#订阅响应头) · [状态码](../explanation/lifecycle.md#设备请求如何判定) | [下载](../../src/Subloom.Server/Api/DistributionEndpoints.cs) |
| 批量共享、查看配置依赖、转为手动授权、批量撤销 | 共享管理 | [授权](../how-to/sharing.md) | [授权表单](../../web/src/features/sharing/SharePanel.vue) |
| 为获授权的发布版创建独立链接或复制为私有草稿 | 分发与历史、共享给我 | [副本](../how-to/sharing.md) | [复制](../../src/Subloom.Server/Services/Sharing/SharingService.cs) |

## 运维与集成

| 要完成的任务 | 入口及范围 | 说明 | 实现依据 |
| --- | --- | --- | --- |
| 配置出口、测试连接、查看版本和延迟、启停或轮换凭据 | 管理员 → 系统 → 订阅拉取出口 | [接入 Agent](../operations.md) | [出口](../../src/Subloom.Server/Services/Agents/AgentService.cs) |
| 创建和测试前缀、查看影响数量、修改或删除镜像 | 管理员 → 系统 → 镜像加速 | [镜像约束](resources.md) | [镜像管理](../../web/src/features/system/MirrorManager.vue) |
| 设置历史保留、手动或自动清理、在线备份 | 管理员 → 系统 | [数据保留](runtime.md) | [维护](../../src/Subloom.Server/Services/Maintenance/MaintenanceService.cs) |
| 部署 Server 或 Agent、使用反向代理、迁移和恢复数据 | PowerShell、Docker Compose | [部署](../operations.md) | [启动](../../src/Subloom.Host/Program.cs) · [部署文件](../../deploy/) |
| 配置日志级别和滚动，定位任务失败 | 控制台、Server 日志文件 | [日志参数](runtime.md) | [日志](../../src/Subloom.Host/Diagnostics.cs) |
| 在脚本里登录、预览和调用管理接口 | HTTP API | [会话示例](../how-to/api.md) · [接口表](api.md) | [会话与请求校验](../../src/Subloom.Server/Infrastructure/Middleware/RequestPipeline.cs) |
| 构建、联调、生成接口类型、测试、发布双架构镜像和 Release 压缩包 | 开发环境和 CI | [开发指南](../how-to/development.md) | [流水线](../../.github/workflows/ci.yml) |
