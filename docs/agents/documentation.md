# 文档维护指南

[项目规约](../../AGENTS.md) · [文档目录](../README.md) · [UI/UX 设计指南](ui-ux.md)

适用于 README、用户手册、运维说明和维护者指南。用户文档描述当前工作树中可以使用的功能。设计规格用于理解意图，功能是否存在、默认值和失败行为须以实现为准。

## 先确定读者与落点

沿用 Diátaxis 的四类文档。一个页面处理一种主要阅读目的。相同事实集中在一处，其他页面用相对链接引用。

| 用户的问题 | 落点 | 写法 |
| --- | --- | --- |
| 怎样第一次跑通 | [快速入门](../tutorial/first-subscription.md) | 一条从空库到可验证结果的最短路径。给出样例、预期结果和收尾步骤 |
| 怎样完成具体任务 | [操作指南](../how-to/)、[部署与恢复](../operations.md) | 写清角色、前提、入口、操作、结果与失败后的下一步。在不可逆操作前说明影响 |
| 这个值怎么填、范围是什么 | [参考手册](../reference/)、[输入格式](../compatibility.md)、[界面操作](../interface.md) | 给出字段、类型、单位、默认值、选项、空值行为、权限、限制和错误结果 |
| 为什么会这样 | [原理说明](../explanation/lifecycle.md) | 解释对象关系、执行顺序、边界和失败时保留的状态 |
| 维护时要注意什么 | [维护者指南](./) | 给出约束、源码入口和验收方法，由根目录 AGENTS.md 索引 |

仓库 README 只保留项目用途、必要环境、启动命令、数据风险、导航和许可。详细目录放在 [docs/README.md](../README.md)。新文件名用小写英文和短横线，沿用已有页面路径，避免破坏外部链接。

## 找到行为的证据

1. 查看 `git status --short` 和相关差异。明确实际工作树、运行产物和设计基线的区别。保留用户改动。
2. 先找用户可见的动作。沿组件事件、Store 请求、服务端路由、核心处理、数据写入、后台任务和返回结果追踪。把主要任务、权限和源码入口列入[功能清单](../reference/features.md)。
3. 把“表单默认”“省略字段”“显式空值”“部署文件覆盖”分开核对。例如，页面新建远程资源后另发刷新请求，直接调用创建接口只保存设置。
4. 核实取消、禁用、失权、重试、部分成功、并发冲突以及删除后仍保留的数据。只有按钮名称或类型声明时，继续查实际处理代码。
5. 先写参数和行为，再写任务步骤。用户手册只保留最终用法。不要把需求编号、开发过程、待办、计划能力或未复现的猜测写进正文。

| 变更范围 | 至少核对 | 主要同步页 |
| --- | --- | --- |
| 启动和发布 | [脚本](../../run.ps1)、[Host](../../src/Subloom.Host/)、[Dockerfile](../../Dockerfile)、[Compose](../../deploy/)、[CI](../../.github/workflows/ci.yml) | 入门、部署、运行参数、开发 |
| 输入和更新 | [资源表单](../../web/src/features/resources/ResourceView.vue)、[导入](../../src/Subloom.Core/Imports.cs)、[请求](../../src/Subloom.Contracts/Transport/PublicHttp.cs)、[调度](../../src/Subloom.Server/Background/UpdateScheduler.cs) | 资源操作、资源参数、输入格式、排错 |
| 配置和发布 | [初值](../../web/src/features/profiles/ProfileStudio.vue)、[预设](../../web/src/features/profiles/default.yaml)、[构建](../../src/Subloom.Core/ProfileBuilder.cs)、[重建](../../src/Subloom.Server/Services/Profiles/ProfileBuildService.cs) | 编排、配置字段、入门、原理 |
| 权限和接口 | [路由](../../src/Subloom.Server/Api/)、开发环境 OpenAPI、[生成类型](../../web/src/api/api.d.ts)、实际响应 | 账户与共享、接口、脚本示例 |
| 持久化和回收 | [实体](../../src/Subloom.Server/Persistence/Entities/)、[约束](../../src/Subloom.Server/Persistence/Configurations/)、[迁移](../../src/Subloom.Server/Migrations/)、[清理](../../src/Subloom.Server/Services/Maintenance/MaintenanceService.cs) | 数据存储、保留策略、恢复 |
| 交互和文案 | [页面组件](../../web/src/)、[浏览器用例](../../web/e2e/local.spec.ts)、实际显示文本 | 功能清单、界面操作、相关教程和指南 |

## 写作约定

- 用读者的目标做标题，先说在哪操作。控件名与页面一致，写成“配置 → 分发”。区别订阅源、节点集合、代理组、规则碎片、草稿、发布版本、成品和链接。
- 一步一个主要动作，写明成功后能看到什么。用条件说明例外。例如“定时任务因出口离线失败时，重连后会补拉”。避免“系统会智能重试”。
- 用简体中文、中文标点和短句。中文与英文、数字之间留空格。命令、路径、字段、状态码和字面值用行内代码。代码块标注语言，保留可复制的原始缩进。
- 命令写明终端、工作目录和前置条件。说明哪些命令会清空目录、重写生成文件或改变服务状态。示例使用保留域名和虚构凭据。不得从截图、日志、真实数据库粘贴地址、令牌和节点密码。
- 需要查阅写作方法时可参考 [code-documentation](https://github.com/bytedance/deer-flow/blob/main/skills/public/code-documentation/SKILL.md)、[documentation-writer](https://github.com/github/awesome-copilot/blob/main/skills/documentation-writer/SKILL.md) 和 [zh-tech-writing](https://github.com/leter/zh-tech-writing)。

## 验证和交付

按受影响范围选择检查。临时副本、数据库、导出文件和日志放在项目根目录已忽略的 `.agent-tmp/`。发布前确认目标目录，避免覆盖使用中的 `dist/`。数据库用独立的 `DATA_DIR`，容器用独立的项目名和卷。

- [ ] 在干净副本按[开发指南](../how-to/development.md)验证相关安装、启动和测试命令。直接从 Markdown 取出 YAML、规则和脚本执行，核对正文、状态码和关键字段。
- [ ] 涉及接口时，对照开发环境 `/openapi/v1.json` 的 `paths`，按方法和路径比较。另查 query、请求体、权限、错误与只在运行时生成的响应。不要只数接口总数。
- [ ] 涉及数据结构时，对迁移后的测试库核对 `sqlite_master`、`PRAGMA table_info` 和外键。恢复到空目录后验证登录和原链接，运行 `PRAGMA integrity_check` 与 `PRAGMA foreign_key_check`。
- [ ] 对照实际结果更新[验证范围](../reference/verification.md)。区分静态检查、自动化、受控端到端测试和真实部署。没有验证的场景明确标注，不沿用无法重现的通过结论。
- [ ] 从功能清单逐项回查操作页和参考页，再从变动的页面、路由、环境变量和部署文件反查遗漏。检查目录入口、相对链接、代码围栏、表格列数、敏感信息与 `git diff --check`。
- [ ] 结束仅为验证启动的进程，清理专用容器和测试凭据，确认提交范围。纯文档任务不修改业务代码、锁文件和生成类型。
