# DumpTool 数据库审计工具

`Server/DumpTool.cs` 是服务端自带的离线数据工具，不启游戏循环，直接读写 `Database/System.db`（MirDB 自定义序列化格式，**不是 SQLite**）。

## 启用方式

```bash
docker run --rm \
  -e ZIRCON_DBTOOL=1 \
  -e ZIRCON_DBROOT=/data/Database/ \
  -e ZIRCON_DBMODE=<模式> \
  -v /path/to/datas:/data \
  <镜像>
```

- `ZIRCON_DBTOOL=1`：`Program.cs` 检测到后直接跑工具并 `return`，不启服务
- `ZIRCON_DBROOT`：**必须指到 `Database` 目录本身**（含 `System.db`），不是 datas 根
- 写库类模式会 `session.Save(true)`；改之前请先备份 `System.db`
- 服务端运行中会占用并周期性回写数据库，**写库必须在停服状态下做**

## 刷怪相关模式（2026-12 新增）

### spawnaudit —— 刷怪覆盖总览

逐只怪物统计 `normal` / `evt` 刷新条数与分布，输出：

```
[ZERO] ...  完全没有地图刷新的怪物
[HAVE] ...  有刷新的怪物
[SA] ...    合计行（怪物数 / 刷新记录数）
```

### spawnmap —— 逐地图刷新明细

一行一图：

```
[MAP] idx=298 name="不归谷1层" file=D2501 minLv=0 regions=5 entries=4 total=195 mons="血细针虫(lv80)x75;..."
```

`regions` 是地图区域数，`entries` 是刷新条数，`total` 是各条 `Count` 之和，`mons` 是明细。`regions>0 && entries==0` 即"有区域但零刷新"的地图。

### spawnapply —— 按计划批量补刷新

计划文件（`ZIRCON_PLAN`）每行一条：

```
怪物idx,地图idx,数量[,间隔分钟][,区域关键字]
```

示例：

```
182,298,40,2
555,594,60,5
232,344,1,180
260,30,1,120,Boss Spawn
```

- `间隔分钟` 省略时沿用同图已有刷新的 `Delay`；单位是**分钟**（服务端 `Map.cs` 里 `Delay * 60` 秒）
- `区域关键字` 省略时自动挑选：排除 `Door` / `Landing` / `入口` / `传送` / `安全区`，优先 `刷怪` / `Whole Map` / `Respawn`，再取覆盖面积最大的区域
- 同一张图已存在同怪刷新时跳过，可重复执行
- `ZIRCON_DRYRUN=1` 只打印不写库，`ZIRCON_SHOWREGIONS=1` 额外打印目标地图全部区域，便于选点

## 其他常用模式

`marr` / `guide` / `mapguide` / `npclist` / `masternpc` / `regiondump` / `resave` / `drops` / `items` / `maprates` / `boss250` / `dropfix` / `goods` / `safezone` / `spawncheck` 等，均为离线诊断或数据修补用途，按需传 `ZIRCON_DBMODE`。
