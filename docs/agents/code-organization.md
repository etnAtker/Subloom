# 代码组织指南

[构建与联调](../how-to/development.md) · [更新和发布原理](../explanation/lifecycle.md) · [数据库结构](../reference/database.md) · [界面设计](ui-ux.md)

## 从入口找实现

[Program.cs](../../src/Subloom.Host/Program.cs) 选择运行模式。Server 负责页面、管理接口、订阅下载和后台任务。Agent 负责通过自己的网络拉取上游内容。两种模式使用同一份 Host 发布产物。

| 要改的行为 | 先看哪里 |
| --- | --- |
| 启动、服务注册、路由挂载 | [ServerSetup.cs](../../src/Subloom.Server/ServerSetup.cs) 的 `AddServer` 和 `ConfigureServerAsync` |
| 登录凭据、Cookie 校验、转发头、请求防伪 | [认证配置](../../src/Subloom.Server/Infrastructure/Authentication/AuthenticationSetup.cs)、[请求管道](../../src/Subloom.Server/Infrastructure/Middleware/RequestPipeline.cs) |
| 路径、参数绑定、响应头、状态码 | [Api](../../src/Subloom.Server/Api/) 下对应的 `*Endpoints.cs`。账户和用户路由单独挂载，其余业务接口从 [ApiRoutes](../../src/Subloom.Server/Api/ApiRoutes.cs) 进入 |
| 表单输入、会话、预览结果等数据结构 | [Models](../../src/Subloom.Server/Models/)。配置文档的类型在 [Core](../../src/Subloom.Core/Configuration.cs) |
| 所有权、授权、保存、发布和分发 | [Services](../../src/Subloom.Server/Services/) 下对应的业务目录 |
| 导入格式、节点选择、规则解析和 YAML 生成 | [Subloom.Core](../../src/Subloom.Core/)。这些逻辑可直接用输入数据测试 |
| 表结构、实体映射、可见范围和快照存储 | [Persistence](../../src/Subloom.Server/Persistence/) 和 [Migrations](../../src/Subloom.Server/Migrations/) |
| 定时更新、任务合并、自动重建或清理 | [Background](../../src/Subloom.Server/Background/) |
| 拉取出口和连接状态 | Server 的 [Agents](../../src/Subloom.Server/Agents/) 和 Agent 的 [AgentWorker](../../src/Subloom.Agent/AgentWorker.cs) |
| 两端通信字段、HTTP 请求与限制 | [Subloom.Contracts](../../src/Subloom.Contracts/) 根目录放消息类型，[Transport](../../src/Subloom.Contracts/Transport/) 放两端复用的 HTTP 实现和限制，命名空间为 `Subloom.Transport` |

## 一次远程更新经过哪些模块

1. [ResourceEndpoints](../../src/Subloom.Server/Api/ResourceEndpoints.cs) 从登录身份取得用户 ID，把保存或刷新请求交给 [RemoteResourceService](../../src/Subloom.Server/Services/Resources/RemoteResourceService.cs)。服务判断权限、配置差异和刷新条件。接口负责把保存触发的任务 ID 写入响应头。
2. 手动刷新和 [UpdateScheduler](../../src/Subloom.Server/Background/UpdateScheduler.cs) 扫描到的定时更新都交给 [UpdateCoordinator](../../src/Subloom.Server/Background/UpdateCoordinator.cs)。它按资源合并任务，协调设置变更与正在执行的请求。
3. [ResourceUpdateService](../../src/Subloom.Server/Services/Resources/ResourceUpdateService.cs) 应用镜像和请求参数，调用 [IOutlet](../../src/Subloom.Server/Agents/IOutlet.cs)。[Outlet](../../src/Subloom.Server/Agents/Outlet.cs) 根据出口选择直连或交给 Agent。
4. 更新服务调用 [Imports](../../src/Subloom.Core/Imports.cs) 解析响应，处理快照和任务结果。需要重建时，[DependencyService](../../src/Subloom.Server/Services/Profiles/DependencyService.cs) 根据发布引用标记受影响的配置。
5. [UpdateScheduler](../../src/Subloom.Server/Background/UpdateScheduler.cs) 按配置 ID 和 `Change` 合并待重建任务。连续 5 秒没有变化后，[ProfileBuildService](../../src/Subloom.Server/Services/Profiles/ProfileBuildService.cs) 解析输入，调用 [ProfileBuilder](../../src/Subloom.Core/ProfileBuilder.cs) 生成配置并保存成品。手动重建直接调用构建服务。
6. [DistributionService](../../src/Subloom.Server/Services/Distribution/DistributionService.cs) 读取配置名称和当前成品。[DistributionEndpoints](../../src/Subloom.Server/Api/DistributionEndpoints.cs) 设置附件名、缓存和订阅响应头。

## 依赖与事务边界

- 接口层处理 HTTP。简单的只读查询可以在端点直接投影。跨入口复用的查询放在 [Queries](../../src/Subloom.Server/Persistence/Queries/)，写操作和业务判断放入服务。后台任务直接调用服务，不依赖端点或当前请求。
- 业务服务通过构造函数接收依赖。需要当前用户时，端点传入身份 ID。通用业务错误在 [ApiRoutes.HandleErrors](../../src/Subloom.Server/Api/ApiRoutes.cs) 映射成 HTTP 响应。
- [SubloomDbContext](../../src/Subloom.Server/Persistence/SubloomDbContext.cs) 表示整个 SQLite 数据库的工作上下文。`Users`、`Profiles`、`Resources` 等 `DbSet` 是不同实体的查询和写入入口。共享上下文让同一业务操作可以在一个事务里更新多张表。
- `AddDbContext` 和 `AddScoped` 注册的业务服务在同一请求作用域内共享上下文。单例协调器和后台作业通过 `IServiceScopeFactory` 创建作用域。并行任务各用自己的上下文。
- [实体](../../src/Subloom.Server/Persistence/Entities/) 保留 `Subloom.Server` 命名空间。表约束和字段映射按业务放在 [Configurations](../../src/Subloom.Server/Persistence/Configurations/)。修改映射时检查迁移差异和已有数据升级路径。

## 前端职责

[App.vue](../../web/src/App.vue) 管理导航、会话入口和离开页面时的未保存提示。按业务从 [features](../../web/src/features/) 查找页面、局部组件和逻辑。

| 任务 | 入口 |
| --- | --- |
| 调整远程资源编辑、列表和刷新状态 | [resources](../../web/src/features/resources/) 中的 `ResourceView` 协调选择和保存，`ResourceList`、`ResourceEditor` 管列表和表单，`useResourceRefresh` 跟踪刷新任务 |
| 调整配置编辑或节点预览 | [profiles](../../web/src/features/profiles/) 中的 `ProfileStudio` 管草稿和发布，[nodes](../../web/src/features/profiles/nodes/) 中的 `NodeWorkspace`、`MemberPicker` 和 `useNodePreview` 分别管编辑、选择和预览 |
| 调整链接、共享、用户或系统管理 | [distribution](../../web/src/features/distribution/)、[sharing](../../web/src/features/sharing/)、[users](../../web/src/features/users/) 和 [system](../../web/src/features/system/) |
| 调整请求处理和数据类型 | [client.ts](../../web/src/api/client.ts) 处理请求与响应，[models.ts](../../web/src/api/models.ts) 定义前端使用的数据形状。按[联调说明](../how-to/development.md)生成 OpenAPI 类型 |
| 调整会话和跨页面状态 | [store.ts](../../web/src/stores/store.ts) 管理会话、共享列表、刷新和忙碌状态。页面内的选择、搜索和临时表单留在对应功能目录 |
| 复用控件和通用交互 | [components](../../web/src/components/)、[composables](../../web/src/composables/) 和[全局样式](../../web/src/styles/style.css) |

## 验证

按[开发指南](../how-to/development.md)运行检查。纯解析逻辑用 Core 测试覆盖。涉及权限、事务或删除范围时，参考[服务测试](../../tests/Subloom.Tests/ServiceTests.cs)，用 SQLite 验证保存后的状态。接口调整还需检查响应和生成类型。前端逻辑测试放在对应模块旁，跨页面流程用 [Edge 用例](../../web/e2e/local.spec.ts) 验证。
