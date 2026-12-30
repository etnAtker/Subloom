# HTTP 接口

[文档目录](../README.md) · [PowerShell 会话示例](../how-to/api.md) · [发布和下载原理](../explanation/lifecycle.md)

## 调用约定

开发环境可读取 `GET /openapi/v1.json`。表格列出完整路径。`{id}`、`{recipient}`、`{revision}` 是 GUID。`{token}` 是不透明的订阅令牌。查询参数写在路径后，其他输入按 JSON 发送，属性名用小驼峰。未赋值的响应属性可能省略。

管理端使用 `SameSite=Strict` 的 `Subloom.Session` Cookie。先调用会话接口并保留响应 Cookie。**所有非 GET 的管理请求都要带 `X-CSRF`**，包括初始化和登录。值取最新会话的 `csrf`。登录、改密或退出后重新获取。除初始化、登录和读取会话外，管理接口要求登录。管理员管理账户和系统，访问业务数据仍受所有权及授权约束。

查询通常返回 200。表中的“ID”为 JSON 字符串，“空”为 204。无正文的 POST 可以发送 `{}`。输入错误可返回 400 和文本或诊断对象，诊断字段为 `code`、`message` 以及可选的 `resourceId`、`field` 和 `line`。常见错误码有 `invalid_yaml`、`invalid_regex`、`regex_timeout`、`invalid_input`。防伪校验失败也返回 400。401 表示未登录或登录失败，403 表示权限不足，404 也用于隐藏不可访问的对象，409 表示冲突。遇到版本冲突应先重新读取。

## 账户

| 请求 | 输入与结果 |
| --- | --- |
| `GET /api/auth/session` | `initialized`、`csrf`，登录后另有当前 `user` 和 Server 产品版本 `serverVersion` |
| `POST /api/auth/initialize` | `{name,password}`，创建唯一管理员，返回空。重复初始化返回 409。接口调用者仍须登录 |
| `POST /api/auth/login` | `{name,password}`，成功写入会话，返回空 |
| `POST /api/auth/logout` | 退出当前会话，返回空 |
| `POST /api/auth/password` | 普通用户提交 `{currentPassword,newPassword}`，更新当前会话，返回空 |
| `GET /api/users` | 管理员读取按名称排序的用户，字段为 `id,name,admin,enabled` |
| `POST /api/users` | 管理员提交 `{name,password}` 添加普通用户，返回空 |
| `PATCH /api/users/{id}` | 管理员修改普通用户。`name`、`password`、`enabled` 省略时不变。`logout` 默认 `false`。返回空 |

账户名去掉首尾空白后长度为 1 至 64，按不区分大小写的规范名唯一。新密码非全空白，长度为 8 至 256。详见[账户与共享](../how-to/sharing.md)。

## 管理页摘要与详情

管理端按页面请求摘要，原有完整列表仍可使用。摘要沿用当前账户的资源可见范围。任务日志的管理员权限不会扩大对象名称的可见范围。

| 请求 | 返回 |
| --- | --- |
| `GET /api/catalog/objects` | 可见来源、规则和自有配置的 `id,name`，用于任务筛选和共享依赖名称 |
| `GET /api/catalog/overview` | 来源、规则和配置数量 `sources,rules,profiles`，自有配置错误 `errors` 和异常或已过更新时间的自有资源 `trouble` |
| `GET /api/catalog/profiles` | 自有配置列表及发布状态，省略 `document` |
| `GET /api/catalog/shared` | 仍获授权的共享发布版摘要，含 `id,name,sharedBy,blocked,missing`。`blocked` 表示配置暂停分发，`missing` 表示当前接收者缺少依赖授权 |
| `GET /api/catalog/resources?source=true` | `source` 必填，订阅源传 `true`，规则传 `false`。返回 `sources,rules,states`，未请求的类型为空数组。摘要含快照是否存在的标记 `hasContent`，规则另含非空且非注释的行数 `count` 和兜底标记 `hasMatch`（单独一行的 `MATCH`，忽略大小写及首尾空白）。仅所有者可见 `states[].settings` 中的状态、镜像和时间 |
| `POST /api/catalog/resources?source=true` | 请求体为资源 ID 数组，仅返回其中可见且类型匹配的摘要，结构同上 |
| `GET /api/resources/{id}/content` | 单个可见资源的纯文本正文。共享来源遵循与来源列表相同的节点提取规则 |
| `GET /api/resources/settings?source=true` | 自有远程资源的编辑设置数组。`source` 必填，含义同上。可选 `id` 指定单条资源，仅指定时返回自定义请求头 |
| `GET /api/profiles/{id}` | 自有配置的 `id,name,version,document`，无权限或不存在返回 404 |

支持压缩的客户端可以通过 `Accept-Encoding` 协商 Brotli 或 gzip。应用对摘要、任务、节点预览和前端静态资源启用压缩，完整正文、远程设置和会话接口不在此范围内。

## 订阅源和规则碎片

本地输入为 `{name,content,prefix}`。远程输入见[资源参数](resources.md)，`prefix` 仅订阅源使用。创建远程资源的接口只保存设置，首次刷新由管理页面另行发起。写入、刷新、启停和删除要求所有权。

| 请求 | 输入与结果 |
| --- | --- |
| `GET /api/resources` | 可见资源的 `id,source,enabled,owned,remote,lastChangedAt,detected`，仅所有者能取得 `settings`，含[连接选项](resources.md)、上游 ETag、时间、上次成功导入的提示 `notice` 和最近一次更新错误 `error` 等[状态字段](database.md) |
| `GET /api/sources` | 自有和共享订阅源。含 `id,name,prefix,content,remote,userInfo`。共享来源若使用含 `proxies` 的完整配置，仅返回其中的节点部分 |
| `POST /api/sources` | 本地输入，返回来源 ID |
| `PUT /api/sources/{id}` | 替换本地输入，返回空 |
| `GET /api/sources/{id}/nodes` | 仅解析指定的可见来源，返回 `name,nodeId,sourceId,type`。无快照时返回空数组，来源不存在或不可见时返回 404 |
| `POST /api/sources/remote` | 远程输入，返回来源 ID |
| `PUT /api/sources/{id}/remote` | 替换远程输入，返回来源 ID |
| `POST /api/sources/{id}/refresh` | 已启用的远程来源，202 和 `{taskId}` |
| `GET /api/rulesets` | 自有和共享碎片，含 `id,name,content` |
| `POST /api/rulesets` | 本地输入，返回碎片 ID |
| `PUT /api/rulesets/{id}` | 替换本地输入，返回空 |
| `POST /api/rulesets/remote` | 远程输入，返回碎片 ID |
| `PUT /api/rulesets/{id}/remote` | 替换远程输入，返回碎片 ID |
| `POST /api/rulesets/{id}/refresh` | 已启用的远程碎片，202 和 `{taskId}` |
| `POST /api/rulesets/{id}/copy` | 独立复制可见碎片，返回新 ID。远程副本含连接参数，不含原快照 |
| `PUT /api/rulesets/mirror` | `{ids,mirrorId}`，ID 数组和可空镜像 ID。全部匹配后统一提交，`null` 清除，返回空。镜像改变且资源已启用时自动拉取 |
| `PATCH /api/resources/remote` | [批量编辑远程资源](#批量编辑远程资源)，返回 `{changed,unmatched,tasks}` |
| `POST /api/resources/refresh` | 请求体直接传 ID 数组。只处理自有、启用、远程的资源，202 和任务 ID 数组 |
| `POST /api/resources/{id}/enabled?enabled=true` | `enabled` 必填布尔值，更新启停状态，返回空 |
| `GET /api/resources/{id}/references` | 按配置合并的 `name,draft,published`，其他用户的配置名称隐藏 |
| `DELETE /api/resources/{id}` | 解除所有草稿与发布引用后可删除，返回空 |

单条远程资源的 `PUT` 请求会替换完整设置。触发[自动拉取](resources.md#定时拉取)时，响应头 `X-Refresh-Task` 包含任务 ID。可通过 `POST /api/tasks/running` 查询进度，无需再发刷新请求。

### 批量编辑远程资源

`PATCH /api/resources/remote` 的请求体中，`ids` 为自有远程资源的 ID 数组，`source` 为布尔值，订阅源填 `true`，规则碎片填 `false`。其余字段省略或填 `null` 时保留原值。

| 字段 | 取值 |
| --- | --- |
| `agentId` | 已启用的 Agent ID，空字符串切换为 Server |
| `mirrorId` | 仅规则。镜像 ID，空字符串清除镜像 |
| `format` | 仅规则。`auto`、`classical`、`domain` 或 `ipcidr` |
| `cron`、`zone` | [更新计划和时区](resources.md#定时拉取)分别设置。`cron` 为空字符串表示仅手动 |
| `userAgent` | 指定 User-Agent，空字符串清除覆盖值，按[请求头优先级](resources.md#资源表单)取值 |
| `enabled` | 布尔值，`true` 启用，`false` 禁用 |

设置在同一事务中保存。资源不存在、类型不符或非本人所有时返回 404。镜像不匹配的条目只跳过镜像字段。返回的 `changed` 和 `unmatched` 分别是实际修改和镜像不匹配的资源 ID 数组，两者可以重叠。`tasks` 按资源 ID 映射到提交后发起的拉取任务 ID。保存成功不表示拉取成功。

## 配置与成品

`Profile` 的字段、策略和输入对象见[配置参考](profile.md)。`version` 为编辑并发版本，`schemaVersion` 为文档结构版本。

| 请求 | 输入与结果 |
| --- | --- |
| `GET /api/profiles` | 自有配置，包括 `id,name,version,document,publishedRevisionId,currentBuildId,diagnostic,error,pending,blocked,unpublishedChanges` |
| `POST /api/profiles` | `{id,name,version,document}` 保存完整草稿。全部引用须有使用权限。新建省略 `id`，`version` 填 `0`。返回配置 ID |
| `POST /api/profiles/nodes` | 传 Profile，不校验规则绑定。返回节点及 `matches`、`errors` 两个按集合 ID 索引的对象。`unavailableSources` 列出缺少快照、未计入预览的已启用来源 ID。节点 `bound` 表示存在 `interface-name`。可将上次响应头 `X-Nodes-Version` 作为查询参数 `nodesVersion` 传入。若响应版本相同，`nodes` 为空数组，复用上次节点，其余字段使用新响应 |
| `POST /api/profiles/preview` | 传 Profile，返回 YAML 文本，不写入版本 |
| `GET /api/profiles/{id}/sharing-changes` | 预览草稿发布带来的自动授权变动。`added,removed` 各项含 `resourceId,userId,resource,person` |
| `POST /api/profiles/{id}/publish?version=1` | 用当前版本号发布已保存草稿，返回成品 ID。提交预览的 `{added,removed}`，每项只需两个 ID。未确认新增授权时拒绝发布，省略 removed 时仍回收失去依赖方的自动授权 |
| `POST /api/profiles/{id}/rebuild` | 对当前发布版发起重建，返回空。构建结果查看任务和配置状态 |
| `GET /api/profiles/{id}/history` | 依赖仍可访问的发布记录，按发布时间倒序。可选 `offset` 和 `limit` 对权限过滤后的版本分页，默认从第一条起返回全部。含 `id,created,current,builds`。成品的 `inputs` 是快照 ID 数组序列化后的字符串 |
| `POST /api/profiles/{id}/restore/{revision}?version=1` | 以当前版本号恢复指定版本到草稿，沿用当前名称，返回配置 ID |
| `POST /api/profiles/{id}/copy` | 浅复制自己或获授权的当前发布版，返回私有配置 ID |
| `GET /api/profiles/shared` | 接收者有权访问全部依赖的共享发布版，含 `id,name,document` |
| `DELETE /api/profiles/{id}` | 删除自有配置、关联历史、链接与配置授权，返回空 |

是否有发布版看 `publishedRevisionId`。撤权清理后重建失败时，清理后的发布版仍在，`blocked=true` 且 `currentBuildId=null`。重建或重新发布成功后，原链接恢复分发。

保存草稿、发布成功或恢复草稿后，重新读取 `version`。版本号示例中的 `1` 仅适用于当前版本恰好为 1 的配置。`diagnostic` 表示草稿问题，`error` 表示重建错误。

## 共享授权

这里的资源 ID 也可以指已发布配置。只允许所有者管理授权。

| 请求 | 输入与结果 |
| --- | --- |
| `GET /api/recipients` | 除自己外的启用账户，含 `id,name` |
| `GET /api/sharing` | 可授权项目 `owned`、收发记录 `rows`。每条记录含方向 `incoming`、自动授权标记 `automatic`、对方用户名 `person`、关联配置或依赖 `related`、暂停分发标记 `blocked` 和依赖授权缺失标记 `missing` |
| `POST /api/sharing/grant` | 提交 `{ids,userId,dependencies}`。带 `?preview=true` 和空依赖数组预览，返回 `missing,own,items`。确认时 dependencies 必须等于缺失依赖集合。直接指定的 ids 为手动授权，可将自动授权转为手动 |
| `POST /api/sharing/promote` | 提交 `{resourceId,userId,created}`，仅将指定时间创建且仍有效的自动授权转为手动。过期时返回 409 |
| `POST /api/sharing/revoke` | 提交 `{resourceId,userId,created,automatic}` 数组，返回收回的授权数、清理的配置数和吊销的链接数 `grants,profiles,links`。带 `?preview=true` 仅预览。提交后两个字段时校验授权时间和类型，任一不符整批返回 409 |
| `GET /api/resources/{id}/grants` | 已授权用户的 `id,name,created,automatic` |
| `GET /api/resources/{id}/grants/{recipient}` | `missing` 为缺失的依赖 ID，`own` 为其中自己可授予的 ID。`affected` 和 `shared` 是受影响的自有配置和共享配置数 |
| `POST /api/resources/{id}/grants` | `{userId,dependencies}`。数组必须与缺失集合一致且全部可授，未缺失时填 `[]`。返回空 |
| `DELETE /api/resources/{id}/grants/{recipient}` | 撤销指定授权，回收不再需要的自动授权并清理失效引用，返回空 |

## 链接与订阅

| 请求 | 输入与结果 |
| --- | --- |
| `GET /api/profiles/{id}/tokens` | 自有或共享配置下本人创建的链接列表，含 `id,note,revoked`，不返回明文令牌 |
| `POST /api/profiles/{id}/tokens` | `{note}`，无备注用空字符串，返回链接记录 ID。接收者须具备全部依赖权限，暂停分发时创建的链接在恢复前返回 503 |
| `GET /api/tokens/{id}` | 有效且自有的链接返回纯文本路径 `/sub/…` |
| `DELETE /api/tokens/{id}` | 永久吊销，保留记录，返回空 |
| `DELETE /api/tokens/{id}/purge` | 仅删除已吊销记录及其访问日志，返回空 |
| `GET /api/tokens/{id}/logs` | 按访问时间倒序。`offset` 默认 0，`limit` 默认 100，范围 1 至 100。记录含 `id,tokenId,created,ip,agent,status` |
| `GET /sub/{token}` | 无需 Cookie，凭链接下载。返回 200、304、404 或 503，详见[分发判定](../explanation/lifecycle.md#设备请求如何判定) |

### 订阅响应头

| 响应头 | 返回条件 | 取值 |
| --- | --- | --- |
| `Content-Disposition` | 200 | 附件名取当前已保存的配置名称，不追加扩展名。中文名称读取 UTF-8 编码的 `filename*` |
| `Profile-Update-Interval` | 200 或 304，当前成品设置了间隔 | 正整数，单位为小时。例如 `6` 表示建议客户端每 6 小时更新一次 |
| `Subscription-Userinfo` | 200 或 304，当前成品开启合并且有有效统计字段 | 已关联、已启用的远程来源的合并统计，详见[订阅信息](profile.md#订阅信息) |
| `ETag` | 200 或 304 | 再次请求时用 `If-None-Match` 提交，保留双引号。多个值用逗号分隔，例如 `"old", "current"`。任一值与当前 ETag 完全匹配且仍允许下载时返回 304。仅改配置名称不会改变成品的 ETag |

## 任务和系统

| 请求 | 输入与结果 |
| --- | --- |
| `POST /api/tasks/running` | 传刷新任务 ID 数组，返回其中属于当前账户且仍在排队或执行的 ID。空数组表示没有待完成任务。成功与否查任务记录 |
| `GET /api/tasks` | 普通用户查看自己的任务，管理员查看全部。可选 `id` 为资源或配置 ID，`stage` 精确匹配[任务阶段](../how-to/troubleshooting.md)，`since` 为开始时间下限（如 `2026-01-01T00:00:00Z`）。`offset` 默认 0，`limit` 默认 200，范围 1 至 200。返回 `id,ownerId,resourceId,trigger,stage,started,ended,error,mirrorName,notice`。用 `error` 判断失败，`notice` 仅表示导入提示 |
| `GET /api/agents` | 出口 ID、名称、是否启用与在线状态。管理员另见 Agent 最近注册时上报的 `version`、最后在线时间和延迟，普通用户只见启用项 |
| `POST /api/agents` | 管理员提交非空白 `{name}`，返回 `{id,token}` |
| `POST /api/agents/{id}/{action}` | 管理员操作。`ping` 返回布尔值，`rotate` 返回新 `token`，`enable` 和 `disable` 改变启用状态。测试离线或无响应的出口返回 400 |
| `GET /api/mirrors` | 登录用户可读镜像定义，管理员另见关联数 `count` |
| `POST /api/mirrors` | 管理员提交 `{name,original,replacement}`，返回 ID |
| `PUT /api/mirrors/{id}` | 管理员替换定义，返回 ID |
| `DELETE /api/mirrors/{id}` | 管理员解除所有关联并删除镜像，返回空 |
| `GET /api/maintenance/retention` | 管理员读取[保留策略](runtime.md) |
| `PUT /api/maintenance/retention` | 管理员提交完整策略，返回空 |
| `POST /api/maintenance/cleanup` | 管理员手工清理，返回清理记录数 |
| `POST /api/maintenance/backup` | 管理员创建数据库备份，返回服务器端文件名 |

任务和访问日志的负偏移按零处理，超界条数会截到允许范围。管理端每页显示 20 条。`/hub/agent` 使用 SignalR、MessagePack 和独立 Bearer 凭据，不采用上面的 JSON 管理接口。

路由依据见 [Server 路由](../../src/Subloom.Server/Api/)和[生成的前端类型](../../web/src/api/api.d.ts)。
