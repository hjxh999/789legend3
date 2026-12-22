# 789传奇3（Legend of Mir 3 / Zircon）私有服务端 + 客户端工程

> 基于开源 Zircon 传奇3 服务端二次开发的多端版本。品牌名 **789传奇3**，QQ 群 **10231570**。
> 当前版本：服务端 `3.0.0.169-C300`，Windows 客户端 `3.0.0.343-MAC73 / C303`，macOS 客户端同步。

## 目录结构

| 目录 | 说明 |
|---|---|
| `Server/` | 服务端源码（.NET 8，含 WebApi / 管理后台 wwwroot） |
| `Library/` | 协议与数据模型库（服务端用 net8，客户端用 net48，禁止互换） |
| `Images/` | 一些图集资源 |
| `Client/` | Windows 客户端源码（.NET Framework 4.8，MonoGame/老 Legend 结构） |
| `docker/` | Dockerfile、docker-compose.yml、一键部署脚本 |
| `docs/` | 使用说明、GM 命令、发版手册 |

## 快速部署（Docker）

镜像已发布到 Docker Hub，支持 **arm64 / amd64** 双架构：

```bash
docker pull hjxh/789legend3-server:3.0.0.169     # 自动匹配架构
cd docker
mkdir -p datas            # 把数据库整目录放进来
docker compose up -d
```

- 游戏端口：`17001 -> 7000`
- 管理后台：`http://<服务器IP>:17081`（默认管理员见部署文档）
- 数据库、日志、客户端在线更新文件全部在 `datas/` 目录，**必须持久化挂载**

离线部署：用 `01_服务端镜像/*.tar.gz` 里的镜像包 `docker load` 后，把 compose 的 `image` 改成 `789legend3-server:3.0.0.169`。

## 从源码构建

```bash
dotnet publish Server/Server.csproj -c Release -r linux-arm64 --self-contained false -o app
docker build -f docker/Dockerfile -t 789legend3-server:3.0.0.169 docker
```

> 注意：`Server.dll` 必须 AnyCPU；Linux arm64 容器不接受 x64 PE。
> `Server.dll` 与 `Library.dll` 必须同批发布、版本配对。

## 自动构建镜像（推 tag 即出双架构镜像）

`.github/workflows/docker-publish.yml` 会在**推 tag**（或手动触发）时用 buildx 从源码编译，产出 `linux/amd64` + `linux/arm64` 的同一 manifest 镜像。

```bash
# 发一版镜像
git tag v3.0.0.170
git push origin v3.0.0.170
```

产出：

| 仓库 | 标签 |
|---|---|
| `ghcr.io/hjxh999/789legend3` | `3.0.0.170`、`latest`（用 `GITHUB_TOKEN` 自动推送，无需配置） |
| `hjxh/789legend3-server` | 同上（需要在仓库 Secrets 里配 `DOCKERHUB_USERNAME` / `DOCKERHUB_TOKEN`（用 Docker Hub 的 Access Token，没有就用密码），没配就只推 GHCR） |

流程内自带两道闸：先按 `linux/amd64` 试构建并 `dotnet --list-runtimes` 验证运行时，通过后才做双架构推送。CI 用的是 `docker/Dockerfile.ci`（多阶段构建，`dotnet publish -p:PlatformTarget=AnyCPU -p:UseAppHost=false`，入口 `dotnet Server.dll`），与本地手打的 `docker/Dockerfile` 互不影响。

## 技术要点

- 服务端：.NET 8 + ASP.NET Core，游戏 7000 端口，管理后台 7080 端口
- 客户端：.NET Framework 4.8（net48 版 `Library.dll`），客户端更新走服务端在线更新（`ClientFiles.txt` 白名单）
- 数据库：`datas/Database/System.db`（MirDB 自定义序列化格式，**不是 SQLite**，sqlite3 / python sqlite3 打不开；读写请用服务端自带的 `DumpTool`）
- 已实现的自定义系统：师徒系统（拜师/收徒/专属技能/声望）、器魄、精炼、内挂、租赁随从、传送助手、武器工艺、新手指引 NPC 等

## 发版规矩（重要）

1. 改动攒批，按《发版手册》一次发一版，禁止逐条热更
2. 每次发版必打版本号，登记到 `BuildVersion.cs` 与版本登记表
3. 只删 `ClientFileHash.cache`，**绝不删** `ClientHash.cache`
4. `ClientFiles.txt` 只能追加，不能删（删了服务端会全量扫描下发 142 项）
5. 热替换 `Server.dll` 必须同时替换同批 `Library.dll`

## 文档

- [GM 命令使用指南](docs/GM命令使用指南.md) —— 按 `Server/Models/PlayerObject.cs` 逐条核对整理，含权限分级、聊天前缀、本服自研命令（`@武器等级`、`@状态`/`@清状态`、`@批量屏蔽掉落`）与常用组合示例
- [DumpTool 数据库审计工具](docs/DumpTool数据库审计工具.md) —— 离线读写 `System.db` 的审计/修补工具，含刷怪覆盖审计 `spawnaudit`、逐图明细 `spawnmap`、批量补刷新 `spawnapply`

## 许可

继承上游 Zircon 项目 LICENSE；二次开发部分仅供学习交流，请勿用于商业侵权用途。