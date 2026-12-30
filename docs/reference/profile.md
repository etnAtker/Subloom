# 配置、策略和覆写

[文档目录](../README.md) · [编排步骤](../how-to/profiles.md) · [输入格式](../compatibility.md)

以下默认值来自管理端“新建配置”。直接调用接口时，请提交完整的 `document` 对象。页面为集合和组创建独立的 GUID，引用使用 ID，输出使用名称。

## 配置文档

| 字段 | 页面初值 | 规则 |
| --- | --- | --- |
| `name` | 空 | 草稿外层的配置名称，必填。用于列表和下载文件名 |
| `version` | `0` | 草稿外层的并发版本。修改已有配置时使用服务端返回值 |
| `schemaVersion` | `1` | 构建只接受 1 |
| `baseYaml` | [默认预设](../../web/src/features/profiles/default.yaml) | 字符串，空白等同空对象。只能有一份 YAML 映射 |
| `overrideYaml` | 空字符串 | 同样要求映射，合并方式见下文 |
| `sourceIds` | 当前可见的全部订阅源 ID | 新建时取一次，后续新增来源需另行勾选。禁用项在构建时排除 |
| `collections` | `[]` | 节点集合，按 `inputs` 顺序展开 |
| `groups` | 一个名为 `PROXY` 的普通 `select` 组，只有 `DIRECT` | 决定自定义代理组之间的顺序。有可展示的订阅信息时，信息组排在它们之前 |
| `ruleBindings` | `[]` | 按数组顺序匹配，发布前补齐末尾的 `MATCH` |
| `infoOptions` | 客户端更新间隔留空，合并流量响应头和按来源显示信息组均开启 | 接口省略整个对象时，不生成信息组，也不下发流量和更新间隔响应头 |

## 基础 YAML 与覆写

预设直接写入草稿。恢复默认只替换 `baseYaml`。下表是预设的具体取值，实际功能由客户端解释。Subloom 不启动这些监听服务。

| 键 | 预设值 |
| --- | --- |
| `mode`、`mixed-port` | `rule`、`7897` |
| `allow-lan`、`log-level`、`unified-delay` | `false`、`info`、`true` |
| `dns.enable`、`dns.ipv6`、`dns.prefer-h3`、`dns.use-system-hosts` | `true`、`false`、`false`、`false` |
| `dns.cache-algorithm`、`dns.enhanced-mode`、`dns.fake-ip-range` | `arc`、`fake-ip`、`198.18.0.1/16` |
| `dns.fake-ip-filter` | `+.lan`、`+.local`、`*.arpa`、`time.*.com`、`ntp.*.com`、`+.msftconnecttest.com`、`+.msftncsi.com`、`localhost.ptlogin2.qq.com`、`localhost.sec.qq.com`、`localhost.work.weixin.qq.com` |
| `dns.default-nameserver` | `223.5.5.5`、`1.2.4.8` |
| `dns.nameserver` | `https://1.1.1.1/dns-query`、`https://8.8.4.4/dns-query`、`https://208.67.222.222/dns-query` |
| `dns.proxy-server-nameserver`、`dns.direct-nameserver` | 两项都使用 `https://223.5.5.5/dns-query` 和 `https://doh.pub/dns-query` |
| `dns.respect-rules` | `true` |
| `dns.nameserver-policy` | 键 `geosite:private,cn` 指向 `https://223.5.5.5/dns-query` |
| `profile.store-selected` | `true` |

根级 `proxies`、`proxy-groups`、`rules` 由构建器生成，基础与覆写均不可设置。增删操作符只在覆写中解析，也不能用于这三个根级字段。其他客户端字段可写在 YAML 中。Subloom 不枚举客户端全部字段，也不检查具体内核版本的支持情况。

| 覆写写法 | 结果 |
| --- | --- |
| `key: value` | 普通值替换旧值。映射递归合并，数组整体替换 |
| `-key: null` | 删除同层键，右侧值不参与判断 |
| `+key: [a]` | 在原数组前插入 |
| `key+: [a]` | 在原数组后追加 |

增补数组时，原键可不存在，存在时必须是数组。新值也必须是数组。按书写顺序合并，不自动去重。以下覆写更改端口、追加 DNS 过滤项并移除缓存算法。

```yaml
mixed-port: 7890
dns:
  fake-ip-filter+:
    - '+.example.org'
  -cache-algorithm: null
```

## 节点集合

| 属性 | 默认值和约束 |
| --- | --- |
| `id`、`name` | ID 用于引用。手动新建名称为空，批量创建沿用来源名，同名时追加编号。集合名不写入客户端代理组 |
| `inputs` | 初始为空。支持整个关联来源、其他集合和精确节点，按顺序展开。不能形成循环 |
| `include`、`exclude` | 空表示不限制。按加前缀后的节点名执行 .NET 正则，默认区分大小写，单次匹配超时 1 秒。先包含再排除 |
| `protocols` | 未设置或空数组表示全部。页面用英文逗号分隔，去除两端空白和空项。与节点 `type` 精确匹配 |
| `isDialer` | 默认 `false`。开启后标记为落地集合 |
| `dialerGroupId` | 默认空。每个落地集合须选择一个中转组，多个普通组引用该集合时共用此选择 |

集合在筛选后按节点 ID 去重，保留第一次出现的位置。即使集合未加入组，构建时也会展开检查。节点 ID 由来源 GUID、空字节和原始节点名的 UTF-8 字节计算 SHA-256 得到，使用小写十六进制。原名或来源 ID 变化会让精确引用失效，改前缀只影响显示名和按名称筛选。

### 引用对象

| `kind` | 其他字段 | 用途 |
| --- | --- | --- |
| `source` | `id` 为关联来源 ID | 集合输入 |
| `node` | `sourceId` 和 `nodeId` | 集合输入。节点 ID 从预览接口取得 |
| `collection` | `id` 为集合 ID | 集合输入或组成员 |
| `group` | `id` 为普通组 ID | 普通组成员或规则目标 |
| `builtin` | `name` 为 `DIRECT`、`REJECT` 或 `REJECT-DROP` | 普通组成员或规则目标 |

接口还能解析集合输入 `all`、`allLocal`、`allRemote`，范围限已关联来源。管理端打开时会将它们展开成具体来源引用。新建表单只提供显式来源选择。

## 代理组

手动新建组使用 `kind: normal`、`strategy: select` 和空的 `members`。组的 `id` 和集合 ID 一样使用 GUID。名称 `name` 不能留空，不能有控制字符或英文逗号。组名、内置名称、输出节点名称和启用的信息组名不能冲突。一个组展开后至少有一个成员。成员按名称去重，保留首次出现顺序。

| 策略 | 客户端类型 | 可填写的策略参数 |
| --- | --- | --- |
| 手动选择 | `select` | 无参数输入区 |
| 延迟测试 | `url-test` | `url`、`interval`、`timeout`、`tolerance` |
| 故障转移 | `fallback` | `url`、`interval`、`timeout` |
| 负载均衡 | `load-balance` | `url`、`interval`、`timeout`、`strategy` |

`url` 是客户端测速地址，`interval` 单位为秒，`timeout` 和 `tolerance` 单位为毫秒。默认留空，清空即移除此项。页面不限定这些数字的上下界。测速和切换由客户端执行。

均衡策略可选 `consistent-hashing`、`round-robin` 和 `sticky-sessions`。下拉框默认显示第一项，未写入时成品可省略此键。组对象的 `strategy` 决定客户端 `type`，均衡算法则保存在 `extraYaml` 内的 `strategy`。

策略参数以 YAML 映射字符串保存在 `extraYaml`。不允许覆盖 `name`、`type`、`proxies`。切换策略隐藏输入框时，已存参数仍可能随组输出。需要清除时先在对应策略下清空并预览。

批量建组至少要选一个初始成员。组名取碎片名，英文逗号替换为中文逗号，与内置目标或已有组重名时从 ` (2)` 开始追加编号。预览时再检查与节点和信息组的冲突。

普通组允许嵌套其他普通组，禁止循环。`kind: dialer` 的中转组只接受普通集合，不能供其他组直接引用或用作规则目标。接口兼容中转组的 `targetCollectionIds`，页面使用集合上的 `dialerGroupId`。

## 规则关联

每项包含 `rulesetId` 和 `target`。目标只能是普通组或内置目标。新绑定默认指向 `DIRECT`，自动插到含 `MATCH` 的碎片之前。一个碎片最多绑定一次。展开后必须恰好有一条 `MATCH`，且处在最后一行。组顺序不影响规则顺序。

## 订阅信息

“客户端更新间隔（小时）”对应 `infoOptions.updateIntervalHours`，填写正整数，留空时由客户端决定。发布后通过 `Profile-Update-Interval` 下发，是否采用取决于客户端。此设置不改变服务器拉取上游的计划。

`infoOptions.generateUserInfoHeader` 控制是否返回合并的 `Subscription-Userinfo`。`infoOptions.group` 为 `null` 时不显示信息组。两个开关互不依赖。关闭显示后再打开时，页面会重置信息组字段为下表初值。页面打开缺少 `infoOptions` 的文档时会补上“合并流量响应头”开启、“显示信息组”关闭的设置。

| 组字段 | 默认值 | 含义 |
| --- | --- | --- |
| `name` | 订阅信息 | 非空且不能重名 |
| `mode` | `source` | `total` 汇总、`source` 按来源、`both` 两者都显示 |
| `used`、`expire` | 均为 `true` | 流量、到期日期 |
| `total`、`remaining`、`days` | 均为 `false` | 兼容旧配置。前两项任一开启时显示流量，最后一项开启时显示到期日期 |

只统计已关联且启用的远程来源。上游头按分号拆分，键名不区分大小写，同一段头内重复的有效字段取后值。`upload`、`download`、`total` 取非负 64 位整数，单位为字节，按字段求和。`expire` 接受 1 至 253,402,300,799 的 Unix 秒数，汇总取最早时间。无有效字段就省略响应头。

信息组和信息节点分别排在组列表和节点列表的开头。每个来源最多两行。上传、下载和总量齐全时显示“来源名 · 1/300 GiB”，斜线前是上传与下载之和，最多保留两位小数。有到期时间时按 UTC+8 显示“来源名 · 01/31”。汇总行省略名称和分隔符。信息行以 `127.0.0.1:1` 的 SOCKS5 占位节点呈现，不可用于代理流量。展示行重名时会追加编号。没有可展示的行时，不输出信息组，也不占用组名。

依据见[表单初值](../../web/src/features/profiles/ProfileStudio.vue)、[批量创建](../../web/src/features/profiles/profileSetup.ts)、[策略参数](../../web/src/features/profiles/nodes/GroupOptions.vue)、[数据结构](../../src/Subloom.Core/Configuration.cs)、[合并](../../src/Subloom.Core/YamlConfig.cs)、[节点选择](../../src/Subloom.Core/NodeSelection.cs)、[构建](../../src/Subloom.Core/ProfileBuilder.cs)和[统计](../../src/Subloom.Core/SubscriptionInfo.cs)。
