# 数据目录和 SQLite 结构

[文档目录](../README.md) · [备份和恢复](../operations.md) · [数据保留](runtime.md)

Server 在 `DATA_DIR` 下维护一份 SQLite 数据库，启用外键检查，启动时应用 EF Core 迁移。表结构供排查和维护使用。通过管理端或 API 修改业务数据，直接改表可能使引用索引、权限和成品指针不一致。

| 路径 | 内容 |
| --- | --- |
| `subloom.db` | 账户、资源、配置、版本、成品、凭据及业务记录。运行时可能有相邻的 WAL、SHM 文件 |
| `keys/` | ASP.NET Core Data Protection 密钥。管理会话等依赖这些密钥 |
| `backups/subloom-时间-标识.db` | 在线备份。时间为 UTC 的 `yyyyMMdd-HHmmss`，标识为不带连字符的 GUID。备份不包含密钥和文件日志 |
| `logs/` | Server 主日志和错误日志，按日期及大小滚动 |

## 业务表

以下列出 16 张业务表。除两张复合主键表外，主键均为 `Id`。另有 EF 的 `__EFMigrationsHistory`、`__EFMigrationsLock` 和 SQLite 维护的 `sqlite_sequence`。

| 表 | 列 | 含义 |
| --- | --- | --- |
| `users` | `Id, Name, NormalizedName, PasswordHash, Admin, DisabledAt, SessionVersion` | 用户、密码哈希和会话版本 |
| `Agents` | `Id, Name, TokenHash, Enabled, LastSeen, Version` | 出口身份和最近上报信息。在线连接保存在进程内 |
| `Mirrors` | `Id, Name, Original, Replacement` | 规则镜像前缀 |
| `Resources` | `Id, OwnerId, Source, Enabled, Change, Url, Headers, UserAgent, AgentId, Format, Detected, Cron, Zone, NextFetchAt, LastCheckAt, LastSuccessAt, LastChangedAt, ETag, Error, RetryOnConnect, MirrorId, Notice` | 两类资源的公共状态、远程连接选项、调度、检测格式、上游 ETag 和导入提示 |
| `Sources` | `Id, OwnerId, Name, Prefix, SnapshotId` | 订阅源及当前快照 |
| `Rulesets` | `Id, OwnerId, Name, SnapshotId` | 规则碎片及当前快照 |
| `Snapshots` | `Id, ResourceId, Content, Created, UserInfo, Digest` | 按资源存放的快照内容、流量信息和摘要 |
| `Profiles` | `Id, OwnerId, Name, Draft, Version, PublishedRevisionId, CurrentBuildId, Error, Blocked, Change, Pending, Diagnostic` | 草稿、并发版本、当前发布与成品指针、重建和诊断状态 |
| `Dependencies` | `ProfileId, ResourceId, Published` | 三列组成主键。草稿和已发布引用分别记录 |
| `Grants` | `ResourceId, UserId, Created, Automatic` | 前两列组成主键，标识资源或配置对用户的授权。自动授权通过发布引用和配置授权推导依赖方，旧记录默认为手动 |
| `Revisions` | `Id, ProfileId, Document, Created` | 发布时的编排文档。撤权清理会写入移除失效引用后的新版本，构建失败仍保留此版本及发布引用 |
| `Builds` | `Id, RevisionId, Inputs, Content, ETag, Created, UserInfo, UpdateIntervalHours` | 成品、输入快照 ID、下游 ETag、流量头和可选的客户端更新间隔（小时） |
| `Links` | `Id, ProfileId, Token, Note, Revoked, UserId` | 设备链接及吊销状态。UserId 为空时归配置所有者，否则归创建链接的接收者 |
| `AccessLogs` | `Id, TokenId, Created, Ip, Agent, Status` | 下载记录。`Agent` 是客户端 User-Agent |
| `Tasks` | `Id, OwnerId, ResourceId, Trigger, Stage, Started, Ended, Error, MirrorName, Notice` | 资源更新或配置构建的任务结果及导入提示 |
| `Policies` | `Id, Revisions, Builds, Sources, Rulesets, Days` | 保留策略，固定使用记录 1 |

## 关联和约束

- `Profiles.OwnerId`、`Grants.UserId` 引用用户。规范化用户名唯一。管理员有条件唯一索引，检查约束要求管理员的 `DisabledAt` 为空。会话版本变更会使旧会话在校验时失效。
- `Resources.MirrorId` 引用镜像。`Sources` 或 `Rulesets` 通过相同 ID 与资源状态配对。两表的 `SnapshotId` 引用快照，远程首次成功前可以为空。
- 发布版本、设备链接和依赖行引用配置。成品引用发布版本。访问记录引用链接。`Builds.Inputs` 是排序后的快照 ID 数组的 JSON 字符串，应用在下载和清理时解析它。
- 资源与配置的多态授权、配置的当前指针及快照所属资源由应用维护。引用索引覆盖关联来源、绑定规则和集合中直接引用的来源或精确节点的来源。
- 链接令牌和 Agent 令牌哈希分别有唯一索引。辅助索引覆盖下一次拉取时间、资源引用、资源与快照摘要、链接与访问时间。

## 内容与凭据

草稿、发布文档和草稿诊断使用 JSON。快照用内容、空字节和流量信息计算 SHA-256 摘要，同一资源可复用已有快照。内容达到 4096 个字符或以内部压缩标记开头时，采用 Brotli 压缩和 Base64 编码。成品正文用 GZip 压缩。

Agent 凭据只存哈希。订阅令牌由 32 个随机字节经 Base64URL 编码生成，数据库保留可读取的值。上游地址、请求头、节点内容及成品也可能含有秘密。保护数据库、备份和密钥目录的读取权限。

结构依据见[数据库上下文](../../src/Subloom.Server/Persistence/SubloomDbContext.cs)、[实体](../../src/Subloom.Server/Persistence/Entities/)、[约束](../../src/Subloom.Server/Persistence/Configurations/)、[迁移快照](../../src/Subloom.Server/Migrations/AccountsModelSnapshot.cs)、[快照存储](../../src/Subloom.Server/Persistence/SnapshotStorage.cs)和[清理逻辑](../../src/Subloom.Server/Services/Maintenance/MaintenanceService.cs)。
