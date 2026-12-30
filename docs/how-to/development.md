# 构建、联调和运行测试

[文档目录](../README.md) · [代码组织](../agents/code-organization.md) · [部署](../operations.md) · [验证范围](../reference/verification.md)

## 准备环境

在仓库根目录使用 PowerShell 7。安装 .NET 10 SDK（[global.json](../../global.json) 按 `latestFeature` 选取版本）、Node.js 22、Bun 1.2.23。容器测试还需要可运行 Linux 容器的 Docker。用以下命令核对版本并还原依赖。

```powershell
dotnet --version
node --version
bun --version
bun install --cwd web --frozen-lockfile
dotnet tool restore
```

本地工具清单 [dotnet-tools.json](../../dotnet-tools.json) 提供 EF Core CLI。项目公共构建选项见 [Directory.Build.props](../../Directory.Build.props)，依赖版本见 [Directory.Packages.props](../../Directory.Packages.props)。

## 选择构建入口

| 命令 | 用途 |
| --- | --- |
| `./build.ps1` | 按锁文件安装依赖，执行 `dotnet publish src/Subloom.Host -c Release` |
| `./run.ps1` | 构建后执行 `dotnet ./dist/Subloom.Host.dll server` 并传入监听地址。`-Urls` 默认 `http://127.0.0.1:5180` |
| `bun run --cwd web build` | 单独检查 Vue 模板、执行 `vue-tsc --noEmit`，再用 Vite 打包到 `web/dist/`。不更新已发布的站点 |

[Host 项目](../../src/Subloom.Host/Subloom.Host.csproj)发布到根目录 `dist/`，发布前会清空该目录。遇到目录链接或发现其中有 `data/`、`subloom.db` 时会拒绝清理。先停止服务并妥善迁出数据。`bin/` 和 `obj/` 是编译中间目录。

发布阶段执行前端构建，并把 `web/dist/` 复制到 `wwwroot/`。MSBuild 属性 `SkipWebBuild` 默认未设置。`-p:SkipWebBuild=true` 仅跳过前端构建，仍会复制已有产物。[Dockerfile](../../Dockerfile) 在独立构建阶段准备好网页后使用该开关。

## 分开启动前后端

终端一启动后端。未指定 `DATA_DIR` 时，该命令使用编译输出目录下的 `data/`，与发布版分开。

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/Subloom.Host -- server --urls http://127.0.0.1:5080
```

终端二启动 Vite，打开它显示的本机地址。

```powershell
bun run --cwd web dev
```

[Vite 配置](../../web/vite.config.ts)将 `/api` 和 `/sub` 转发到 `http://127.0.0.1:5080`。Agent 应连接后端。开发环境提供 [OpenAPI](http://localhost:5080/openapi/v1.json)。后端接口变动后可在另一终端执行 `bun run --cwd web api` 写入 `web/src/api/api.d.ts`。检查生成差异，避免手改生成文件。

## 运行检查

```powershell
dotnet test -c Release
bun run --cwd web lint
bun run --cwd web typecheck
bun run --cwd web test
./build.ps1
bun run --cwd web e2e
```

- `lint` 含 Vue 模板检查及 ESLint，警告也会导致失败。[前端脚本](../../web/package.json)中的 `lint:fix` 和 `format` 会修改文件。仅核查时无需执行。[VS Code 设置](../../.vscode/settings.json)将 ESLint 工作目录设为 `web/`，检查 JavaScript、TypeScript 和 Vue 文件。
- [Playwright](../../web/playwright.config.ts) 默认使用 `BROWSER_CHANNEL=msedge`。它从 `dist/` 启动独立 Server，占用 `127.0.0.1:5197`，测试数据写入 `.agent-tmp/test-<随机 ID>/`。用例超时 30 秒，断言超时 4 秒。
- 要使用 Chromium，在 `web/` 内运行 `bunx playwright install chromium`，回到根目录，设置 `$env:BROWSER_CHANNEL = 'chromium'` 后执行端到端测试。Linux CI 安装时另带 `--with-deps`。

完成 Release 编译后，可以只检查模型是否与迁移一致。

```powershell
dotnet ef migrations has-pending-model-changes --project src/Subloom.Server --startup-project src/Subloom.Host --configuration Release --no-build --no-color
```

## 检查容器与发布流程

```powershell
docker build -t subloom:verify .
./tests/ContainerSmoke.ps1
```

[冒烟测试](../../tests/ContainerSmoke.ps1)的 `-Image` 默认为 `subloom:verify`。脚本启动临时 Server，初始化账户，注册并启动 Agent，检查上线和连接响应，最后停止测试容器。

[CI](../../.github/workflows/ci.yml) 在推送和拉取请求时验证 Linux x64 构建。`dotnet test` 生成 Release 程序，`dotnet publish --no-build` 复用编译结果并构建一次管理端。Playwright 和容器冒烟测试使用同一份应用。NuGet、Bun 依赖目录和 BuildKit 层分别缓存。

[Dockerfile](../../Dockerfile) 支持 Linux AMD64 和 ARM64。直接执行 `docker build` 会从源码构建。CI 通过名为 `packages` 的 [BuildKit 构建上下文](https://docs.docker.com/reference/cli/docker/buildx/build/#build-context)提供 `amd64/` 或 `arm64/` 发布目录，跳过源码阶段。出现版本标签时，[打包脚本](../../.github/scripts/package.ps1)复用管理端文件生成各平台 ZIP。发布前还会在 [原生 ARM64 运行器](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)上验证 ARM64 容器。

## 构建版本号

[发布工作流](../../.github/workflows/ci.yml)识别版本标签后，在首次编译前将去掉 `v` 的版本写入 `SUBLOOM_VERSION`。例如标签 `v1.2.3-rc.1` 对应程序版本 `1.2.3-rc.1`。Linux x64 的发布命令使用 `--no-build`，复用测试阶段的程序集。其他平台继承同一构建变量。打包前逐个平台核对 `Subloom.Contracts.dll` 的产品版本，和标签不符时停止打包。

[公共构建属性](../../Directory.Build.props)默认使用 `0.0.0-dev`。从 Git 工作区构建时，.NET SDK 会将提交哈希附加到产品版本。启动日志记录完整值，开发版界面只保留前 7 位哈希。正式版和预发布版界面保留版本号和预发布后缀，省略哈希。查看 [Server 和 Agent 的版本读取逻辑](../../src/Subloom.Contracts/BuildVersion.cs)。

直接从源码构建镜像时，Docker 上下文不包含 Git 历史。需要记录提交时传入 `SourceRevisionId`，需要指定产品版本时再传入不带 `v` 的 `SUBLOOM_VERSION`。以下命令在 PowerShell 中构建开发镜像。

```powershell
docker build --build-arg SourceRevisionId=$(git rev-parse HEAD) -t subloom:dev .
```

单独改变镜像标签或在容器启动时设置变量不会修改程序版本。

## 推送版本标签

Git 标签是指向特定提交的独立引用。`git tag -a` 默认给当前 `HEAD` 加附注标签，不会带上尚未提交的文件。普通的 `git push origin main` 不会默认推送新标签。

先用 `git remote -v` 核对目标。如果还没有 `origin`，先在 GitHub 创建空仓库，将下方地址替换为实际地址再执行一次。

```powershell
git remote add origin https://github.com/OWNER/Subloom.git
```

假设要发布的提交已经是本地 `main` 的最新提交。先检查分支、提交内容和版本号。下面的推送会触发实际发布。

```powershell
git switch main
git status --short
git log -1 --oneline
git tag -a v1.2.3 -m "发布 v1.2.3"
git push --atomic origin main v1.2.3
```

`--atomic` 要求分支和标签要么同时更新，要么都不更新。GitHub 可分别触发分支和标签两次工作流，只有标签那次会发布。如果提交已在远端，只需推送标签 `git push origin v1.2.3`。若要给旧提交打标签，在 `git tag -a` 命令末尾加提交哈希。标签指向的提交本身应包含发布工作流。

| 推送对象 | 结果 |
| --- | --- |
| 普通分支、拉取请求、其他格式的标签 | 运行验证，不发布 |
| `v1.2.3-rc.1` 等带预发布后缀的三段版本 | 发布同名镜像和 GitHub 预发布版，更新 `latest`，不影响 `stable` |
| `v1.2.3` 等无后缀的三段数字版本 | 发布同名镜像，更新 `latest` 和 `stable`，将 GitHub Release 标记为最新 |

镜像标签按推送完成的顺序更新，不比较版本号大小。发布较低版本的维护版也会移动对应标签。需要固定版本时，使用完整版本号。已发布的版本有修复时请使用新版本号。

## 检查发布结果

在 GitHub 的 Actions 中打开对应标签的运行记录。`verify` 和 `verify-arm64` 都成功后，`publish` 先推送双架构镜像，再创建 Release 并上传四份 ZIP。发布使用仓库自动提供的 `GITHUB_TOKEN`，需要 `packages: write` 和 `contents: write`。已有同名 GHCR 包时，确认该仓库有写入权限。

检查 GitHub Releases 的附件和 Packages 的镜像标签。可用 `docker buildx imagetools inspect ghcr.io/etnatker/subloom:v0.1.0-rc.5` 核对 `linux/amd64` 和 `linux/arm64`。使用方法见[部署指南](../operations.md)。
