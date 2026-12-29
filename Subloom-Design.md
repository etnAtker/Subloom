# Subloom 项目设计与开发规格

**设计基线 v1.1 · 2026-12-28 · 面向 Codex 与项目维护者**

Subloom 是面向个人和小范围好友的自托管订阅管理服务。它通过 Server 或指定 Agent 拉取上游，将节点、规则碎片与策略组合成为 Mihomo / Stash 可使用的 YAML，通过长期稳定、可吊销的链接分发。

**首要验收场景**　管理员维护一份公共配置、若干规则集和两台本地落地节点。朋友浅复制配置，加入自己的机场，选择家庭 Agent 更新。管理员维护的共享节点和规则集更新时，双方各自重建。双方修改各自的策略组不会影响对方。家庭网络中断时，客户端仍能取得最后一次成功且仍满足分发条件的配置。

## 1. 交付边界与阅读约定

本文取代早期方案。业务规则、工程结构、接口契约及验收条件均已确认。可配置参数按文中默认值启动。示例数据、短 ID 和部署占位值仅用于说明。

| 范围 | 交付要求 |
|---|---|
| 首版核心 | 用户隔离、资源授权、手动及定时拉取、Agent、快照、可视化编辑、浅复制、发布、分发、日志 |
| 输入兼容 | 优先完成 Clash YAML 闭环，继续实现常见 URI、Base64、规则列表和规则集 YAML，按协议提供测试与支持清单 |
| 首版策略 | 普通组和中转组均支持 select、url-test、fallback、load-balance，按策略显示适用参数表单 |
| 不做 | Profile 继承、变体、独立 Subscription 层、跨实例配置导入导出、内联规则、JS 执行、模板引擎、自定义 DSL、任意节点属性修改、sing-box、legacyRelay、调用外部内核校验 |
| 旧项目 | 全新工程，不迁移旧库、旧 API、旧鉴权、历史提交或脚本运行时。仅参考原操作流程与输出需求 |

**核心约束**

1. Source 和 Ruleset 分别提供节点与匹配条件。只有 Profile 决定组合方式和规则目标。
2. 节点集合在构建时展开，策略组保留到客户端运行时。规则碎片的匹配顺序与代理组的展示顺序互相独立。
3. 客户端拉取只鉴权和读取成品。更新由网页操作或服务端定时任务触发。
4. 发布失败不覆盖已有成品。资源禁用和权限撤销优先于可用性，任何缓存或历史版本都不能绕过授权和资源启用状态检查。
5. 初始部署由一个 Server 和零到多个主动连接的 Agent 组成。使用单机 SQLite，首版无需 Redis、消息队列或其他数据库。

## 2. 工程结构与组件

| 层次 | 技术选择 |
|---|---|
| 服务端 | .NET 10、C#、ASP.NET Core Web API、Cookie 身份认证、OpenAPI |
| 构建与存储 | YamlDotNet、System.Text.Json、EF Core、SQLite、EF Migrations |
| 调度与出口 | BackgroundService、Cronos、HttpClient、SignalR、MessagePack |
| 管理端 | Vue 3、TypeScript、Vite、Naive UI、Pinia、SortableJS、CodeMirror 6 |
| 部署 | 单镜像双模式，Vue 产物随 Server 同源发布，GitHub Actions、GHCR |

采用同仓库组织。前端使用 Bun、ESLint、Prettier、Vitest 和 Playwright，基于 OpenAPI 生成 TypeScript 类型。后端使用 xUnit、`.editorconfig` 与 NuGet Central Package Management。入口按参数只初始化一个 Host。Core 只接收配置和快照，返回 YAML、响应元数据与结构化诊断，避免依赖 HTTP、数据库和当前登录会话。

```text
src/Subloom.Host/         命令入口与运行模式
src/Subloom.Server/       API、权限、持久化、调度、分发、Agent Hub
src/Subloom.Agent/        主动连接、受限 HTTP 拉取
src/Subloom.Contracts/    SignalR DTO 与协议版本
src/Subloom.Core/         解析、集合、规则、构建和校验
web/                      管理端
tests/                    单元、集成、端到端测试与脱敏样本
docs/                     项目文档
deploy/                   部署配置
.github/workflows/        CI 与发布流程
```

```mermaid
flowchart TD
    S[网页刷新或定时任务] --> F{选择出口}
    F --> D[Server]
    F --> A[指定 Agent]
    A --> V[解析与校验]
    D --> V
    V --> K[(有效资源快照)]
    K --> B[构建并校验]
    P[已发布 Profile] --> B
    B --> Y[(当前有效成品)]
    C[客户端 Token] --> G[鉴权与依赖检查]
    G --> Y
```

## 3. 用户、授权和浅复制

### 3.1 用户与三类凭据

管理员唯一。普通用户可验证原密码后自行修改密码，其他登录会话随即失效。首次部署通过一次性初始化流程创建管理员，原子地关闭初始化入口。只有管理员可创建普通用户、修改其用户名、禁用或启用账户、重置密码及强制注销会话。首版不删除普通账户。管理员不能读取原密码，但可通过重置密码接管普通账户。无公开注册，无第二个管理员。禁止删除或禁用唯一管理员。账户密码使用框架密码哈希，管理端使用 Cookie 和防伪校验。登录会话、Agent Token、拉取 Token 各有用途，禁止互换。

管理员管理所有 Agent 和系统设置。在应用中，管理员访问他人的业务资源仍按所有权和显式授权判断。所有启用用户均可选择任意启用的 Agent，只能看到使用所需的名称和状态。

### 3.2 权限矩阵

| 资源操作 | 所有者 | 被指定共享的用户 | 无授权用户 |
|---|---|---|---|
| 查看资源、引用已共享内容 | 允许 | 允许 | 拒绝 |
| 修改、删除、发布、共享原资源 | 允许 | 拒绝 | 拒绝 |
| 修改拉取计划、手动刷新原资源 | 允许 | 拒绝 | 拒绝 |
| 复制被共享的远程或本地 Source | — | **禁止** | 拒绝 |
| 复制 Ruleset、Profile | 允许 | 允许，按资源类型复制 | 拒绝 |
| 管理某 Profile 的分发 Token、日志 | 允许 | 拒绝 | 拒绝 |

默认私有，按用户授予只读使用权，不支持被授权者转授原资源。列表、详情、预览、构建、复制、日志及下载均在服务端检查权限，禁止只依赖前端隐藏按钮。共享视图隐藏上游 URL、敏感请求头、Agent 凭据及原始网络日志。共享节点最终会写入接收者的订阅，禁止应用内复制无法防止提取已分发的节点凭据。

**Profile 浅复制**　复制 Profile 已发布配置，创建归复制者所有的私有草稿。复制配置内部集合、组、绑定及其顺序，保留外部 Source 和 Ruleset ID。内部 ID 若重新生成，必须同步改写全部内部引用。不复制授权、Token、版本历史与成品。原 Profile 后续修改不传播，共用外部资源的快照变更仍可同时触发双方构建。

**Ruleset 独立复制**　复制者获得独立的私有规则碎片。本地碎片复制规则内容，远程碎片完整复制 URL、UA、自定义请求头（含认证信息）、出口、镜像选择、格式设置及更新计划。复制者可查看和修改副本的全部连接配置。即使共享视图隐藏字段，接收者仍可通过复制取得这些值，撤销共享无法收回已复制的凭据。副本不继承授权、历史快照或日志，也不包含 Agent Token。

### 3.3 共享依赖和撤销

- 共享 Profile 前按接收者逐一检查全部依赖，包含关联源、嵌套集合、精确节点选择和规则绑定。接收者必须拥有或已获授每个依赖。列出缺失项，允许所有者勾选自己拥有的依赖并一次确认批量授权。不得静默授权、转授或在依赖不齐时部分授权。发布新配置也要检查现有接收者，未满足则保留草稿和原发布版本。
- 复制前检查接收者对原配置及依赖的权限。复制后只依赖其自身的外部资源授权。撤销原 Profile 共享不会删除副本。
- 撤销资源授权前展示影响范围。确认后立即失效相关访问，暂停不再满足条件的共享，阻断受影响用户的构建与旧成品分发，保留配置供其替换引用。下载时检查实际成品依赖，避免并发任务或过期缓存恢复访问。重新授权或替换后重新构建。
- 禁用用户立即使其管理会话和所属拉取链接失效。该用户已共享的资源仍供已授权者使用，已启用资源的后台更新继续运行。
- 禁止直接删除仍被引用的资源，先列出引用并引导解除。已下载的节点需要由节点所有者自行轮换凭据才能真正收回。

### 3.4 禁用 Source 或 Ruleset

- 禁用后停止手动和定时更新，保留配置、引用及已有快照。预览、发布和重建均排除该资源的节点、规则及统计信息。启停变化触发关联的已发布 Profile 重建。
- 禁用立即阻断所有实际使用该资源的旧成品，包括条件请求。若排除后出现空组、缺少 MATCH 等错误，记录构建失败，继续阻断旧成品，直至新的合规成品成功提交。其他未使用该资源的成品不受影响。
- 重新启用时可复用已有有效快照重建。提交前复查资源状态与变更序号，禁止迟到任务恢复旧成品。

## 4. Source 与节点

### 4.1 来源与解析

Remote 保存名称、URL、可选名称前缀、UA、自定义请求头、出口、启用状态及更新计划。Local 保存名称、可选前缀和可直接编辑的节点 YAML。保存本地内容也走解析、快照和变更通知。节点详情只读，编辑原始本地来源或新建本地节点完成调整。

| 输入 | 行为 |
|---|---|
| Clash / Mihomo 完整配置、Provider YAML | 只提取实际 proxies 数组，不照搬上游 DNS、规则和策略组，不递归请求外部 Provider |
| 纯 YAML 节点数组 | 直接解析，保留原字段和嵌套结构 |
| 明文多行 URI、单条 URI、Base64 编码列表 | 独立解析器转换为相同的节点对象，限制解码体积，兼容常用 Base64 变体 |
| URI 目标范围 | ss、ssr、vmess、vless、trojan、hysteria、hysteria2 / hy2、tuic、anytls，逐协议记录已测试的参数组合 |
| 不支持或不完整 | sing-box、HTML、无法解析的输入给出可定位错误，不生成伪节点 |

按结构判定类型。任一节点解析失败、URI 协议未知、必需参数缺失或同源原始名称重复，整次更新失败，保留上次有效快照。合法 YAML 的未知协议字段应透传。响应大小由出口统一控制。允许 YAML 锚点、别名与合并键，拒绝循环引用。支持 Base64 编码的 YAML。测试密码、UUID、Reality 参数、前导零、IPv6、URL 转义与 Unicode 名称的往返结果。

### 4.2 节点身份和集合

保留原始映射，只读投影 name、type、server、port、udp、SourceId、OriginalName、DisplayName。统一计算如下。

```text
NodeId = hex(SHA256(UTF8(lowercaseGuidD(SourceId) + "\0" + OriginalName)))
DisplayName = Source.NamePrefix + OriginalName
```

原始名称取解析后的完整字符串，不做大小写折叠。ID 不依赖前缀、顺序、端口或密码。远程节点改名视为新节点，精确选择失效时提示，禁止猜测替代节点。源内重名在解析时拒绝，跨源重名可加前缀。预览展示来源及冲突，允许保存草稿，无法生成唯一名称时阻止发布。不得悄悄覆盖、丢弃或重命名。

集合按序引用指定源、指定集合或指定单节点。「为所有订阅源创建节点集合」为当前配置关联的每个来源建立独立集合，跳过已有的无筛选单源集合。旧范围在编辑时展开为显式来源。先递归展开子集合，再按最终显示名称应用包含和排除正则、协议过滤。正则需超时保护。默认保留来源和节点顺序，重复 NodeId 保留第一次，检测循环并报告路径。精确节点引用同时带 SourceId 以校验依赖。

集合只选择和排序，不修改节点。最终 proxies 中的业务节点仅包含普通组实际使用的节点、Dialer 候选和落地目标，按 NodeId 去重。仅关联来源或定义集合不会输出未使用的节点。构建器使用独立副本写入名称前缀和内建 dialer-proxy，不污染共享快照。

## 5. Ruleset、代理组与排序

### 5.1 独立规则碎片

每条规则都属于独立管理的 Ruleset，包括只有一条域名的本地规则。Profile 不存内联规则。Ruleset 只提供匹配条件，可由不同 Profile 绑定不同目标。远程资源复用 Source 的出口、计划、快照和失败处理。服务端展开全部规则，不下发需要客户端另行下载的 rule-providers。

#### 镜像加速

- 管理员维护全站可选的命名镜像，不预置服务。仅远程 Ruleset 可以选择一个镜像，默认不使用。原始 URL 始终保留，订阅源、分发地址和发布内容均不参与替换。
- 原始前缀与替换前缀按字面匹配和拼接，区分大小写。原始前缀可为任意 HTTPS 站点或路径，匹配时校验站点边界。以 `https://` 为原始前缀、`https://mirror.example.org/https://` 为替换前缀，即可在任意 HTTPS 地址前添加镜像地址。
- Server 在交给所选拉取出口前完成一次替换。拒绝含用户信息或常见认证参数的地址。向镜像转发的自定义头仅限 User-Agent、Accept、Accept-Language、Accept-Encoding。镜像仍可见路径和查询参数，仅适用于公开规则。任务日志记录镜像名称，不记录请求地址。
- 更换镜像或修改前缀后清除旧 ETag，下次拉取生效。删除镜像或修改前缀导致不再匹配时，解除对应关联。镜像拉取失败时保留上次成功快照，不回退原站或切换出口。

| 类型 | 内容 |
|---|---|
| 本地简单模式 | 选择 PROCESS-NAME、DOMAIN-SUFFIX、DOMAIN-KEYWORD 等类型，每行一个值 |
| 本地原始模式 | 每行一条无目标的匹配条件，可混合类型 |
| 远程 | 常用 .list、Clash classical / domain / ipcidr YAML，默认自动识别，允许手动指定。无法可靠识别时提示手动选择。界面同时显示选择方式与实际解析格式。二进制 MRS 暂不纳入 |
| 兜底 | 提供快捷入口，按需创建私有的 GEOIP,CN 和 MATCH 独立规则碎片，沿用绑定和排序，避免隐藏插入规则 |

保留碎片内部顺序，忽略空行与注释。按条件语法解析后插入目标，保留 no-resolve 等选项。遇到已含目标、未知结构或无法可靠解析的嵌套条件，默认报告资源名与行号，禁止用逗号数量猜测。给 domain 和 ipcidr 建立单独转换与边界样例，避免把域名通配符误当普通后缀。空结果不替换有效快照。

| 输入碎片 | 目标 | 展开结果 |
|---|---|---|
| DOMAIN-SUFFIX,example.org | Games | DOMAIN-SUFFIX,example.org,Games |
| IP-CIDR,192.0.2.0/24,no-resolve | DIRECT | IP-CIDR,192.0.2.0/24,DIRECT,no-resolve |
| MATCH | Other | MATCH,Other |

### 5.2 两种业务组

| 业务组 | 成员 | 引用限制 |
|---|---|---|
| 普通组 | 内置策略、节点集合、其他普通组，按序混排 | 可作为分流目标和普通组成员 |
| 中转组 Dialer | 一个或多个普通候选集合，由落地集合选择此组 | 只能用作目标节点的 dialer-proxy，禁止规则和普通组直接引用 |

两种组首版均支持 select、url-test、fallback、load-balance，分别记录 Mihomo 与 Stash 的实测兼容性。常用参数提供表单，扩展参数由受限的 YAML 映射提供，禁止覆盖程序管理的 name、type、proxies 及改变候选来源的字段。内置 DIRECT、REJECT、REJECT-DROP 等无需生成组。引用使用稳定 ID，名称只在输出阶段解析。

管理端不提供代理组扩展 YAML 编辑器。原有扩展字段继续参与构建，自动生成的 name、type、proxies 不允许覆盖。

「为所有规则碎片创建代理组」先选择初始成员，再为每个未关联碎片建立同名普通组并关联。已有绑定及其相对顺序不变，新绑定插入兜底规则之前。

勾选落地集合（Dialer）后，在代理组成员行或集合详情选择中转组。所有引用该集合的组同步选择。未选择时可以保存草稿，不能发布。构建时把中转组名称写到落地节点的 dialer-proxy。多个中转组可独立配置，同一落地节点只允许一个绑定。候选非空，禁止包含自身落地节点和间接环路，首版仅支持一层 Dialer，禁止以其他绑定的落地节点作中转。在输出副本中覆盖原有 dialer-proxy，保留源快照。与 interface-name 冲突时指出具体节点。无需额外生成 relay。这里的客户端代理链与 Server 拉取订阅使用的 Agent 无关。

### 5.3 唯一的规则关联表

配置文档中只保存有序 RuleBindings 数组。每项为 RulesetId 与 Target，Target 是内置策略或普通组 ID。Groups 数组控制显示顺序，RuleBindings 数组控制匹配顺序。两个页面操作同一份绑定。

- 代理组页按目标筛选绑定，勾选多个碎片。内置策略也提供相同入口。可弹窗创建独立本地碎片，保存后再关联。
- 排序页跨组拖动整块，展示名称、目标、条数和预览。允许 A → B → A 交错。移动组不会移动规则，碎片内容更新不影响位置。
- 每个碎片在同一 Profile 内最多绑定一次。切换目标保留原位置，新绑定插在兜底前。移除绑定不删除资源。删除组时展示关联并确认解除，对仍被其他组引用的目标要求先替换。
- 分流页可一键追加 MATCH，优先复用启用的自有本地纯 MATCH 碎片，否则创建私有碎片。默认目标为 DIRECT。已关联的内容含 MATCH 时停用快捷按钮。发布和重建时必须恰好有一个 MATCH 且位于最后，GEOIP,CN 可选。允许空规则草稿。最终校验以展开结果为准。

## 6. Profile、构建与发布

### 6.1 文档形态

外部资源由关系库存储。每个配置版本以带 schemaVersion 的 JSON 保存。下例用于说明契约，短 ID 便于阅读，实际采用稳定的 GUID。用户通过界面编辑，无需编写 JSON。

```json
{
  "schemaVersion": 1,
  "baseYaml": "mode: rule\ndns:\n  enable: true\n  fake-ip-filter: ['+.base.example']\n",
  "overrideYaml": "dns:\n  +fake-ip-filter: ['+.example.org']\n  fake-ip-filter+: ['+.tail.example']\n",
  "sourceIds": ["airport", "exit"],
  "collections": [
    {"id":"normal","name":"普通节点","inputs":[{"kind":"source","id":"airport"}],"exclude":"(?i)流量|Traffic|到期|Expire"},
    {"id":"landing","name":"落地节点","isDialer":true,"dialerGroupId":"g3","inputs":[{"kind":"source","id":"exit"}]},
    {"id":"usable","name":"全部可用","inputs":[{"kind":"collection","id":"landing"},{"kind":"collection","id":"normal"}]}
  ],
  "groups": [
    {"id":"g1","name":"PROXY","kind":"normal","strategy":"select","members":[{"kind":"builtin","name":"DIRECT"},{"kind":"collection","id":"usable"}]},
    {"id":"g2","name":"Games","kind":"normal","strategy":"select","members":[{"kind":"group","id":"g1"},{"kind":"builtin","name":"DIRECT"}]},
    {"id":"g3","name":"Dialer proxy","kind":"dialer","strategy":"select","members":[{"kind":"collection","id":"normal"}]}
  ],
  "ruleBindings": [
    {"rulesetId":"local","target":{"kind":"builtin","name":"DIRECT"}},
    {"rulesetId":"games","target":{"kind":"group","id":"g2"}},
    {"rulesetId":"cn","target":{"kind":"builtin","name":"DIRECT"}},
    {"rulesetId":"rest","target":{"kind":"group","id":"g1"}}
  ],
  "infoOptions":{"generateUserInfoHeader":true,"group":null}
}
```

新建配置使用一份[内置基础 YAML](web/src/default.yaml)，由[参考模板](https://gist.etnatker.top/etnatker/720ba34f5c194548871f78e2b23773fa/raw/HEAD/template.yaml)精简而来。编辑已有配置时沿用其内容。恢复默认前确认替换已有内容，覆写区不受影响。

基础 YAML 直接保留 Mihomo 原生设置。保护顶层 proxies、proxy-groups、rules，基础和覆写均不能写入或间接删除它们。对象递归合并，标量和数组整体替换。`+key` 在数组头部插入，`key+` 向尾部追加，`-key` 删除字段。仅覆写区解析操作符，类型不符给出字段路径。无变量、表达式或可执行脚本。

### 6.2 可复现的最小构建用例

上例关联的 airport 只有节点 HK-01，exit 只有本地落地节点 SG-Exit。两者均为合法 SS 测试节点。四个规则碎片依次包含下表中的匹配条件。预期以下为成品的局部断言，省略节点连接参数和其他基础字段。顺序必须一致。

```yaml
proxy-groups:
  - name: PROXY
    type: select
    proxies: [DIRECT, SG-Exit, HK-01]
  - name: Games
    type: select
    proxies: [PROXY, DIRECT]
  - name: Dialer proxy
    type: select
    proxies: [HK-01]
rules:
  - DOMAIN-SUFFIX,lan.example,DIRECT
  - DOMAIN-SUFFIX,game.example,Games
  - GEOIP,CN,DIRECT
  - MATCH,PROXY
```

| Ruleset ID | 唯一匹配条件 |
|---|---|
| local | DOMAIN-SUFFIX,lan.example |
| games | DOMAIN-SUFFIX,game.example |
| cn | GEOIP,CN |
| rest | MATCH |

SG-Exit 必须携带 dialer-proxy 值 Dialer proxy，HK-01 不携带该字段。两个节点都只能输出一次。DNS 仍启用，fake-ip-filter 按顺序为 `[+.example.org, +.base.example, +.tail.example]`。将 Games 改名后，第二条目标同步更新。移动 Games 到第一组不改变任何规则顺序。

### 6.3 生命周期

1. **保存草稿**。允许未完成配置，保存结构化诊断。预览用当前快照，不刷新上游，不改变对外成品。使用版本号防止两个浏览器静默覆盖。
2. **发布**。验证所有者、共享接收者和引用关系，冻结候选版本与所需快照 ID。解析基础配置、展开集合、生成节点和组、注入 Dialer、展开规则、处理覆写与信息组。检查名称、环路、空成员、无效目标、兜底及最终 YAML。校验完全由程序完成。
3. **提交**。成功后在短事务中重新检查版本、授权、资源启用状态和变更序号，同时切换 PublishedRevisionId 和 CurrentBuildId。失败保留旧指针与草稿，记录失败原因。禁止旧任务覆盖较新的发布。
4. **自动重建**。仅取已发布 Revision 和最新有效快照。一次发布可对应多次 Build。只有内容变化才触发自动重建。手动重建允许复用快照，配置发布、资源启停及授权变化独立处理。
5. **恢复**。历史版本可作为新草稿重新校验发布。保留期间可查看构建时间、来源版本、状态和错误。无权访问的历史内容不得预览或恢复。

### 6.4 订阅信息

响应头合并和 Sub Info 信息组是两个开关，新建配置默认均开启，旧配置保持原值。仅合计已启用且有有效统计的远程来源，部分来源缺失统计时仍汇总其余来源，分别加总 upload、download、total，取最近有效 expire，缺失值不伪造。本地来源不参与。成品文件名使用安全的 Profile 名称。

开启信息组后才显示子选项，支持汇总、分来源或两者同时展示，展示方式不影响响应头聚合。可配置组名、已用、总量、剩余、到期时间、剩余天数。生成只用于展示的占位节点，避免实际凭据和外部连接，独立生成信息组，避免名称冲突。此步骤在业务候选展开后进行，信息节点不进入任何动态集合。若显示剩余天数，标示以构建时刻为准。

## 7. 后台更新与分布式出口

### 7.1 调度

每个已启用的远程 Source、Ruleset 独立配置手动或定时更新、时区和五段或六段 Cron。记录 NextFetchAt、LastCheckAt、LastSuccessAt、LastChangedAt，时间统一存 UTC。网页提供单项更新、批量刷新、基于现有快照重建。Server 周期扫描到期任务，按资源互斥，手动与自动请求合并。同一 Profile 的多路通知短时合并。启动后补做逾期任务一次，避免补跑所有错过的周期。

| 结果 | 持久化及后续行为 |
|---|---|
| Agent 离线、断开、超时、HTTP 失败 | 记录错误，不替换快照，不回退直连 |
| HTML、解析失败、节点或规则为空 | 标为失败，日志含阶段与原因，保留旧快照 |
| 有效输入未变或 HTTP 304 且有可用快照 | 仅更新检查状态，不写重复快照，不重建 |
| 有效输入变化 | 保存新快照，通知引用它的已发布 Profile |
| 部分源失败 | 失败源继续用上次有效快照并标明时间。任一必需的已启用 Source 或 Ruleset 缺少有效快照时阻止发布和重建 |
| 新快照可解析但组合配置无效 | 留下可定位的构建错误，维持仍满足分发条件的旧成品 |

变化检测使用正文和有效响应元信息的确定性 Hash，忽略 Date 等无关头。只有统计头变化也属于变化。无需节点 Diff 或数量阈值。影响构建的名称前缀、本地内容、配置选项变化也要通知关联 Profile。上游请求设置变化仅对后续拉取生效。无权使用的数据不得作为回退快照。

通过资源变更序号与待重建标志处理并发。新快照和待重建状态一起落库。构建在事务外执行，提交前比对版本，过期结果丢弃并合并下一次任务。服务重启能恢复未完成工作。日志可按时间、对象和阶段筛选，隐藏原始 URL、请求头、正文、密码和 Token。

### 7.2 Agent 契约

管理员为每一台 Agent 分配独立 Token。Agent 主动经 TLS 连接 /hub/agent，使用 SignalR 与 MessagePack。Agent 可以看到完整 URL、认证请求头及返回数据，只部署在受信任环境。Server 负责授权、调度、解析和保存，Agent 只执行有限的 HTTP GET。无需 TCP 隧道、入站端口、WireGuard、独立数据库或通用代理服务。

```mermaid
sequenceDiagram
    participant A as 家庭 Agent
    participant S as Server
    participant U as 上游
    A->>S: 主动认证和注册版本
    S-->>A: 确认连接
    S->>A: Fetch 请求
    A->>U: 家庭侧解析域名并发起 GET
    U-->>A: 状态码、响应头与正文
    A-->>S: 返回结果或受控错误
    S->>S: 校验并更新快照
```

| 操作 | 字段及行为 |
|---|---|
| 注册与保活 | Agent 身份由服务端凭据决定，报告协议版本、应用版本、容量、最近心跳和延迟 |
| Fetch | RequestId、URL、允许的请求头、截止时间、最大响应字节。请求不得放宽 Agent 本地限制 |
| FetchResult | RequestId、HTTP 状态、允许的多值响应头、正文 byte[]、耗时、错误类别。二进制直接传输 |
| Cancel | 按 RequestId 取消实际 HTTP 请求。超时、断线或旧连接回包不再提交 |
| 重连 | 新连接替换同 Token 旧连接，用连接代次防止旧连接注销新连接。首次连接失败及断线均退避重试 |

单 Agent 默认 并发 4、超时 30 秒、最多 5 次重定向、解压后正文上限 16 MiB，均可通过部署配置调整，Server 请求只能收紧 Agent 本地限制。采用单消息传输，Hub 接收上限应覆盖序列化开销并限制并发内存。提供出口连通性测试。Agent 离线不切换其他出口。重连后仅对因离线而失败的定时任务按资源合并补拉一次，遵守启用状态和并发限制。

**出口约束**　Server 和 Agent 对上游仅发起 HTTPS GET，逐跳检查协议，不允许降级，跨域不转发认证信息和自定义私有头。支持 URL Basic 认证及多值请求头。由系统处理 DNS、代理、连接与证书验证，不按目标网段过滤。授权用户可请求出口可达的内网 HTTPS 服务。仅保留出口容量限制，取消每用户固定并发数和启动间隔。

Agent 使用协议 v2 传输多值请求头和结构化错误。两端需同时升级。Agent 与中心服务之间支持 HTTPS，回环和内网 IP 可使用 HTTP，明文链路仅用于可信网络。

## 8. 分发与访问记录

- 一个 Profile 可有多个长期有效 Token。使用安全随机数生成 URL 友好的不可预测值，支持备注、重复复制和永久吊销。复制时按管理端当前的 `location.origin` 拼接拉取路径。换设备无需更新 Profile。已吊销链接不可恢复，所有者可在确认后永久删除该链接及其访问记录。无设备绑定、配额或复杂授权。
- 依需求直接保存可恢复的拉取 Token，不引入复杂应用层加密。仅所有者可显式读取完整链接。数据库、备份、上游凭据与成品均属敏感数据。Agent 的认证凭据可以独立保存摘要。
- 唯一公共拉取入口为 GET /sub/{token}。校验 Token、账户状态、当前成品和实际资源权限。返回成品 YAML 与选定元信息，禁用旧版查询参数和请求触发更新。成功返回 200。Token 不存在或已吊销、账户已禁用、依赖授权被撤销均返回 404。凭据和授权有效但无可分发成品时返回 503。内部异常返回 500。
- 记录访问时间、Token ID、IP、UA、状态码，允许所有者查询历史。仅信任已配置反向代理转发的真实 IP。应用、代理、异常追踪和访问表均不得记录完整链接或原始 Token。未知 Token 不保存输入值。
- 使用 `Cache-Control: private, no-cache` 及 ETag，摘要涵盖成品与有效响应元信息。先鉴权并检查实际依赖的启用状态及成品可用性，再处理条件请求，未变化返回 304，304 也记录访问，不允许公共缓存跨用户复用。

## 9. 数据模型与保留

| 表 | 主要字段或约束 |
|---|---|
| users | Id、唯一用户名、PasswordHash、Role、DisabledAt。数据库约束和业务检查确保唯一管理员 |
| agents | Id、Name、TokenHash、Enabled、LastSeen、Version。活动连接属于进程状态 |
| sources / rulesets | 各自独立。OwnerId、名称、类型、远程设置或本地内容、UA、AgentId、启用状态、计划、检查状态、CurrentSnapshotId。Source 另有前缀，Ruleset 另有可空的 MirrorId、格式选择方式和实际解析格式 |
| mirrors | Id、名称、原始前缀、替换前缀 |
| source_snapshots / ruleset_snapshots | 资源 ID、内容摘要、压缩正文、有效元信息、创建时间，按资源复用相同内容 |
| profiles | OwnerId、名称、草稿版本、PublishedRevisionId、CurrentBuildId、并发版本 |
| profile_revisions | ProfileId、序号、SchemaVersion、配置 JSON、时间、状态。已发布内容不可原地改写 |
| profile_sources / profile_rulesets | 由版本文档提取的依赖索引，随保存或发布原子更新，区分草稿和发布，用于反向查询与权限检查 |
| profile_builds | RevisionId、输入资源与快照清单、状态、压缩 YAML、响应元信息、摘要、时间和诊断 |
| source_grants / ruleset_grants / profile_grants | 各资源 ID 与接收者 UserId 组成联合主键，附创建时间 |
| access_tokens / access_logs | 参见第 8 节，Token 全局唯一，访问记录按 TokenId 和时间索引 |
| task_logs | 类型、对象、触发来源、阶段、开始与结束时间、结果、脱敏错误、关联 ID |

不引入节点表、独立订阅实例、父配置或策略组规则副本。SQLite 开启外键，迁移可重复部署。默认保留每个 Profile 最近 50 个发布版本、5 个成功成品，每个源 3 个不同快照、每个规则集 2 个，任务、失败和访问日志 30 天。管理员可在系统设置中调整保留数量和天数，0 表示永久保留。任务和访问记录支持分页。大正文压缩保存。当前有效、草稿、构建中及仍被保留成品引用的数据不得提前删除。先清理旧成品再回收无引用快照，提供定时与手动清理。备份采用 SQLite 一致性备份，恢复后验证 Token 和当前成品。

## 10. 管理页面与接口

开发时前后端独立启动，发布时同源部署。Profile 页面一次加载工作文档，局部操作保持在客户端，保存时提交完整文档和并发版本。显式保存草稿，有未保存改动时离开页面须提示。所有关键校验由后端再执行。

管理端设计必须使用 `ui-ux-pro-max` 技能。先生成统一设计系统，定义颜色、字体、间距、布局及交互规范，按需补充页面差异。交付前检查响应式布局、键盘可达性、亮色界面对比度、交互反馈及视觉一致性。文案遵循 [项目规约](AGENTS.md#界面文案)。

首版使用简体中文，不引入国际化。桌面端优先，适配移动端。全站固定亮色，不随系统配色切换。节点、基础和覆写 YAML 共用 CodeMirror 6 的亮色高亮、块缩进、格式化、语法检查与全屏编辑功能。格式化由用户手动触发，语法错误时保留原文。所有拖拽排序均提供上移、下移操作。

| 页面 | 用户操作 |
|---|---|
| 概览 | 最近失败、过期快照、离线出口、需处理的配置及快捷入口 |
| 订阅源 | 分栏搜索与编辑、连续添加、批量添加远程地址、本地 YAML、远程连接、出口、计划、前缀、手动更新、只读节点预览、共享 |
| 规则碎片 | 分栏搜索与编辑、连续和批量添加、镜像加速与批量设置、本地简单与原始模式、格式选择方式与实际解析格式、数量、更新日志、引用关系、共享与复制 |
| Profile 列表 | 我的、共享给我、新建、浅复制、共享检查、发布状态、未发布修改、分发入口、删除 |
| Profile 编辑器 | 基础与覆写、来源、集合与精确选择、普通组与中转组、批量建组与成员排序、规则排序、信息组、预览、发布历史 |
| 分发 | 创建、再次复制、吊销、按 Token 查看访问历史、删除已吊销链接及其访问记录 |
| 系统 | 用户、订阅拉取出口、镜像加速、连通性、调度与构建日志、保留设置。按角色隐藏管理操作 |

| 接口族 | 契约 |
|---|---|
| /api/auth、/api/users | 初始化、登录、退出、当前用户、管理员用户管理 |
| /api/agents、/hub/agent | 出口列表、管理、凭据轮换、连通性、SignalR 连接 |
| /api/mirrors、PUT /api/rulesets/mirror | 登录用户可查看镜像和批量调整自有远程碎片的关联。仅管理员可管理镜像和查看关联数量 |
| /api/sources、/api/rulesets | CRUD、预览、POST /{id}/refresh、快照与引用查询，仅 Ruleset 有复制操作 |
| /api/profiles | CRUD、复制、草稿保存、预览、发布、手动重建、版本与构建查询 |
| /api/{resources}/{id}/grants | 查看共享、预检、授予、撤销影响检查与确认 |
| /api/profiles/{id}/tokens、/api/tokens/{id} | 列表、创建、显式读取链接、吊销、访问日志 |
| DELETE /api/tokens/{id}/purge | 仅所有者可删除已吊销的链接，级联删除对应访问记录 |
| /api/tasks、/sub/{token} | 任务状态与脱敏日志、客户端成品分发 |

异步操作返回 202 与任务 ID。并发冲突返回 409。校验错误返回稳定错误码、资源或组 ID、字段路径、行号及可读修复提示。共享检查应报告所有缺失依赖，同时避免向无权者泄露资源详情。


## 11. 部署、许可与交付

使用同一镜像，server 为默认启动模式。以下为两台主机各自的 Compose 示例。SUBLOOM_IMAGE 使用构建产物的相同版本标签，公网上通过 HTTPS 反代，启用 WebSocket 升级并配置受信任代理。示例变量由部署者提供，勿提交真实值。

**中心主机**

```yaml
services:
  server:
    image: "${SUBLOOM_IMAGE}"
    command: ["server"]
    environment:
      ASPNETCORE_HTTP_PORTS: "8080"
      DATA_DIR: /data
    volumes:
      - ./data:/data
    ports:
      - "127.0.0.1:8080:8080"
    restart: unless-stopped
```

**家庭主机**

```yaml
services:
  agent:
    image: "${SUBLOOM_IMAGE}"
    command: ["agent"]
    environment:
      SERVER_URL: "https://sub.example.org"
      AGENT_TOKEN: "${AGENT_TOKEN}"
    restart: unless-stopped
```

Server 持久化数据库及必要的框架密钥。Agent 不初始化数据库、调度器和 Web 监听，不需入站端口或特权。多阶段构建前端与 .NET，启动入口应允许上述 command。记录统一镜像大小、Agent 空闲内存及启动时间，以实测决定将来是否拆包。

代码公开，采用 [MIT + NO CLAUDE License，MITNC-1.0 冻结文本](https://github.com/the-shop/mitnc/blob/v1.1/versions/MITNC-1.0/LICENSE)，标识为 `LicenseRef-MITNC-1.0`。项目建立时按真实权利人填写版权行。勿用上游默认分支的 No Capture 1.1、标准 MIT 或非商业许可证替代。对外说明为 source-available，保留第三方许可与归属。仓库应含 README、LICENSE、配置样例、迁移与备份说明、受支持格式表、测试方法及 GitHub Actions。CI 验证编译、测试、前端类型与构建、容器两种模式，发布流程按仓库授权推送 GHCR。

## 12. Codex 实施顺序与完成条件

每阶段交付可运行增量及对应测试。按依赖顺序推进，不把第一条闭环当作整版完成。测试使用脱敏固定样本和本地受控 HTTPS 服务，不要求真实机场或用户凭据。

| 阶段 | 可验证成果 |
|---|---|
| M1 工程基础 | 新工程、前端同源发布、数据库迁移、管理员初始化和隔离。两个启动模式能独立启动 |
| M2 构建核心 | 本地节点与规则碎片、集合、组、Dialer、规则排序、YAML 保护、信息组。第 6.2 节作为固定回归样例 |
| M3 首次分发 | 管理端编辑、草稿预览、发布、稳定 Token、访问历史。用客户端请求拿到正确 YAML |
| M4 远程更新 | 直连、格式解析、周期与手动刷新、变更检测、依赖重建、失败保留及日志。常见 URI 逐项用测试覆盖 |
| M5 订阅拉取出口 | 真实 Server 与 Agent 进程联调。覆盖断线、替换连接、超时、出站限制及禁止直连回退 |
| M6 共享与交付 | 多用户授权、浅复制、撤销与竞态测试、保留与恢复、双模式容器、文档、许可及 CI |

### 必测验收场景

| 编号 | 操作 | 预期 |
|---|---|---|
| A01 | 两个请求并发初始化，普通用户直接请求管理接口 | 唯一管理员，普通用户无权创建用户或读取 Agent 密钥 |
| A02 | 只共享 Profile，漏掉本地节点或某个规则碎片 | 提示缺失依赖，不产生部分授权。补齐后成功 |
| A03 | 好友复制共享 Profile、加入私有机场、修改策略组 | 原配置不变，外部引用共用。好友不能复制共享 Source，原作者看不到好友机场 |
| A04 | 共享资源更新，随后原 Profile 自身改版 | 共享快照使两个成品更新，原 Profile 改版不传播给副本 |
| A05 | 构建中撤销源授权，随后发送旧链接和带旧 ETag 的请求 | 不返回旧数据或 304，晚到的构建不恢复权限 |
| A06 | 精确选择节点后改变前缀、端口，再修改原始名 | 前两次 ID 稳定，改名后明确提示失效。重名不静默覆盖 |
| A07 | 嵌套集合重复引用、构造循环、空候选、重复 Dialer 绑定 | 稳定去重或报告具体错误路径，不发布无效结果 |
| A08 | 调整组顺序、交错规则碎片、改目标、刷新远程列表 | 保持两条独立顺序，碎片内部顺序不变，no-resolve 在目标后，MATCH 最后 |
| A09 | 只保存草稿，同时触发上游更新，新发布失败 | 更新仅使用已发布 Revision，旧成品与链接可用 |
| A10 | 相同内容重复更新、仅流量变化、空节点、解析错误、离线 | 未变不重建，统计变化重建，后三者保留原快照，有可查错误 |
| A11 | 指定家庭 Agent 并观察受控上游来源，断网再恢复 | 请求只从指定出口发出，离线无直连，重连后可恢复 |
| A12 | 回环 HTTPS、HTTP 降级、超大响应、断线迟到回包 | 接受证书有效的 HTTPS，拒绝降级和超限响应，不落入旧任务，不泄露凭据 |
| A13 | 重复拉取、重新复制、吊销同 Profile 下一个 Token | 不请求上游，能查看 IP、UA、时间，另一链接仍可用 |
| A14 | 关闭信息组、开启剩余与到期显示、切换响应头开关 | 子选项受组开关控制，响应头独立，占位节点不进入代理候选 |
| A15 | 启动两次、清理历史、恢复备份 | 保留有效成品、配置引用与 Token，Agent 无需数据卷 |
| A16 | 对每种声明支持的格式做正反例测试 | 连接字段、名称和类型保持正确，错误可诊断，缺失支持项明确列出 |
| A17 | 复制带认证头的共享远程 Ruleset，修改副本后撤销原共享 | 副本连接配置完整可编辑，独立更新，不继承授权、快照、日志或 Agent Token |
| A18 | 禁用唯一候选来源或含 MATCH 的规则碎片，重建失败后带旧 ETag 请求 | 停止更新，构建排除禁用项，旧成品不返回正文或 304。重新启用并成功重建后恢复 |
| A19 | 禁用资源所有者账户 | 其会话和拉取链接失效，已共享且启用的资源仍更新，接收者可继续使用 |
| A20 | 有效节点混入错误 URI 或同源重名节点，另一个必需来源尚无快照 | 错误批次整体拒绝，旧快照保留，缺少任一必需快照时不能发布 |
| A21 | 过滤未使用节点，保留仅用于中转的节点，对两类组分别测试四种策略 | 输出仅包含必要业务节点和已开启的信息节点，拒绝多层中转，记录客户端实测结果 |
| A22 | 重复绑定碎片，分别尝试缺少、重复或提前出现 MATCH | 拒绝重复绑定，允许保存空规则草稿，发布时恰好一个 MATCH 且位于末尾 |
| A23 | 自动识别和手动指定规则格式，切换信息组展示粒度 | 界面可见实际格式，识别不确定时提示选择。汇总与分来源展示均不改变响应头统计 |
| A24 | 同一资源多次定时更新因出口离线失败，随后 Agent 重连 | 仅合并补拉一次，不刷新无关资源，不回退直连 |
| A25 | 切换系统配色与屏幕宽度，使用键盘排序，带未保存修改离开编辑器 | 界面和编辑器保持亮色，移动端可操作，无需拖拽即可排序，离开前提示保存 |
| A26 | 对不同站点的远程规则批量设置镜像，切换出口、模拟失败并删除镜像 | 预览与请求一致，认证头不转发，失败保留快照，删除后恢复原始地址 |

### 开发交接要点

- 首先实现第 6.2 节固定样例和 A03、A05、A08、A09 的关键不变量。优先复用同一套权限检查、依赖提取与构建函数，避免预览、发布与自动任务各自解释配置。
- 不为方便实现而重新引入继承、内联规则、脚本、旧 API、额外订阅实体或独立规则优先级字段。不要把文档中的接口示例当作用户需要编写的配置语言。
- 首版明确保留的取舍包括可恢复 Token 的数据库风险、共享节点凭据和远程 Ruleset 连接凭据可被接收者保留、Agent 可读上游请求、无真实内核校验。README 要清楚说明这些边界。
- 开发完成时报告实际支持矩阵、运行命令、测试结果、镜像大小和未验证的客户端组合。未做过的 Stash 或 Mihomo 实机测试须明确标注。

## 13. 参考资料

- [旧项目 clash-converter](https://github.com/etnAtker/clash-converter) 与 [示例脚本](https://github.com/etnAtker/clash-converter/blob/HEAD/example/script.js) 提供业务背景，功能取舍以本文为准。
- [Stash 代理链](https://stash.wiki/proxy-protocols/dialer-proxy) 与 [Mihomo 链式代理](https://wiki.metacubex.one/config/proxy-groups/relay/) 用于核对主配置中 dialer-proxy 的目标与限制。
- [OWASP SSRF 防护指南](https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html) 用于检查 Server 和家庭 Agent 的出站请求边界。
- [许可证上游与版本说明](https://github.com/the-shop/mitnc) 用于核对固定版本和许可描述。
