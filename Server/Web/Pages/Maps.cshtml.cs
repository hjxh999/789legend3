using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Library.SystemModels;
using Library;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    [Authorize]
    public class MapsModel : PageModel
    {
        public List<MapViewModel> Maps { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Monster { get; set; }

        public string? Message { get; set; }

        public List<SpawnMapViewModel> SpawnMaps { get; set; } = new();

        public List<string> SpawnMonsterNames { get; set; } = new();

        public string? SpawnMessage { get; set; }

        public void OnGet()
        {
            LoadMaps();
            LoadSpawnMaps();
        }

        /// <summary>
        /// 按怪物名查刷新地图：一只怪可同时在多张图刷出，按地图聚合刷怪点。
        /// </summary>
        private void LoadSpawnMaps()
        {
            if (string.IsNullOrWhiteSpace(Monster)) return;

            string kw = Monster.Trim();

            try
            {
                var matched = SEnvir.MonsterInfoList.Binding
                    .Where(m => m?.MonsterName != null && m.MonsterName.Contains(kw, System.StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matched.Count == 0)
                {
                    SpawnMessage = $"没有名字含「{kw}」的怪物";
                    return;
                }

                SpawnMonsterNames = matched.Select(m => m.MonsterName).Distinct().OrderBy(x => x).ToList();
                var monIds = new HashSet<int>(matched.Select(m => m.Index));
                var rows = new Dictionary<int, SpawnMapViewModel>();
                int points = 0;

                foreach (var sp in SEnvir.RespawnInfoList.Binding)
                {
                    if (sp?.Monster == null || !monIds.Contains(sp.Monster.Index)) continue;
                    var map = sp.Region?.Map;
                    if (map == null) continue;

                    SpawnMapViewModel row;
                    if (!rows.TryGetValue(map.Index, out row))
                    {
                        row = new SpawnMapViewModel
                        {
                            MapIndex = map.Index,
                            Description = map.Description ?? "",
                            FileName = map.FileName ?? "",
                        };
                        rows[map.Index] = row;
                    }

                    row.PointCount++;
                    row.CountSum += sp.Count;
                    if (row.MinDelay <= 0 || sp.Delay < row.MinDelay) row.MinDelay = sp.Delay;
                    if (sp.Delay > row.MaxDelay) row.MaxDelay = sp.Delay;
                    if (sp.EventSpawn) row.EventPoints++;
                    string region = sp.Region?.Description;
                    if (!string.IsNullOrWhiteSpace(region) && row.Regions.Count < 6 && !row.Regions.Contains(region))
                        row.Regions.Add(region);
                    points++;
                }

                SpawnMaps = rows.Values.OrderByDescending(r => r.PointCount).ThenBy(r => r.Description).ToList();
                SpawnMessage = SpawnMaps.Count == 0
                    ? $"怪物「{string.Join(" / ", SpawnMonsterNames)}」在库里没有任何刷怪点"
                    : $"怪物「{string.Join(" / ", SpawnMonsterNames)}」共 {SpawnMaps.Count} 张地图、{points} 个刷怪点";
            }
            catch (System.Exception ex)
            {
                SpawnMessage = "查询失败: " + ex.Message;
            }
        }

        private void LoadMaps()
        {
            try
            {
                foreach (var kvp in SEnvir.Maps.ToList())
                {
                    var mapInfo = kvp.Key;
                    var map = kvp.Value;

                    if (!string.IsNullOrWhiteSpace(Keyword))
                    {
                        if (!(mapInfo.Description?.Contains(Keyword, System.StringComparison.OrdinalIgnoreCase) ?? false) &&
                            !(mapInfo.FileName?.Contains(Keyword, System.StringComparison.OrdinalIgnoreCase) ?? false))
                        {
                            continue;
                        }
                    }

                    Maps.Add(new MapViewModel
                    {
                        Index = mapInfo.Index,
                        FileName = mapInfo.FileName ?? "",
                        Description = mapInfo.Description ?? "",
                        MinimumLevel = mapInfo.MinimumLevel,
                        MaximumLevel = mapInfo.MaximumLevel,
                        PlayerCount = map.Players?.Count ?? 0,
                        MonsterCount = map.Objects?.Count(o => o is Zircon.Server.Models.MonsterObject) ?? 0,
                        Width = map.Width,
                        Height = map.Height,
                        AllowRT = !mapInfo.AllowRT ? "禁止" : "允许"
                    });
                }

                Maps = Maps.OrderByDescending(m => m.PlayerCount).ThenBy(m => m.Description).ToList();
            }
            catch
            {
                // Prevent enumeration errors
            }
        }

        public IActionResult OnPostTeleport(string playerName, int mapIndex, int x, int y)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadMaps();
                return Page();
            }

            try
            {
                var player = SEnvir.Players.FirstOrDefault(p =>
                    p?.Character?.CharacterName?.Equals(playerName, System.StringComparison.OrdinalIgnoreCase) == true);

                if (player == null)
                {
                    Message = $"玩家 {playerName} 不在线";
                    LoadMaps();
                    return Page();
                }

                var mapEntry = SEnvir.Maps.FirstOrDefault(m => m.Key.Index == mapIndex);
                if (mapEntry.Value == null)
                {
                    Message = $"地图 {mapIndex} 不存在";
                    LoadMaps();
                    return Page();
                }

                var targetMap = mapEntry.Value;
                var location = new System.Drawing.Point(x, y);

                // If x,y is 0,0, find a valid spawn point
                if (x <= 0 || y <= 0)
                {
                    location = targetMap.GetRandomLocation();
                }

                player.Teleport(targetMap, location);
                Message = $"已将 {playerName} 传送到 {mapEntry.Key.Description} ({location.X}, {location.Y})";
            }
            catch (System.Exception ex)
            {
                Message = $"传送失败: {ex.Message}";
            }

            LoadMaps();
            return Page();
        }

        public IActionResult OnPostBroadcast(string message)
        {
            if (!HasPermission(AccountIdentity.Operator))
            {
                Message = "权限不足，需要 Operator 权限";
                LoadMaps();
                return Page();
            }

            try
            {
                foreach (var player in SEnvir.Players.ToList())
                {
                    player?.Connection?.ReceiveChat($"[系统公告] {message}", Library.MessageType.Announcement);
                }
                Message = $"已发送全服公告: {message}";
            }
            catch (System.Exception ex)
            {
                Message = $"发送失败: {ex.Message}";
            }

            LoadMaps();
            return Page();
        }

        // 获取地图详情 (AJAX)
        public IActionResult OnGetMapDetail(int mapIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足" });
            }

            try
            {
                var mapInfo = SEnvir.MapInfoList?.Binding?.FirstOrDefault(m => m.Index == mapIndex);
                if (mapInfo == null)
                {
                    return new JsonResult(new { success = false, message = "地图不存在" });
                }

                var detail = new MapDetailViewModel
                {
                    Index = mapInfo.Index,
                    FileName = mapInfo.FileName ?? "",
                    Description = mapInfo.Description ?? "",
                    MiniMap = mapInfo.MiniMap,
                    Light = (int)mapInfo.Light,
                    Fight = (int)mapInfo.Fight,
                    AllowRT = mapInfo.AllowRT,
                    AllowTT = mapInfo.AllowTT,
                    CanHorse = mapInfo.CanHorse,
                    CanMine = mapInfo.CanMine,
                    CanMarriageRecall = mapInfo.CanMarriageRecall,
                    AllowRecall = mapInfo.AllowRecall,
                    MinimumLevel = mapInfo.MinimumLevel,
                    MaximumLevel = mapInfo.MaximumLevel,
                    MonsterHealth = mapInfo.MonsterHealth,
                    MaxMonsterHealth = mapInfo.MaxMonsterHealth,
                    MonsterDamage = mapInfo.MonsterDamage,
                    MaxMonsterDamage = mapInfo.MaxMonsterDamage,
                    DropRate = mapInfo.DropRate,
                    MaxDropRate = mapInfo.MaxDropRate,
                    ExperienceRate = mapInfo.ExperienceRate,
                    MaxExperienceRate = mapInfo.MaxExperienceRate,
                    GoldRate = mapInfo.GoldRate,
                    MaxGoldRate = mapInfo.MaxGoldRate,
                    SkillDelay = mapInfo.SkillDelay
                };

                return new JsonResult(new { success = true, data = detail });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        // 新建地图
        public IActionResult OnPostCreateMap(
            string fileName,
            string description,
            int miniMap,
            int light,
            int fight,
            bool allowRT,
            bool allowTT,
            bool canHorse,
            bool canMine,
            bool canMarriageRecall,
            bool allowRecall,
            int minimumLevel,
            int maximumLevel,
            int monsterHealth,
            int maxMonsterHealth,
            int monsterDamage,
            int maxMonsterDamage,
            int dropRate,
            int maxDropRate,
            int experienceRate,
            int maxExperienceRate,
            int goldRate,
            int maxGoldRate,
            int skillDelay)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，需要 SuperAdmin 权限";
                LoadMaps();
                return Page();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    Message = "地图文件名不能为空";
                    LoadMaps();
                    return Page();
                }

                var newMap = SEnvir.CreateOnMainThread(SEnvir.MapInfoList, "Maps.CreateMap");
                if (newMap == null)
                {
                    Message = "创建地图失败";
                    LoadMaps();
                    return Page();
                }

                newMap.FileName = fileName;
                newMap.Description = string.IsNullOrWhiteSpace(description) ? fileName : description;
                newMap.MiniMap = miniMap;
                newMap.Light = (LightSetting)light;
                newMap.Fight = (FightSetting)fight;
                newMap.AllowRT = allowRT;
                newMap.AllowTT = allowTT;
                newMap.CanHorse = canHorse;
                newMap.CanMine = canMine;
                newMap.CanMarriageRecall = canMarriageRecall;
                newMap.AllowRecall = allowRecall;
                newMap.MinimumLevel = minimumLevel;
                newMap.MaximumLevel = maximumLevel;
                newMap.MonsterHealth = monsterHealth;
                newMap.MaxMonsterHealth = maxMonsterHealth;
                newMap.MonsterDamage = monsterDamage;
                newMap.MaxMonsterDamage = maxMonsterDamage;
                newMap.DropRate = dropRate;
                newMap.MaxDropRate = maxDropRate;
                newMap.ExperienceRate = experienceRate;
                newMap.MaxExperienceRate = maxExperienceRate;
                newMap.GoldRate = goldRate;
                newMap.MaxGoldRate = maxGoldRate;
                newMap.SkillDelay = skillDelay;

                Message = $"地图 [{newMap.Index}] {description} 创建成功（需重启服务器加载地图文件）";
                SEnvir.Log($"[Admin] 新建地图: [{newMap.Index}] {description} ({fileName})");
            }
            catch (System.Exception ex)
            {
                Message = $"创建失败: {ex.Message}";
            }

            LoadMaps();
            return Page();
        }

        // 编辑地图
        public IActionResult OnPostUpdateMap(
            int mapIndex,
            string fileName,
            string description,
            int miniMap,
            int light,
            int fight,
            bool allowRT,
            bool allowTT,
            bool canHorse,
            bool canMine,
            bool canMarriageRecall,
            bool allowRecall,
            int minimumLevel,
            int maximumLevel,
            int monsterHealth,
            int maxMonsterHealth,
            int monsterDamage,
            int maxMonsterDamage,
            int dropRate,
            int maxDropRate,
            int experienceRate,
            int maxExperienceRate,
            int goldRate,
            int maxGoldRate,
            int skillDelay)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，需要 SuperAdmin 权限";
                LoadMaps();
                return Page();
            }

            try
            {
                var mapInfo = SEnvir.MapInfoList?.Binding?.FirstOrDefault(m => m.Index == mapIndex);
                if (mapInfo == null)
                {
                    Message = $"地图索引 {mapIndex} 不存在";
                    LoadMaps();
                    return Page();
                }

                var oldName = mapInfo.Description;

                mapInfo.FileName = fileName;
                mapInfo.Description = description;
                mapInfo.MiniMap = miniMap;
                mapInfo.Light = (LightSetting)light;
                mapInfo.Fight = (FightSetting)fight;
                mapInfo.AllowRT = allowRT;
                mapInfo.AllowTT = allowTT;
                mapInfo.CanHorse = canHorse;
                mapInfo.CanMine = canMine;
                mapInfo.CanMarriageRecall = canMarriageRecall;
                mapInfo.AllowRecall = allowRecall;
                mapInfo.MinimumLevel = minimumLevel;
                mapInfo.MaximumLevel = maximumLevel;
                mapInfo.MonsterHealth = monsterHealth;
                mapInfo.MaxMonsterHealth = maxMonsterHealth;
                mapInfo.MonsterDamage = monsterDamage;
                mapInfo.MaxMonsterDamage = maxMonsterDamage;
                mapInfo.DropRate = dropRate;
                mapInfo.MaxDropRate = maxDropRate;
                mapInfo.ExperienceRate = experienceRate;
                mapInfo.MaxExperienceRate = maxExperienceRate;
                mapInfo.GoldRate = goldRate;
                mapInfo.MaxGoldRate = maxGoldRate;
                mapInfo.SkillDelay = skillDelay;

                Message = $"地图 [{mapIndex}] {description} 已更新";
                SEnvir.Log($"[Admin] 修改地图: [{mapIndex}] {oldName} -> {description}");
            }
            catch (System.Exception ex)
            {
                Message = $"修改失败: {ex.Message}";
            }

            LoadMaps();
            return Page();
        }

        // ==================================================================================
        // 3.0.0.99：刷怪设置（刷新点增删改）
        // 数据模型：MapRegion（刷怪范围点集） + RespawnInfo（刷什么怪 / 几只 / 多久刷）
        // 写入走 SEnvir.RunWebCommandOnMainThread，保证在主循环线程里同步 Spawns 列表
        // ==================================================================================

        /// <summary>3.0.0.99：某地图的全部刷怪范围与刷新点</summary>
        public IActionResult OnGetMapSpawns(int mapIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });

            try
            {
                var mapInfo = SEnvir.MapInfoList?.Binding?.FirstOrDefault(m => m != null && m.Index == mapIndex);
                if (mapInfo == null)
                    return new JsonResult(new { success = false, message = "地图不存在" });

                var runtimeMap = SEnvir.GetMap(mapInfo);
                int mapWidth = runtimeMap?.Width ?? 0;
                int mapHeight = runtimeMap?.Height ?? 0;

                var regionList = (SEnvir.MapRegionList?.Binding ?? new List<MapRegion>())
                    .Where(r => r != null && r.Map != null && r.Map.Index == mapIndex)
                    .OrderBy(r => r.Index)
                    .Select(r =>
                    {
                        int x1 = -1, y1 = -1, x2 = -1, y2 = -1, points = 0;
                        if (r.PointRegion != null && r.PointRegion.Length > 0)
                        {
                            points = r.PointRegion.Length;
                            x1 = r.PointRegion.Min(p => p.X);
                            y1 = r.PointRegion.Min(p => p.Y);
                            x2 = r.PointRegion.Max(p => p.X);
                            y2 = r.PointRegion.Max(p => p.Y);
                        }
                        else if (r.BitRegion != null && mapWidth > 0)
                        {
                            for (int i = 0; i < r.BitRegion.Length; i++)
                            {
                                if (!r.BitRegion[i]) continue;
                                int px = i % mapWidth, py = i / mapWidth;
                                if (points == 0) { x1 = x2 = px; y1 = y2 = py; }
                                else
                                {
                                    if (px < x1) x1 = px;
                                    if (px > x2) x2 = px;
                                    if (py < y1) y1 = py;
                                    if (py > y2) y2 = py;
                                }
                                points++;
                            }
                        }
                        return new
                        {
                            index = r.Index,
                            name = r.Description ?? "",
                            points,
                            x1,
                            y1,
                            x2,
                            y2
                        };
                    })
                    .ToList();

                var aliveMap = new Dictionary<int, int>();
                try
                {
                    // 后台线程只做只读快照；主线程同时在增删 Spawns，冲突时放弃存活数统计即可
                    foreach (var sp in SEnvir.Spawns.ToArray())
                    {
                        if (sp?.Info == null) continue;
                        aliveMap.TryGetValue(sp.Info.Index, out int cur);
                        aliveMap[sp.Info.Index] = cur + sp.AliveCount;
                    }
                }
                catch
                {
                    aliveMap.Clear();
                }

                var respawnList = (SEnvir.RespawnInfoList?.Binding ?? new List<RespawnInfo>())
                    .Where(r => r != null && r.Region != null && r.Region.Map != null && r.Region.Map.Index == mapIndex)
                    .OrderBy(r => r.Index)
                    .Select(r =>
                    {
                        aliveMap.TryGetValue(r.Index, out int alive);
                        return new
                        {
                            index = r.Index,
                            monsterIndex = r.Monster?.Index ?? 0,
                            monsterName = r.Monster?.MonsterName ?? "(空)",
                            monsterLevel = r.Monster?.Level ?? 0,
                            regionIndex = r.Region?.Index ?? 0,
                            regionName = r.Region?.Description ?? "",
                            count = r.Count,
                            delay = r.Delay,
                            eventSpawn = r.EventSpawn,
                            announce = r.Announce,
                            dropSet = r.DropSet,
                            easterChance = r.EasterEventChance,
                            alive
                        };
                    })
                    .ToList();

                return new JsonResult(new
                {
                    success = true,
                    data = new
                    {
                        mapIndex = mapInfo.Index,
                        mapName = mapInfo.Description,
                        width = mapWidth,
                        height = mapHeight,
                        regions = regionList,
                        respawns = respawnList
                    }
                });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>3.0.0.99：刷怪弹窗里的怪物搜索（只列有等级的真怪，lv0 素材怪不可刷）</summary>
        public IActionResult OnGetSearchSpawnMonsters(string? q)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            try
            {
                string kw = (q ?? "").Trim();
                var list = (SEnvir.MonsterInfoList?.Binding ?? new List<MonsterInfo>())
                    .Where(m => m != null)
                    .Where(m => string.IsNullOrEmpty(kw)
                        || (m.MonsterName ?? "").Contains(kw, System.StringComparison.OrdinalIgnoreCase)
                        || m.Index.ToString() == kw)
                    .OrderBy(m => m.Index)
                    .Take(60)
                    .Select(m => new
                    {
                        index = m.Index,
                        name = m.MonsterName ?? "",
                        level = m.Level,
                        isPlaceholder = m.Level <= 0
                    })
                    .ToList();

                return new JsonResult(new { success = true, data = list });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>3.0.0.99：新增（respawnIndex=0）或修改刷新点，立即生效</summary>
        public IActionResult OnPostSaveRespawn(
            int mapIndex,
            int respawnIndex,
            int monsterIndex,
            int regionIndex,
            int rectX1,
            int rectY1,
            int rectX2,
            int rectY2,
            int count,
            int delay,
            bool eventSpawn,
            bool announce,
            int dropSet,
            int easterChance)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });

            try
            {
                if (monsterIndex <= 0)
                    return new JsonResult(new { success = false, message = "请先选择要刷的怪物" });

                if (regionIndex <= 0 && (rectX2 <= 0 || rectY2 <= 0))
                    return new JsonResult(new { success = false, message = "请选择已有刷怪范围，或填写矩形范围坐标（右下角必须大于 0）" });

                var cmd = new WebCommand
                {
                    Command = CommandType.RespawnSave,
                    MapIndex = mapIndex,
                    RespawnIndex = respawnIndex,
                    MonsterIndex = monsterIndex,
                    RegionIndex = regionIndex,
                    RectX1 = rectX1,
                    RectY1 = rectY1,
                    RectX2 = rectX2,
                    RectY2 = rectY2,
                    Count = count < 1 ? 1 : count,
                    Delay = delay < 1 ? 60 : delay,
                    EventSpawn = eventSpawn,
                    Announce = announce,
                    DropSet = dropSet,
                    EasterEventChance = easterChance
                };

                var (ok, result) = SEnvir.RunWebCommandOnMainThread(cmd, 5000);
                return new JsonResult(new { success = ok, message = result });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>3.0.0.99：删除刷新点（已刷出来的怪留在原地，死亡后不再补刷）</summary>
        public IActionResult OnPostDeleteRespawn(int respawnIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });

            try
            {
                if (respawnIndex <= 0)
                    return new JsonResult(new { success = false, message = "刷新点无效" });

                var cmd = new WebCommand
                {
                    Command = CommandType.RespawnDelete,
                    RespawnIndex = respawnIndex
                };

                var (ok, result) = SEnvir.RunWebCommandOnMainThread(cmd, 5000);
                return new JsonResult(new { success = ok, message = result });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
            {
                return permValue >= (int)required;
            }
            return false;
        }
    }

    public class MapViewModel
    {
        public int Index { get; set; }
        public string FileName { get; set; } = "";
        public string Description { get; set; } = "";
        public int MinimumLevel { get; set; }
        public int MaximumLevel { get; set; }
        public int PlayerCount { get; set; }
        public int MonsterCount { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string AllowRT { get; set; } = "";
    }

    public class SpawnMapViewModel
    {
        public int MapIndex { get; set; }
        public string Description { get; set; } = "";
        public string FileName { get; set; } = "";
        public int PointCount { get; set; }
        public int CountSum { get; set; }
        public int MinDelay { get; set; }
        public int MaxDelay { get; set; }
        public int EventPoints { get; set; }
        public List<string> Regions { get; set; } = new();
    }

    public class MapDetailViewModel
    {
        public int Index { get; set; }
        public string FileName { get; set; } = "";
        public string Description { get; set; } = "";
        public int MiniMap { get; set; }
        public int Light { get; set; }
        public int Fight { get; set; }
        public bool AllowRT { get; set; }
        public bool AllowTT { get; set; }
        public bool CanHorse { get; set; }
        public bool CanMine { get; set; }
        public bool CanMarriageRecall { get; set; }
        public bool AllowRecall { get; set; }
        public int MinimumLevel { get; set; }
        public int MaximumLevel { get; set; }
        public int MonsterHealth { get; set; }
        public int MaxMonsterHealth { get; set; }
        public int MonsterDamage { get; set; }
        public int MaxMonsterDamage { get; set; }
        public int DropRate { get; set; }
        public int MaxDropRate { get; set; }
        public int ExperienceRate { get; set; }
        public int MaxExperienceRate { get; set; }
        public int GoldRate { get; set; }
        public int MaxGoldRate { get; set; }
        public int SkillDelay { get; set; }
    }
}
