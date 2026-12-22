using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Library.SystemModels;
using Library;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using Zircon.Server.Models;

namespace Server.Web.Pages
{
    [Authorize]
    public class MonstersModel : PageModel
    {
        public List<MonsterViewModel> Monsters { get; set; } = new();
        public int TotalCount { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool OnlyBoss { get; set; }

        [BindProperty(SupportsGet = true)]
        public int CurrentPage { get; set; } = 1;

        public int PageSize { get; set; } = 50;
        public int TotalPages => (TotalCount + PageSize - 1) / PageSize;

        public string? Message { get; set; }

        private bool IsAjaxRequest()
        {
            if (HttpContext?.Request?.Headers == null) return false;
            return HttpContext.Request.Headers.TryGetValue("X-Requested-With", out var values)
                   && values.Any(v => v.Equals("XMLHttpRequest", System.StringComparison.OrdinalIgnoreCase));
        }

        // 3.0.0.99：后台列表直接显示「刷点」，用来区分真会在地图上刷出来的怪
        // 和 lv0 素材/占位怪（后者一个刷点都没有，游戏里永远不会出现）。
        private Dictionary<int, int> _spawnPoints = new();
        private Dictionary<int, int> _spawnTotal = new();

        public void OnGet()
        {
            LoadMonsters();
        }

        /// <summary>按怪物统计刷新点数量与刷出总只数（RespawnInfo.Count 之和）。</summary>
        private void LoadSpawnCounts()
        {
            _spawnPoints = new Dictionary<int, int>();
            _spawnTotal = new Dictionary<int, int>();

            try
            {
                var binding = SEnvir.RespawnInfoList?.Binding;
                if (binding == null) return;

                foreach (var group in binding.Where(r => r.Monster != null).GroupBy(r => r.Monster.Index))
                {
                    int points = 0;
                    int total = 0;
                    foreach (var r in group)
                    {
                        points++;
                        total += r.Count > 0 ? r.Count : 0;
                    }
                    _spawnPoints[group.Key] = points;
                    _spawnTotal[group.Key] = total;
                }
            }
            catch
            {
                // 统计失败不影响列表主流程
            }
        }

        private MonsterViewModel ToViewModel(MonsterInfo monster)
        {
            return new MonsterViewModel
            {
                SpawnPoints = _spawnPoints.TryGetValue(monster.Index, out var sp) ? sp : 0,
                SpawnTotal = _spawnTotal.TryGetValue(monster.Index, out var st) ? st : 0,
                Index = monster.Index,
                MonsterName = monster.MonsterName ?? "Unknown",
                Level = monster.Level,
                Experience = (long)monster.Experience,
                HP = monster.Stats?[Stat.Health] ?? 0,
                MinAC = monster.Stats?[Stat.MinAC] ?? 0,
                MaxAC = monster.Stats?[Stat.MaxAC] ?? 0,
                MinDC = monster.Stats?[Stat.MinDC] ?? 0,
                MaxDC = monster.Stats?[Stat.MaxDC] ?? 0,
                ViewRange = monster.ViewRange,
                IsBoss = monster.IsBoss
            };
        }

        private void LoadMonsters()
        {
            try
            {
                if (SEnvir.MonsterInfoList?.Binding == null) return;

                LoadSpawnCounts();

                var query = SEnvir.MonsterInfoList.Binding.AsEnumerable();

                // Keyword filter
                if (!string.IsNullOrWhiteSpace(Keyword))
                {
                    query = query.Where(m =>
                        (m.MonsterName?.Contains(Keyword, System.StringComparison.OrdinalIgnoreCase) ?? false) ||
                        m.Index.ToString().Contains(Keyword));
                }

                // 只显示 BOSS（MonsterInfo.IsBoss）
                if (OnlyBoss)
                {
                    query = query.Where(m => m.IsBoss);
                }

                TotalCount = query.Count();

                // 页码越界（例如筛选后总页数变少、或从收藏的旧链接进来）时回退到最后一页，避免空白列表
                if (CurrentPage < 1) CurrentPage = 1;
                int totalPages = (TotalCount + PageSize - 1) / PageSize;
                if (totalPages > 0 && CurrentPage > totalPages) CurrentPage = totalPages;

                Monsters = query
                    .OrderBy(m => m.Level)
                    .ThenBy(m => m.Index)
                    .Skip((CurrentPage - 1) * PageSize)
                    .Take(PageSize)
                    .Select(ToViewModel)
                    .ToList();
            }
            catch
            {
                // Prevent enumeration errors
            }
        }

        public IActionResult OnPostSpawnMonster(string playerName, int monsterIndex, int count, int range)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                var result = new { success = false, message = "权限不足，需要 Admin 权限" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }

            try
            {
                // Find the online player
                var player = SEnvir.Players.FirstOrDefault(p =>
                    p?.Character?.CharacterName?.Equals(playerName, System.StringComparison.OrdinalIgnoreCase) == true);

                if (player == null)
                {
                    var result = new { success = false, message = $"玩家 {playerName} 不在线" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    LoadMonsters();
                    return Page();
                }

                // Find the monster info
                var monsterInfo = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monsterInfo == null)
                {
                    var result = new { success = false, message = $"怪物索引 {monsterIndex} 不存在" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    LoadMonsters();
                    return Page();
                }

                // Validate parameters
                if (count < 1) count = 1;
                if (count > 100) count = 100;
                if (range < 1) range = 3;
                if (range > 20) range = 20;

                // 3.0.0.57：刷怪绝不能在后台请求线程里直接操作 SEnvir.Objects / SEnvir.Random，
                // 这两个静态对象都不是线程安全的，和主循环并发会把怪物链表写坏，
                // 主循环随后陷进每帧抛异常的死循环（单核 CPU 打满），全服玩家瞬间掉线且连不回来。
                // 统一投递到主循环线程执行。
                var spawnResult = SEnvir.RunWebCommandOnMainThread(new WebCommand
                {
                    Command = CommandType.SpawnMonster,
                    CharacterName = playerName,
                    MonsterIndex = monsterIndex,
                    Count = count,
                    Range = range
                });

                if (IsAjaxRequest()) return new JsonResult(new { success = spawnResult.success, message = spawnResult.message });

                Message = spawnResult.message;
                LoadMonsters();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"召唤失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }
        }

        public IActionResult OnPostKillMapMonsters(string playerName)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                var result = new { success = false, message = "权限不足，需要 Admin 权限" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }

            try
            {
                var player = SEnvir.Players.FirstOrDefault(p =>
                    p?.Character?.CharacterName?.Equals(playerName, System.StringComparison.OrdinalIgnoreCase) == true);

                if (player == null)
                {
                    var result = new { success = false, message = $"玩家 {playerName} 不在线" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    LoadMonsters();
                    return Page();
                }

                // 3.0.0.57：清怪必须回到主循环线程执行（monster.Die() 会改动 SEnvir.Objects 链表）。
                var killResult = SEnvir.RunWebCommandOnMainThread(new WebCommand
                {
                    Command = CommandType.KillMapMonsters,
                    CharacterName = playerName
                });

                if (IsAjaxRequest()) return new JsonResult(new { success = killResult.success, message = killResult.message });

                Message = killResult.message;
                LoadMonsters();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"操作失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }
        }

        // 获取怪物详情 (AJAX)
        public IActionResult OnGetMonsterDetail(int monsterIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足" });
            }

            try
            {
                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null)
                {
                    return new JsonResult(new { success = false, message = "怪物不存在" });
                }

                var detail = new MonsterDetailViewModel
                {
                    Index = monster.Index,
                    MonsterName = monster.MonsterName ?? "",
                    Level = monster.Level,
                    Experience = (long)monster.Experience,
                    ViewRange = monster.ViewRange,
                    CoolEye = monster.CoolEye,
                    AttackDelay = monster.AttackDelay,
                    MoveDelay = monster.MoveDelay,
                    AI = monster.AI,
                    IsBoss = monster.IsBoss,
                    Undead = monster.Undead,
                    CanPush = monster.CanPush,
                    CanTame = monster.CanTame,
                    // Stats
                    Health = monster.Stats?[Stat.Health] ?? 0,
                    MinAC = monster.Stats?[Stat.MinAC] ?? 0,
                    MaxAC = monster.Stats?[Stat.MaxAC] ?? 0,
                    MinMR = monster.Stats?[Stat.MinMR] ?? 0,
                    MaxMR = monster.Stats?[Stat.MaxMR] ?? 0,
                    MinDC = monster.Stats?[Stat.MinDC] ?? 0,
                    MaxDC = monster.Stats?[Stat.MaxDC] ?? 0,
                    MinMC = monster.Stats?[Stat.MinMC] ?? 0,
                    MaxMC = monster.Stats?[Stat.MaxMC] ?? 0,
                    MinSC = monster.Stats?[Stat.MinSC] ?? 0,
                    MaxSC = monster.Stats?[Stat.MaxSC] ?? 0,
                    Accuracy = monster.Stats?[Stat.Accuracy] ?? 0,
                    Agility = monster.Stats?[Stat.Agility] ?? 0
                };

                return new JsonResult(new { success = true, data = detail });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        // 新建怪物
        public IActionResult OnPostCreateMonster(
            string monsterName,
            int level,
            long experience,
            int viewRange,
            int coolEye,
            int attackDelay,
            int moveDelay,
            int ai,
            bool isBoss,
            bool undead,
            bool canPush,
            bool canTame,
            int health,
            int minAC,
            int maxAC,
            int minMR,
            int maxMR,
            int minDC,
            int maxDC,
            int minMC,
            int maxMC,
            int minSC,
            int maxSC,
            int accuracy,
            int agility)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                var result = new { success = false, message = "权限不足，需要 SuperAdmin 权限" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(monsterName))
                {
                    var result = new { success = false, message = "怪物名称不能为空" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    LoadMonsters();
                    return Page();
                }

                // 3.0.0.147：新建怪物 + 建属性表全部回主线程（CreateNewObject 含 Index 自增）
                string doneMsg = null;
                int createdIndex = -1;
                object createdView = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var newMonster = SEnvir.MonsterInfoList?.CreateNewObject();
                    if (newMonster == null)
                    {
                        doneMsg = "创建怪物失败";
                        return;
                    }

                    // 设置基本属性
                    newMonster.MonsterName = monsterName;
                    newMonster.Level = level;
                    newMonster.Experience = experience;
                    newMonster.ViewRange = viewRange;
                    newMonster.CoolEye = coolEye;
                    newMonster.AttackDelay = attackDelay;
                    newMonster.MoveDelay = moveDelay;
                    newMonster.AI = ai;
                    newMonster.IsBoss = isBoss;
                    newMonster.Undead = undead;
                    newMonster.CanPush = canPush;
                    newMonster.CanTame = canTame;

                    // 创建 Stats
                    CreateMonsterStat(newMonster, Stat.Health, health);
                    CreateMonsterStat(newMonster, Stat.MinAC, minAC);
                    CreateMonsterStat(newMonster, Stat.MaxAC, maxAC);
                    CreateMonsterStat(newMonster, Stat.MinMR, minMR);
                    CreateMonsterStat(newMonster, Stat.MaxMR, maxMR);
                    CreateMonsterStat(newMonster, Stat.MinDC, minDC);
                    CreateMonsterStat(newMonster, Stat.MaxDC, maxDC);
                    CreateMonsterStat(newMonster, Stat.MinMC, minMC);
                    CreateMonsterStat(newMonster, Stat.MaxMC, maxMC);
                    CreateMonsterStat(newMonster, Stat.MinSC, minSC);
                    CreateMonsterStat(newMonster, Stat.MaxSC, maxSC);
                    CreateMonsterStat(newMonster, Stat.Accuracy, accuracy);
                    CreateMonsterStat(newMonster, Stat.Agility, agility);

                    // 重新计算 Stats
                    newMonster.StatsChanged();

                    SEnvir.Log($"[Admin] 新建怪物: [{newMonster.Index}] {monsterName}");
                    createdIndex = newMonster.Index;
                    createdView = ToViewModel(newMonster);
                    doneMsg = $"怪物 [{newMonster.Index}] {monsterName} 创建成功";
                }, 8000, $"Monsters.Create {monsterName}");

                if (!ran || createdIndex < 0)
                {
                    var fail = new { success = false, message = ran ? (doneMsg ?? "创建怪物失败") : "服务器繁忙，创建指令未在 8 秒内执行（已入队，可能稍后执行）" };
                    if (IsAjaxRequest()) return new JsonResult(fail);

                    Message = fail.message;
                    LoadMonsters();
                    return Page();
                }

                var success = new
                {
                    success = true,
                    message = doneMsg,
                    data = createdView
                };
                if (IsAjaxRequest()) return new JsonResult(success);

                Message = success.message;
                LoadMonsters();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"创建失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }
        }

        private void CreateMonsterStat(MonsterInfo monster, Stat stat, int value)
        {
            if (value == 0) return;
            if (monster == null || monster.MonsterInfoStats == null) return;

            // 3.0.0.147：CreateNewObject 一律经主线程（已在主线程时 RunOnMainThread 会直接执行，无额外开销）
            SEnvir.RunOnMainThread(() =>
            {
                var newStat = SEnvir.MonsterStatList?.CreateNewObject();
                if (newStat != null)
                {
                    newStat.Stat = stat;
                    newStat.Amount = value;
                    newStat.Monster = monster;
                    monster.MonsterInfoStats.Add(newStat);
                }
            }, 5000, $"Monsters.CreateStat {stat}");
        }

        // 修改怪物属性
        public IActionResult OnPostUpdateMonster(
            int monsterIndex,
            string monsterName,
            int level,
            long experience,
            int viewRange,
            int coolEye,
            int attackDelay,
            int moveDelay,
            int ai,
            bool isBoss,
            bool undead,
            bool canPush,
            bool canTame,
            int health,
            int minAC,
            int maxAC,
            int minMR,
            int maxMR,
            int minDC,
            int maxDC,
            int minMC,
            int maxMC,
            int minSC,
            int maxSC,
            int accuracy,
            int agility)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                var result = new { success = false, message = "权限不足，需要 SuperAdmin 权限" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }

            try
            {
                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null)
                {
                    var result = new { success = false, message = $"怪物索引 {monsterIndex} 不存在" };
                    if (IsAjaxRequest()) return new JsonResult(result);

                    Message = result.message;
                    LoadMonsters();
                    return Page();
                }

                // 记录旧值用于日志
                var oldName = monster.MonsterName;

                // 更新基本属性
                monster.MonsterName = monsterName;
                monster.Level = level;
                monster.Experience = experience;
                monster.ViewRange = viewRange;
                monster.CoolEye = coolEye;
                monster.AttackDelay = attackDelay;
                monster.MoveDelay = moveDelay;
                monster.AI = ai;
                monster.IsBoss = isBoss;
                monster.Undead = undead;
                monster.CanPush = canPush;
                monster.CanTame = canTame;

                // 更新 Stats - 需要通过 MonsterInfoStats 修改
                UpdateMonsterStat(monster, Stat.Health, health);
                UpdateMonsterStat(monster, Stat.MinAC, minAC);
                UpdateMonsterStat(monster, Stat.MaxAC, maxAC);
                UpdateMonsterStat(monster, Stat.MinMR, minMR);
                UpdateMonsterStat(monster, Stat.MaxMR, maxMR);
                UpdateMonsterStat(monster, Stat.MinDC, minDC);
                UpdateMonsterStat(monster, Stat.MaxDC, maxDC);
                UpdateMonsterStat(monster, Stat.MinMC, minMC);
                UpdateMonsterStat(monster, Stat.MaxMC, maxMC);
                UpdateMonsterStat(monster, Stat.MinSC, minSC);
                UpdateMonsterStat(monster, Stat.MaxSC, maxSC);
                UpdateMonsterStat(monster, Stat.Accuracy, accuracy);
                UpdateMonsterStat(monster, Stat.Agility, agility);

                // 重新计算 Stats
                monster.StatsChanged();

                SEnvir.Log($"[Admin] 修改怪物属性: [{monsterIndex}] {oldName} -> {monsterName}");
                var success = new
                {
                    success = true,
                    message = $"怪物 [{monsterIndex}] {monsterName} 属性已更新",
                    data = ToViewModel(monster)
                };
                if (IsAjaxRequest()) return new JsonResult(success);

                Message = success.message;
                LoadMonsters();
                return Page();
            }
            catch (System.Exception ex)
            {
                var result = new { success = false, message = $"修改失败: {ex.Message}" };
                if (IsAjaxRequest()) return new JsonResult(result);

                Message = result.message;
                LoadMonsters();
                return Page();
            }
        }

        private void UpdateMonsterStat(MonsterInfo monster, Stat stat, int value)
        {
            if (monster == null || monster.MonsterInfoStats == null) return;

            // 3.0.0.147：增删属性一律经主线程
            SEnvir.RunOnMainThread(() =>
            {
                var existingStat = monster.MonsterInfoStats.FirstOrDefault(s => s.Stat == stat);
                if (existingStat != null)
                {
                    if (value == 0)
                    {
                        // 删除为0的属性
                        monster.MonsterInfoStats.Remove(existingStat);
                    }
                    else
                    {
                        existingStat.Amount = value;
                    }
                }
                else if (value != 0)
                {
                    // 创建新属性
                    var newStat = SEnvir.MonsterStatList?.CreateNewObject();
                    if (newStat != null)
                    {
                        newStat.Stat = stat;
                        newStat.Amount = value;
                        newStat.Monster = monster;
                        monster.MonsterInfoStats.Add(newStat);
                    }
                }
            }, 5000, $"Monsters.UpdateStat {stat}");
        }

        // ==================== 3.0.0.87 掉落配置（怪物侧：这个怪爆什么、爆率多少） ====================

        /// <summary>读取某个怪物的全部掉落记录</summary>
        public IActionResult OnGetMonsterDrops(int monsterIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            try
            {
                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null)
                    return new JsonResult(new { success = false, message = "怪物不存在" });

                var drops = monster.Drops
                    .Where(d => d.Item != null)
                    .OrderByDescending(d => (int)d.Item.Rarity)
                    .ThenBy(d => d.Item.Index)
                    .Select(d => new DropEntryViewModel
                    {
                        ItemIndex = d.Item.Index,
                        ItemName = d.Item.ItemName ?? "",
                        ItemType = d.Item.ItemType.ToString(),
                        ItemRarity = (int)d.Item.Rarity,
                        Chance = d.Chance,
                        Amount = d.Amount,
                        DropSet = d.DropSet,
                        PartOnly = d.PartOnly,
                        Easter = d.EasterEvent
                    })
                    .ToList();

                return new JsonResult(new
                {
                    success = true,
                    data = new
                    {
                        monsterIndex = monster.Index,
                        monsterName = monster.MonsterName ?? "",
                        level = monster.Level,
                        isBoss = monster.IsBoss,
                        drops
                    }
                });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>按名字片段/ID 搜索怪物（输入 1 个字即可）</summary>
        public IActionResult OnGetSearchMonsters(string? q, int limit = 40)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            try
            {
                var all = SEnvir.MonsterInfoList?.Binding;
                if (all == null)
                    return new JsonResult(new { success = true, data = new List<object>() });

                string kw = (q ?? "").Trim();
                if (kw.Length == 0)
                    return new JsonResult(new { success = true, data = new List<object>() });

                if (limit < 1 || limit > 200) limit = 40;

                var list = all
                    .Where(m => (m.MonsterName?.Contains(kw, System.StringComparison.OrdinalIgnoreCase) ?? false)
                                || m.Index.ToString() == kw)
                    .OrderByDescending(m => m.IsBoss)
                    .ThenByDescending(m => m.Level)
                    .ThenBy(m => m.Index)
                    .Take(limit)
                    .Select(m => new
                    {
                        index = m.Index,
                        name = m.MonsterName ?? "",
                        level = m.Level,
                        isBoss = m.IsBoss
                    })
                    .ToList();

                return new JsonResult(new { success = true, data = list });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>按名字片段/ID 搜索物品（输入 1 个字即可）</summary>
        public IActionResult OnGetSearchItems(string? q, int limit = 30)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            try
            {
                var all = SEnvir.ItemInfoList?.Binding;
                if (all == null)
                    return new JsonResult(new { success = true, data = new List<object>() });

                string kw = (q ?? "").Trim();
                if (kw.Length == 0)
                    return new JsonResult(new { success = true, data = new List<object>() });

                if (limit < 1 || limit > 200) limit = 30;

                var list = all
                    .Where(i => (i.ItemName?.Contains(kw, System.StringComparison.OrdinalIgnoreCase) ?? false)
                                || i.Index.ToString() == kw)
                    .OrderByDescending(i => (int)i.Rarity)
                    .ThenBy(i => i.Index)
                    .Take(limit)
                    .Select(i => new
                    {
                        index = i.Index,
                        name = i.ItemName ?? "",
                        type = i.ItemType.ToString(),
                        rarity = (int)i.Rarity,
                        dropCount = i.Drops?.Count ?? 0
                    })
                    .ToList();

                return new JsonResult(new { success = true, data = list });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>新增或修改某个怪物的一条掉落（怪物没掉过该物品时自动新建）</summary>
        public IActionResult OnPostSaveMonsterDrop(int monsterIndex, int itemIndex, int chance, int amount,
            int dropSet, bool partOnly, bool easter)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            try
            {
                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null) return new JsonResult(new { success = false, message = "怪物不存在" });

                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null) return new JsonResult(new { success = false, message = "物品不存在" });

                if (chance < 1) chance = 1;
                if (amount < 1) amount = 1;

                // 3.0.0.147：掉落增改回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var drop = monster.Drops.FirstOrDefault(d => d.Item == item);
                    bool isNewLocal = drop == null;
                    if (isNewLocal)
                    {
                        drop = SEnvir.DropInfoList?.CreateNewObject();
                        if (drop == null)
                        {
                            doneMsg = "创建掉落记录失败";
                            return;
                        }
                        drop.Item = item;
                        drop.Monster = monster;
                        monster.Drops.Add(drop);
                    }

                    drop.Chance = chance;
                    drop.Amount = amount;
                    drop.DropSet = dropSet;
                    drop.PartOnly = partOnly;
                    drop.EasterEvent = easter;

                    SEnvir.Log($"[Admin] 掉落配置(怪物侧) {(isNewLocal ? "新增" : "修改")}: {monster.MonsterName}[{monster.Index}] 掉 {item.ItemName}[{item.Index}] 1/{chance} 数量{amount} 掉落组{dropSet} 仅部件{partOnly} 节日{easter}");

                    doneMsg = isNewLocal
                        ? $"已添加：{monster.MonsterName} 掉 {item.ItemName}（1/{chance}）"
                        : $"已修改：{monster.MonsterName} 掉 {item.ItemName}（1/{chance}）";
                }, 8000, $"Monsters.SaveDrop {monsterIndex}/{itemIndex}");

                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，保存指令未在 8 秒内执行，请稍后重试" });

                // 3.0.0.180-C293：改完掉落立刻入队落库（以前只改内存，不点「保存并生效」重启就回档）
                SEnvir.QueueSaveSystem($"掉落(怪物侧) {monsterIndex}/{itemIndex}");

                return new JsonResult(new { success = true, message = doneMsg });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"保存失败: {ex.Message}" });
            }
        }

        /// <summary>删除某个怪物的一条掉落</summary>
        public IActionResult OnPostDeleteMonsterDrop(int monsterIndex, int itemIndex)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            try
            {
                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null) return new JsonResult(new { success = false, message = "怪物不存在" });

                var drop = monster.Drops.FirstOrDefault(d => d.Item != null && d.Item.Index == itemIndex);
                if (drop == null) return new JsonResult(new { success = false, message = "该记录不存在" });

                string iname = drop.Item?.ItemName ?? itemIndex.ToString();

                // 3.0.0.147：Delete 回主线程
                bool ran = SEnvir.RunOnMainThread(() => drop.Delete(), 8000, $"Monsters.DeleteDrop {monsterIndex}/{itemIndex}");
                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，删除指令未在 8 秒内执行，请稍后重试" });

                SEnvir.Log($"[Admin] 掉落配置(怪物侧) 删除: {monster.MonsterName}[{monster.Index}] 掉 {iname}");

                // 3.0.0.180-C293：删除立刻入队落库
                SEnvir.QueueSaveSystem($"删除掉落(怪物侧) {monsterIndex}/{itemIndex}");

                return new JsonResult(new { success = true, message = $"已删除：{monster.MonsterName} 掉 {iname}" });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"删除失败: {ex.Message}" });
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

    public class MonsterViewModel
    {
        public int Index { get; set; }
        public string MonsterName { get; set; } = "";
        /// <summary>刷新点数量（0 = 素材/占位怪，游戏里不会出现）</summary>
        public int SpawnPoints { get; set; }
        /// <summary>所有刷新点的刷出总只数</summary>
        public int SpawnTotal { get; set; }
        public int Level { get; set; }
        public long Experience { get; set; }
        public int HP { get; set; }
        public int MinAC { get; set; }
        public int MaxAC { get; set; }
        public int MinDC { get; set; }
        public int MaxDC { get; set; }
        public int ViewRange { get; set; }
        public bool IsBoss { get; set; }
    }

    public class MonsterDetailViewModel
    {
        public int Index { get; set; }
        public string MonsterName { get; set; } = "";
        public int Level { get; set; }
        public long Experience { get; set; }
        public int ViewRange { get; set; }
        public int CoolEye { get; set; }
        public int AttackDelay { get; set; }
        public int MoveDelay { get; set; }
        /// <summary>AI 行为模板编号，决定怪物实体类与攻击方式（见 MonsterObject.GetMonster 的 switch）。</summary>
        public int AI { get; set; }
        public bool IsBoss { get; set; }
        public bool Undead { get; set; }
        public bool CanPush { get; set; }
        public bool CanTame { get; set; }
        // Stats
        public int Health { get; set; }
        public int MinAC { get; set; }
        public int MaxAC { get; set; }
        public int MinMR { get; set; }
        public int MaxMR { get; set; }
        public int MinDC { get; set; }
        public int MaxDC { get; set; }
        public int MinMC { get; set; }
        public int MaxMC { get; set; }
        public int MinSC { get; set; }
        public int MaxSC { get; set; }
        public int Accuracy { get; set; }
        public int Agility { get; set; }
    }
}
