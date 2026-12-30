# 节点和规则输入格式

[文档目录](README.md) · [资源参数](reference/resources.md) · [验证范围](reference/verification.md)

## 节点 YAML

本地订阅源和远程 YAML 都接受非空节点数组，或顶层含 `proxies` 数组的单份 YAML。完整配置中的其他字段不进入节点列表。支持 YAML 合并键，禁止循环别名。每个元素必须是对象。

| 字段 | 校验和处理 |
| --- | --- |
| `name` | 非空标量，同一来源内原名唯一。前缀直接加在原名前面 |
| `type` | 非空标量。YAML 输入没有 URI 协议白名单限制 |
| `server` | 非空标量。类型为 `direct`、`reject`、`dns`、`pass` 或节点含 `peers` 时可省略 |
| `port` | 需要 `server` 且不含 `ports` 时必须提供，范围 1 至 65,535。上行列出的例外类型、含 `peers` 或 `ports` 的节点跳过单端口检查 |
| 协议字段 | 由客户端解释。节点的 `name` 会重新写入，落地节点还会写入 `dialer-proxy` |

结构校验不保证密码、协议参数或网络可用。应给带前导零的密码和标识符加引号。本地示例见[首次发布](tutorial/first-subscription.md)。

## 远程节点格式

远程读取先去掉开头的字节顺序标记和首尾空白，拒绝空内容和以 `<` 开头的内容。首行不含 `://` 且整段符合 Base64 字符范围时，尝试解码。接受标准和 URL 安全字母表，可省略末尾填充。解码后的 YAML 显示为 `YAML`，编码的 URI 列表显示为 `Base64`。

URI 列表每行一条，忽略空行。除 VMess 和 SSR 外，节点名来自 `#` 后的片段。地址须提供有效主机和端口。单行解析失败或同源重名会让本次更新失败。

| URI 类型 | 实际读取的字段 |
| --- | --- |
| `ss` | 用户信息为 `cipher:password` 或相应 Base64，也支持整体编码的 `cipher:password@host:port`。`plugin` 用分号分隔。`obfs-local`、`simple-obfs`、`obfs` 统一成 `obfs`，这三种插件的 `obfs` 和 `obfs-host` 转为 `mode` 和 `host`。无等号的插件参数取 `true` |
| `ssr` | Base64 中读取主机、端口、协议、加密、混淆、密码和 `remarks`。支持 `obfsparam`、`protoparam` |
| `vmess` | Base64 JSON。`ps`、`add`、`port`、`id`、`scy`（默认 `auto`）、`aid`（默认 0）、`tls`、`sni`、`net`、`host` 和 `path`。`tls` 值为 `tls` 时开启 |
| `vless` | 用户信息作为 UUID。读取 `flow`、`security` 和传输字段。`tls` 或 `reality` 开启 TLS。Reality 必填 `pbk`，`sid` 默认空字符串 |
| `trojan` | 用户信息作为密码，支持传输字段 |
| `hysteria` | `auth` 优先于用户信息。速率优先读 `upmbps`、`downmbps`，其次读 `up`、`down`。另读 `protocol`、`obfs` |
| `hysteria2`、`hy2` | 用户信息作为密码，读取 `obfs`、`obfs-password`，输出类型为 `hysteria2` |
| `tuic` | 用户信息为 `uuid:password`，另读 `congestion_control`、`udp_relay_mode` |
| `anytls` | 用户信息作为密码 |

除 VMess 和 SSR 外，还读取 `sni`（缺失时取 `peer`）、`fp`、逗号分隔的 `alpn`。`insecure` 或备用字段 `allowInsecure` 值为 `1` 或 `true` 会在节点上输出 `skip-cert-verify: true`。这项不改变 Subloom 拉取上游时的证书校验。

VMess 使用 `net`，VLESS 和 Trojan 使用 `type` 选择传输。空值或 `tcp` 不加传输选项。`ws` 和 `httpupgrade` 读取 `path` 与 `host`，后者输出 WS 加升级标记。VLESS 和 Trojan 未提供路径时使用 `/`，VMess 缺失路径时取空字符串。`http`、`h2` 可用逗号分隔主机，空路径用 `/`。`grpc` 服务名取 `serviceName`，VMess 取 `path`。其他传输值会导致转换失败。需保留未映射参数时优先使用节点 YAML。

## 本地规则和 classical

一行一条匹配条件。跳过空行和以 `#` 开头的行。使用英文逗号，不写代理组名。目标在配置里绑定。以下示例可作为一个本地规则碎片。

```text
DOMAIN-SUFFIX,example.org
IP-CIDR,192.0.2.0/24,no-resolve
```

| 类型 | 可用关键字 |
| --- | --- |
| 域名 | `DOMAIN`、`DOMAIN-SUFFIX`、`DOMAIN-KEYWORD`、`DOMAIN-WILDCARD`、`DOMAIN-REGEX` |
| 进程 | `PROCESS-NAME`、`PROCESS-PATH`、`PROCESS-NAME-REGEX`、`PROCESS-PATH-REGEX`、`PROCESS-NAME-WILDCARD`、`PROCESS-PATH-WILDCARD` |
| 地理和站点 | `GEOIP`、`SRC-GEOIP`、`GEOSITE` |
| 地址和自治系统 | `IP-CIDR`、`IP-CIDR6`、`SRC-IP-CIDR`、`IP-ASN`、`SRC-IP-ASN`、`IP-SUFFIX`、`SRC-IP-SUFFIX` |
| 端口和网络 | `DST-PORT`、`SRC-PORT`、`IN-PORT`、`NETWORK`、`DSCP` |
| 用户与入站 | `UID`、`IN-TYPE`、`IN-USER`、`IN-NAME`、`REMATCH-NAME` |
| 逻辑组合 | `AND`、`OR`、`NOT` |
| 兜底 | `MATCH` 单独一行，无参数 |

规则类型不区分大小写，生成配置时统一使用大写。例如 `match` 与 `MATCH` 都表示兜底规则。除 `MATCH` 外，匹配条件不能为空。地址、自治系统和 GEOIP 规则可附加 `no-resolve`、`src`，同一选项只能出现一次。构建时目标位于选项之前。正则条件中的逗号属于表达式，例如 `DOMAIN-REGEX,^node[0-9]{1,3}\.example$`。Subloom 检查规则结构，正则语法和具体匹配值由客户端解释。

逻辑组合的子条件各用一对括号包裹，例如 `AND,((NETWORK,TCP),(DST-PORT,443))`。`NOT` 只接受一个子条件。子条件不能使用 `MATCH`。本地碎片存在不支持的类型时，保存会提示行号。

## 远程规则

可传纯文本，或带 `payload` 数组的 YAML 映射。首个有效行以 `payload:` 开头或正文以 `{` 开头时按映射读取，数组项须为标量。以下示例选择 `domain`。

```yaml
payload:
  - example.org
  - '+.example.net'
  - '*.example.com'
```

| 选择 | 识别或转换方式 |
| --- | --- |
| `auto` | 逐项满足同一类条件时，依次尝试下列三种格式。无法判定时要求手选 |
| `classical` | 有条目包含逗号或整行为 `MATCH` 时按经典规则逐行解析。不要附加分流目标 |
| `ipcidr` | 每行须能解析为 IP 网络前缀。自动补 `IP-CIDR` 或 `IP-CIDR6` |
| `domain` | 自动判断要求每行含点且不含逗号、斜线或冒号。普通主机名转 `DOMAIN`，`+.` 前缀转 `DOMAIN-SUFFIX`。含 `*` 或 `?` 且通配符替换后为合法 DNS 名的条目转 `DOMAIN-WILDCARD` |

手动选择会跳过自动判断，仍要通过对应的转换及规则检查。远程碎片只保留解析后的规则内容。Subloom 构建时展开它们，客户端无需另行下载这些碎片。

远程碎片跳过不支持的类型，包括 `URL-REGEX`、需要外部规则提供者的 `RULE-SET` 和需要子规则目标的 `SUB-RULE`。逻辑组合包含不支持的子条件时跳过整条组合，保留其他规则的原始顺序。至少有一条可用规则且没有格式错误时，任务成功，详情显示导入和跳过数量。没有可用规则或遇到格式错误时，更新失败并保留上次成功的快照。

实现见 [Imports.cs](../src/Subloom.Core/Imports.cs)、[RuleSyntax.cs](../src/Subloom.Core/RuleSyntax.cs)、[YamlConfig.cs](../src/Subloom.Core/YamlConfig.cs) 和 [ProfileBuilder.cs](../src/Subloom.Core/ProfileBuilder.cs)。
