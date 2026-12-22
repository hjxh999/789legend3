using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;

namespace Server.Web.Pages
{
    /// <summary>
    /// 假人（虚拟玩家）管理页。
    /// 配置保存在 datas/BotConfig.json，保存后按新配置重建（旧假人下线、按数量重新上线），不用重启服务器。
    /// 2.2：装备面板、后台换装、下线/上线/删除、低等级阈值、动态匹配绑定、满级转生展示。
    /// 2.2.1：跟随/黄红名 PK/抢怪/技能满级配置；所有写操作与装备面板走 fetch + JSON 局部刷新，整页不跳转、不回顶部。
    /// </summary>
    [Authorize]
    public class BotsModel : PageModel
    {
        public BotConfig Config { get; set; } = new();
        public List<BotManager.BotSummary> Bots { get; set; } = new();
        public GearPanelView? Panel { get; set; }
        public string? Message { get; set; }
        public string? MessageType { get; set; } = "info";

        /// <summary>技能分类只读表（攻击型 / 增益型 / 被动型）</summary>
        public List<SkillCategoryRow> CategoryRows { get; set; } = new();

        public class SkillCategoryRow
        {
            public int Id;
            public string Name = "";
            public string Category = "";
            public int MinPower;
            public int MaxPower;
        }

        /// <summary>仅测试模式（环境变量 ZIRCON_BOTTEST=1）才展示模拟真人入口</summary>
        public bool TestMode => BotManager.TestModeAvailable;

        public int OnlineCount => Bots.Count(x => x.Online);

        public List<(string Value, string Name)> ClassOptions { get; } = new()
        {
            ("Warrior", "战士"),
            ("Wizard", "法师"),
            ("Taoist", "道士"),
            ("Assassin", "刺客"),
        };

        public static string ClassName(MirClass cls)
        {
            return cls switch
            {
                MirClass.Warrior => "战士",
                MirClass.Wizard => "法师",
                MirClass.Taoist => "道士",
                MirClass.Assassin => "刺客",
                _ => cls.ToString()
            };
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;
            if (int.TryParse(permissionClaim, out int permValue)) return permValue >= (int)required;
            return false;
        }

        private bool IsAjaxRequest()
        {
            if (HttpContext?.Request?.Headers == null) return false;
            return HttpContext.Request.Headers.TryGetValue("X-Requested-With", out var values)
                   && values.Any(v => v.Equals("XMLHttpRequest", StringComparison.OrdinalIgnoreCase));
        }

        private void Load()
        {
            Config = BotManager.Config;
            Bots = BotManager.ListAll();
            CategoryRows = BotManager.SkillCategoryTable()
                .Select(r => new SkillCategoryRow
                {
                    Id = (int)r.Magic,
                    Name = r.Name,
                    Category = BotManager.SkillCategoryText(r.Category),
                    MinPower = r.MinPower,
                    MaxPower = r.MaxPower
                }).ToList();
        }

        public void OnGet()
        {
            Load();
        }

        // ---------------- JSON DTO（前端 fetch 局部刷新用，字段与页面列一一对应） ----------------

        private static object RowDto(BotManager.BotSummary b) => new
        {
            name = b.Name,
            email = b.Email,
            online = b.Online,
            isBound = b.IsBound,
            owner = b.Owner,
            @class = b.Class,
            level = b.Level,
            rebirth = b.Rebirth,
            power = b.Power,
            map = b.Map,
            state = b.State,
            kills = b.Kills,
            playerKills = b.PlayerKills,
            skillCasts = b.SkillCasts,
            normalAttacks = b.NormalAttacks,
            potionDrinks = b.PotionDrinks,
            equipmentCount = b.EquipmentCount,
            deathCount = b.DeathCount,
            lastDeathTime = b.LastDeathTime,
            targetType = string.IsNullOrEmpty(b.TargetType) ? "无" : b.TargetType,
            targetMap = b.TargetMap,
            lastTravelTime = b.LastTravelTime,
            lootToday = b.LootToday,
            distToAnchor = b.DistToAnchor,
            stuckCount = b.StuckCount,
            lastEscapeTime = b.LastEscapeTime,
            weaponName = b.WeaponName,
            weaponGrowth = b.WeaponGrowth,
            weaponRefine = b.WeaponRefine,
            lastForge = b.LastForge,
            buffText = b.BuffText,
            modeText = b.ModeText,
            attackSkill = string.IsNullOrEmpty(b.AttackSkill) ? "-" : b.AttackSkill
        };

        private static object SlotDto(GearSlotView s) => new
        {
            slot = (int)s.Slot,
            slotName = s.SlotName,
            itemName = s.ItemName,
            statsText = s.StatsText,
            reqText = s.ReqText,
            equipped = s.Equipped,
            bagIndex = s.BagIndex
        };

        private static object PanelDto(GearPanelView v) => new
        {
            name = v.Name,
            email = v.Email,
            ownerKey = v.OwnerKey,
            @class = v.Class,
            level = v.Level,
            rebirth = v.Rebirth,
            power = v.Power,
            online = v.Online,
            map = v.Map,
            state = v.State,
            isBound = v.IsBound,
            slots = v.Slots.Select(SlotDto).ToList(),
            bag = v.Bag.Select(SlotDto).ToList(),
            candidates = v.Candidates.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.Select(SlotDto).ToList())
        };

        public IActionResult OnPostSave(bool enabled, int count, string namePrefix, int level, string mapName,
            int wanderRadius, bool attackMonsters, int maxTargetLevelGap, int maxTargetDistance, int reviveDelaySeconds,
            bool attackPlayers, int pvPMaxLevelGap, bool pickUpItems, int lootRadius, bool starterGear,
            bool chat, int chatIntervalSeconds, string[] classes,
            int minTargetPlayerLevel, int playerSpawnDelaySeconds, int botsPerPlayer, int levelRange, int boundMinLevel, int retaliationWindowSeconds,
            int followRadius, bool aggroRedYellow, bool contestWhiteMonsters, bool maxSkillLevelOnLearn,
            bool autoTravelByLevel, int travelIdleSeconds, int travelReturnIdleSeconds, int travelLevelRange,
            bool ignoreLootProtection, bool runEnabled, bool runChaseOnly, bool runWander, int initialRareRate,
            bool botWeaponForgeEnabled, int botWeaponForgeSuccessRate, string botWeaponForgeQuality,
            bool keepWizardShield, bool keepTaoistAura, int buffRenewThresholdSeconds,
            bool vengeanceEnabled, int vengeanceSeconds, bool vengeanceChaseBeyondRadius,
            int baseBotSpawnIntervalSeconds, bool baseBotSpawnRandomOrder)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Load();
                Message = "权限不足，需要 Admin 权限";
                MessageType = "danger";
                return IsAjaxRequest() ? new JsonResult(new { success = false, message = Message }) : Page();
            }

            try
            {
                var cfg = BotManager.Config;

                cfg.Enabled = enabled;
                cfg.Count = Math.Max(0, Math.Min(50, count));
                cfg.NamePrefix = string.IsNullOrWhiteSpace(namePrefix) ? "路人" : namePrefix.Trim();
                cfg.Level = Math.Max(1, Math.Min(200, level));
                cfg.MapName = (mapName ?? "").Trim();
                cfg.WanderRadius = Math.Max(4, Math.Min(200, wanderRadius));
                cfg.AttackMonsters = attackMonsters;
                cfg.MaxTargetLevelGap = Math.Max(0, Math.Min(100, maxTargetLevelGap));
                cfg.MaxTargetDistance = Math.Max(1, Math.Min(30, maxTargetDistance));
                cfg.ReviveDelaySeconds = Math.Max(1, Math.Min(600, reviveDelaySeconds));
                cfg.Chat = chat;
                cfg.ChatIntervalSeconds = Math.Max(30, chatIntervalSeconds);

                cfg.AttackPlayers = attackPlayers;
                cfg.PvPMaxLevelGap = Math.Max(0, Math.Min(100, pvPMaxLevelGap));
                cfg.PickUpItems = pickUpItems;
                cfg.LootRadius = Math.Max(1, Math.Min(12, lootRadius));
                cfg.StarterGear = starterGear;

                // 2.2 新字段
                cfg.MinTargetPlayerLevel = Math.Max(0, Math.Min(200, minTargetPlayerLevel));
                cfg.PlayerSpawnDelaySeconds = Math.Max(0, Math.Min(600, playerSpawnDelaySeconds));
                cfg.BotsPerPlayer = Math.Max(0, Math.Min(20, botsPerPlayer));
                cfg.LevelRange = Math.Max(0, Math.Min(30, levelRange));
                // 2.2.3 绑定假人最低等级（真人等级过低时兜底）
                cfg.BoundMinLevel = Math.Max(1, Math.Min(200, boundMinLevel));
                cfg.RetaliationWindowSeconds = Math.Max(1, Math.Min(300, retaliationWindowSeconds));

                // 2.2.1 第三批字段
                // 2.2.2 跟随半径上界放宽到 1..200；超出按 FollowRadiusMax 钳制，前端同步提示
                cfg.FollowRadius = Math.Max(1, Math.Min(cfg.FollowRadiusMax, followRadius));
                cfg.AggroRedYellow = aggroRedYellow;
                cfg.ContestWhiteMonsters = contestWhiteMonsters;
                cfg.MaxSkillLevelOnLearn = maxSkillLevelOnLearn;

                // 2.2.2 自动传送 / 拾取归属
                cfg.AutoTravelByLevel = autoTravelByLevel;
                cfg.TravelIdleSeconds = Math.Max(5, Math.Min(600, travelIdleSeconds));
                cfg.TravelReturnIdleSeconds = Math.Max(5, Math.Min(600, travelReturnIdleSeconds));
                cfg.TravelLevelRange = Math.Max(0, Math.Min(20, travelLevelRange));
                cfg.IgnoreLootProtection = ignoreLootProtection;

                // 2.2.2 F 跑/走切换
                cfg.RunEnabled = runEnabled;
                cfg.RunChaseOnly = runChaseOnly;
                // 2.2.3 巡逻/游走也跑
                cfg.RunWander = runWander;

                // 2.2.2 H 初始装备稀有率（优秀/精英各按该百分比，0..100）
                cfg.InitialRareRate = Math.Max(0, Math.Min(100, initialRareRate));

                // 2.2.2 P 假人自动精炼
                cfg.BotWeaponForgeEnabled = botWeaponForgeEnabled;
                cfg.BotWeaponForgeSuccessRate = Math.Max(0, Math.Min(100, botWeaponForgeSuccessRate));
                cfg.BotWeaponForgeQuality = string.IsNullOrWhiteSpace(botWeaponForgeQuality) ? "Standard" : botWeaponForgeQuality.Trim();

                // 2.2.2 Q 常驻盾/环
                cfg.KeepWizardShield = keepWizardShield;
                cfg.KeepTaoistAura = keepTaoistAura;
                cfg.BuffRenewThresholdSeconds = Math.Max(0, Math.Min(120, buffRenewThresholdSeconds));

                // 2.2.2 R 死战模式
                cfg.VengeanceEnabled = vengeanceEnabled;
                cfg.VengeanceSeconds = Math.Max(10, Math.Min(3600, vengeanceSeconds));
                cfg.VengeanceChaseBeyondRadius = vengeanceChaseBeyondRadius;

                // 2.2.2 S 基础假人逐个放出（0=一次性全放）
                cfg.BaseBotSpawnIntervalSeconds = Math.Max(0, Math.Min(60, baseBotSpawnIntervalSeconds));
                cfg.BaseBotSpawnRandomOrder = baseBotSpawnRandomOrder;

                var valid = new[] { "Warrior", "Wizard", "Taoist", "Assassin" };
                var chosen = (classes ?? Array.Empty<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x) && valid.Contains(x))
                    .Distinct()
                    .ToList();

                if (chosen.Count == 0) chosen.Add("Warrior");
                cfg.Classes = chosen;

                string backup = BotManager.Save(cfg);

                Load();

                Message = cfg.Enabled
                    ? $"已保存并重建：目标 {cfg.Count} 个，当前在线 {OnlineCount} 个" +
                      (string.IsNullOrEmpty(backup) ? "。" : $"；旧配置已备份为 {System.IO.Path.GetFileName(backup)}。")
                    : "已保存：假人功能已关闭，所有假人已下线。";

                MessageType = "success";

                if (IsAjaxRequest())
                    return new JsonResult(new { success = true, message = Message, onlineCount = OnlineCount, total = Bots.Count });
            }
            catch (Exception ex)
            {
                Load();
                Message = $"保存假人配置失败：{ex.Message}";
                MessageType = "danger";
                if (IsAjaxRequest()) return new JsonResult(new { success = false, message = Message });
            }

            return Page();
        }

        /// <summary>按当前配置全部踢下线再重新上线（改完配置没生效时用）</summary>
        public IActionResult OnPostRebuild()
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Load();
                Message = "权限不足，需要 Admin 权限";
                MessageType = "danger";
                return IsAjaxRequest() ? new JsonResult(new { success = false, message = Message }) : Page();
            }

            try
            {
                BotManager.Rebuild();
                Load();
                Message = BotManager.Config.Enabled
                    ? $"已按当前配置重建，在线 {OnlineCount} 个。"
                    : "假人功能当前是关闭状态，没有生成。";
                MessageType = "success";
            }
            catch (Exception ex)
            {
                Load();
                Message = $"重建失败：{ex.Message}";
                MessageType = "danger";
            }

            if (IsAjaxRequest())
                return new JsonResult(new { success = MessageType == "success", message = Message, onlineCount = OnlineCount, total = Bots.Count, rows = Bots.Select(RowDto).ToList() });
            return Page();
        }

        // ---------------- 2.2 装备面板 / 换装 / 下线 / 上线 / 删除 ----------------

        public IActionResult OnPostGearPanel(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            Load();
            Panel = BotManager.GetPanel(name);
            if (Panel == null)
            {
                var err = $"找不到假人 {name}";
                Message = err;
                MessageType = "danger";
                return IsAjaxRequest() ? new JsonResult(new { success = false, message = err }) : Page();
            }

            if (IsAjaxRequest()) return new JsonResult(new { success = true, message = "", panel = PanelDto(Panel) });
            return Page();
        }

        public IActionResult OnPostWearFromBag(string name, int slot, int bagIndex)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.WearFromBag(name, slot, bagIndex);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            Panel = BotManager.GetPanel(name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, panel = Panel == null ? null : PanelDto(Panel) });
            return Page();
        }

        public IActionResult OnPostTakeOff(string name, int slot)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.TakeOff(name, slot);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            Panel = BotManager.GetPanel(name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, panel = Panel == null ? null : PanelDto(Panel) });
            return Page();
        }

        public IActionResult OnPostEquipCandidate(string name, int slot, int candidateIndex)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.EquipCandidate(name, slot, candidateIndex);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            Panel = BotManager.GetPanel(name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, panel = Panel == null ? null : PanelDto(Panel) });
            return Page();
        }

        public IActionResult OnPostGoOffline(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.GoOffline(name);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            var row = Bots.FirstOrDefault(x => x.Name == name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, row = row == null ? null : RowDto(row) });
            return Page();
        }

        public IActionResult OnPostGoOnline(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.GoOnline(name);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            var row = Bots.FirstOrDefault(x => x.Name == name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, row = row == null ? null : RowDto(row) });
            return Page();
        }

        public IActionResult OnPostDeleteBot(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.DeleteBot(name);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, removed = ok, name });
            return Page();
        }

        // ---------------- 2.2.2 J/K：批量新增 / 批量下线 / 批量删除 / 强制保存 ----------------

        public IActionResult OnPostBatchAdd(bool randomCount, int fixedCount, int minCount, int maxCount,
            string classMode, bool levelByHuman, int fixedLevel, int levelCenter, int levelRange, string mapName)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var req = new BotManager.BatchAddRequest
            {
                RandomCount = randomCount,
                FixedCount = Math.Max(1, fixedCount),
                MinCount = Math.Max(1, minCount),
                MaxCount = Math.Max(1, maxCount),
                ClassMode = classMode ?? "Random",
                LevelByHuman = levelByHuman,
                FixedLevel = fixedLevel,
                LevelCenter = levelCenter,
                LevelRange = Math.Max(0, levelRange),
                MapName = (mapName ?? "").Trim()
            };

            var r = BotManager.EnqueueBatchAdd(req);
            Load();
            if (IsAjaxRequest())
                return new JsonResult(new { success = r.Ok, message = r.Message, requested = r.Requested, capacity = r.Capacity, current = r.Current, total = Bots.Count, onlineCount = OnlineCount, rows = Bots.Select(RowDto).ToList() });
            Message = r.Message;
            MessageType = r.Ok ? "success" : "danger";
            return Page();
        }

        public IActionResult OnPostBatchOffline(string[] names)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var list = BotManager.BatchOffline(names ?? Array.Empty<string>());
            Load();
            var ok = list.Count(x => x.Ok);
            var msg = $"批量下线完成：成功 {ok}，失败 {list.Count - ok}";
            if (IsAjaxRequest()) return new JsonResult(new { success = ok > 0, message = msg, results = list.Select(x => new { name = x.Name, ok = x.Ok, message = x.Message }).ToList(), rows = Bots.Select(RowDto).ToList() });
            Message = msg; MessageType = ok > 0 ? "success" : "danger";
            return Page();
        }

        public IActionResult OnPostBatchDelete(string[] names)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var list = BotManager.BatchDelete(names ?? Array.Empty<string>());
            Load();
            var ok = list.Count(x => x.Ok);
            var msg = $"批量删除完成：成功 {ok}，失败 {list.Count - ok}（安全闸仅允许删除 bot 内部账号）";
            if (IsAjaxRequest()) return new JsonResult(new { success = ok > 0, message = msg, results = list.Select(x => new { name = x.Name, ok = x.Ok, message = x.Message }).ToList(), rows = Bots.Select(RowDto).ToList() });
            Message = msg; MessageType = ok > 0 ? "success" : "danger";
            return Page();
        }

        public IActionResult OnPostForceSave()
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.ForceSaveAll();
            Load();
            Message = msg; MessageType = ok ? "success" : "danger";
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg });
            return Page();
        }

        // ---------------- 仅测试用：模拟真人（ZIRCON_BOTTEST=1） ----------------

        public IActionResult OnPostTestEnterHuman(int level, int rebirth = 0)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.TestEnterHuman(level, Config.MapName, rebirth);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, onlineCount = OnlineCount, total = Bots.Count, rows = Bots.Select(RowDto).ToList() });
            return Page();
        }

        public IActionResult OnPostTestLeaveHuman()
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.TestLeaveHuman();
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, onlineCount = OnlineCount, total = Bots.Count, rows = Bots.Select(RowDto).ToList() });
            return Page();
        }

        /// <summary>仅测试模式：把指定假人拉到满级，触发自动转生判定。</summary>
        public IActionResult OnPostTestMaxLevel(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) { Load(); return IsAjaxRequest() ? new JsonResult(new { success = false, message = "权限不足" }) : Page(); }

            var (ok, msg) = BotManager.TestForceMaxLevel(name);
            Message = msg;
            MessageType = ok ? "success" : "danger";
            Load();
            Panel = BotManager.GetPanel(name);
            if (IsAjaxRequest()) return new JsonResult(new { success = ok, message = msg, panel = Panel == null ? null : PanelDto(Panel) });
            return Page();
        }

        // ---------------- 2.2.1 补测专用（ZIRCON_BOTTEST=1，生产关闭） ----------------

        public IActionResult OnPostTestKillBot(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestKillBot(name));
        }

        public IActionResult OnPostTestScanGround(string name, int radius = 3)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestScanGround(name, radius));
        }

        public IActionResult OnPostTestSetHumanPk(int pk)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestSetHumanPk(pk));
        }

        public IActionResult OnPostTestHumanInfo()
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestHumanInfo());
        }

        public IActionResult OnPostTestRetaliation(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestRecordRetaliation(name));
        }

        public IActionResult OnPostTestForgeRolls(int rolls, int level, string quality, int overrideRate)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestForgeRolls(rolls, level, quality, overrideRate));
        }

        public IActionResult OnPostTestMoveHuman(int x, int y)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestMoveHuman(x, y));
        }

        public IActionResult OnPostTestLocate()
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestLocate());
        }

        public IActionResult OnPostTestBotDiagnose(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestBotDiagnose(name));
        }

        public IActionResult OnPostTestGrantPotion(string name, bool wantMana, int count)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestGrantPotion(name, wantMana, count));
        }

        public IActionResult OnPostTestEnsureSkills(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestEnsureSkills(name));
        }

        public IActionResult OnPostTestBotState(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestBotState(name));
        }

        public IActionResult OnPostTestMountBot(string name, int horse)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestMountBot(name, horse));
        }

        public IActionResult OnPostTestUnmountBot(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestUnmountBot(name));
        }

        public IActionResult OnPostTestUseInventorySlot(string name, int slot)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestUseInventorySlot(name, slot));
        }

        public IActionResult OnPostTestPacketGuild(string name)
        {
            if (!HasPermission(AccountIdentity.Admin)) return new JsonResult(new { success = false, message = "权限不足" });
            return new JsonResult(BotManager.TestPacketGuild(name));
        }
    }
}
