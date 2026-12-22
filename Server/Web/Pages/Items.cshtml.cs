using System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;
using Library.SystemModels;
using Library;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    [Authorize]
    [IgnoreAntiforgeryToken] // 物品页大量 AJAX POST（掉落增改删、批量爆率），前端不带 token；与 Npcs/Save 页同口径
    public class ItemsModel : PageModel
    {
        public List<ItemViewModel> Items { get; set; } = new();
        public int TotalCount { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? ItemType { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? SortBy { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? SortOrder { get; set; }

        /// <summary>显示高级物品（Rarity.Superior）</summary>
        [BindProperty(SupportsGet = true)]
        public bool ShowSuperior { get; set; }

        /// <summary>显示稀世物品（Rarity.Elite）</summary>
        [BindProperty(SupportsGet = true)]
        public bool ShowElite { get; set; }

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

        public void OnGet()
        {
            LoadItems();
        }

        private ItemViewModel ToViewModel(ItemInfo item)
        {
            return new ItemViewModel
            {
                Index = item.Index,
                ItemName = item.ItemName ?? "Unknown",
                ItemType = item.ItemType.ToString(),
                RequiredType = item.RequiredType.ToString(),
                RequiredAmount = item.RequiredAmount,
                Price = item.Price,
                StackSize = item.StackSize,
                Rarity = item.Rarity.ToString(),
                Effect = item.Effect.ToString(),
                SellRatePct = (double)Math.Round(item.SellRate * 100, 1),
                CanSell = item.CanSell,
                SetName = item.Set?.SetName ?? ""
            };
        }

        private void LoadItems()
        {
            try
            {
                if (SEnvir.ItemInfoList?.Binding == null) return;

                var query = SEnvir.ItemInfoList.Binding.AsEnumerable();

                // Keyword filter
                if (!string.IsNullOrWhiteSpace(Keyword))
                {
                    query = query.Where(i =>
                        (i.ItemName?.Contains(Keyword, System.StringComparison.OrdinalIgnoreCase) ?? false) ||
                        i.Index.ToString().Contains(Keyword));
                }

                // ItemType filter
                if (!string.IsNullOrWhiteSpace(ItemType) && System.Enum.TryParse<ItemType>(ItemType, out var type))
                {
                    query = query.Where(i => i.ItemType == type);
                }

                // 稀有度筛选：显示高级物品(Superior) / 显示稀世物品(Elite)，两者都勾选则同时显示
                if (ShowSuperior && ShowElite)
                {
                    query = query.Where(i => i.Rarity == Library.Rarity.Superior || i.Rarity == Library.Rarity.Elite);
                }
                else if (ShowSuperior)
                {
                    query = query.Where(i => i.Rarity == Library.Rarity.Superior);
                }
                else if (ShowElite)
                {
                    query = query.Where(i => i.Rarity == Library.Rarity.Elite);
                }

                TotalCount = query.Count();

                // Sorting
                bool descending = string.Equals(SortOrder, "desc", System.StringComparison.OrdinalIgnoreCase);

                query = SortBy?.ToLower() switch
                {
                    "price" => descending ? query.OrderByDescending(i => i.Price) : query.OrderBy(i => i.Price),
                    "name" => descending ? query.OrderByDescending(i => i.ItemName) : query.OrderBy(i => i.ItemName),
                    "level" => descending ? query.OrderByDescending(i => i.RequiredAmount) : query.OrderBy(i => i.RequiredAmount),
                    "index" => descending ? query.OrderByDescending(i => i.Index) : query.OrderBy(i => i.Index),
                    "rarity" => descending ? query.OrderByDescending(i => i.Rarity) : query.OrderBy(i => i.Rarity),
                    "stacksize" => descending ? query.OrderByDescending(i => i.StackSize) : query.OrderBy(i => i.StackSize),
                    _ => query.OrderBy(i => i.ItemType).ThenBy(i => i.RequiredAmount) // default sorting
                };

                Items = query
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

        public IActionResult OnPostGiveItem(string playerName, int itemIndex, int count)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = "权限不足，需要 Admin 权限" });

                Message = "权限不足，需要 Admin 权限";
                LoadItems();
                return Page();
            }

            try
            {
                var player = SEnvir.Players.FirstOrDefault(p =>
                    p?.Character?.CharacterName?.Equals(playerName, System.StringComparison.OrdinalIgnoreCase) == true);

                if (player == null)
                {
                    if (IsAjaxRequest())
                        return new JsonResult(new { success = false, message = $"玩家 {playerName} 不在线" });

                    Message = $"玩家 {playerName} 不在线";
                    LoadItems();
                    return Page();
                }

                var itemInfo = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (itemInfo == null)
                {
                    if (IsAjaxRequest())
                        return new JsonResult(new { success = false, message = $"物品索引 {itemIndex} 不存在" });

                    Message = $"物品索引 {itemIndex} 不存在";
                    LoadItems();
                    return Page();
                }

                // Create item and give to player
                var item = SEnvir.CreateFreshItem(itemInfo);
                if (item != null)
                {
                    item.Count = count > 0 ? count : 1;
                    if (player.CanGainItems(false, new ItemCheck(item, item.Count, item.Flags, item.ExpireTime)))
                    {
                        player.GainItem(item);
                        SEnvir.Log($"[Admin] 给予物品: {playerName} <- {count}x {itemInfo.ItemName}");
                        if (IsAjaxRequest())
                            return new JsonResult(new { success = true, message = $"已给予 {playerName} {count}x {itemInfo.ItemName}" });

                        Message = $"已给予 {playerName} {count}x {itemInfo.ItemName}";
                    }
                    else
                    {
                        if (IsAjaxRequest())
                            return new JsonResult(new { success = false, message = $"{playerName} 背包已满" });

                        Message = $"{playerName} 背包已满";
                    }
                }
            }
            catch (System.Exception ex)
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = $"操作失败: {ex.Message}" });

                Message = $"操作失败: {ex.Message}";
            }

            if (IsAjaxRequest())
                return new JsonResult(new { success = false, message = "未知错误" });

            LoadItems();
            return Page();
        }

        // 在线玩家姓名列表 (AJAX，供给予弹窗自动补全)
        public IActionResult OnGetOnlinePlayers()
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足" });
            }

            try
            {
                var snapshot = SEnvir.Players != null
                    ? new List<PlayerObject>(SEnvir.Players)
                    : new List<PlayerObject>();

                var names = snapshot
                    .Where(p => p?.Character != null)
                    .Select(p => p.Character.CharacterName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .OrderBy(n => n)
                    .ToList();

                return new JsonResult(new { success = true, data = names });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        // 获取物品详情 (AJAX)
        public IActionResult OnGetItemDetail(int itemIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足" });
            }

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null)
                {
                    return new JsonResult(new { success = false, message = "物品不存在" });
                }

                var detail = new ItemDetailViewModel
                {
                    Index = item.Index,
                    ItemName = item.ItemName ?? "",
                    ItemType = (int)item.ItemType,
                    RequiredClass = (int)item.RequiredClass,
                    RequiredGender = (int)item.RequiredGender,
                    RequiredType = (int)item.RequiredType,
                    RequiredAmount = item.RequiredAmount,
                    Shape = item.Shape,
                    Effect = (int)item.Effect,
                    Image = item.Image,
                    Durability = item.Durability,
                    Price = item.Price,
                    Weight = item.Weight,
                    StackSize = item.StackSize,
                    Rarity = (int)item.Rarity,
                    // 2.2.2 十项属性开关 + 出售比例 + 套装
                    CanRepair = item.CanRepair,
                    CanSell = item.CanSell,
                    CanStore = item.CanStore,
                    CanTrade = item.CanTrade,
                    CanDrop = item.CanDrop,
                    CanDeathDrop = item.CanDeathDrop,
                    AllowMonsterDrop = !item.BlockMonsterDrop,
                    CanAutoPot = item.CanAutoPot,
                    SellRatePct = (double)Math.Round(item.SellRate * 100, 1),
                    SetIndex = item.Set?.Index ?? 0,
                    SetName = item.Set?.SetName ?? "",
                    Stats = item.ItemStats?.Select(s => new ItemStatViewModel
                    {
                        StatType = (int)s.Stat,
                        StatName = s.Stat.ToString(),
                        Amount = s.Amount
                    }).ToList() ?? new List<ItemStatViewModel>()
                };

                return new JsonResult(new { success = true, data = detail });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        // 获取属性类型列表（分组）
        public IActionResult OnGetStatTypes()
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                return new JsonResult(new { success = false, message = "权限不足" });
            }

            // 定义属性分组
            var statGroups = new Dictionary<string, List<Stat>>
            {
                ["基础防御"] = new List<Stat> { Stat.MinAC, Stat.MaxAC, Stat.MinMR, Stat.MaxMR },
                ["攻击力"] = new List<Stat> { Stat.MinDC, Stat.MaxDC, Stat.MinMC, Stat.MaxMC, Stat.MinSC, Stat.MaxSC },
                ["基础属性"] = new List<Stat> { Stat.Health, Stat.Mana, Stat.Accuracy, Stat.Agility, Stat.AttackSpeed, Stat.Luck, Stat.Strength, Stat.Light },
                ["元素攻击"] = new List<Stat> { Stat.FireAttack, Stat.IceAttack, Stat.LightningAttack, Stat.WindAttack, Stat.HolyAttack, Stat.DarkAttack, Stat.PhantomAttack },
                ["元素抵抗"] = new List<Stat> { Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance, Stat.HolyResistance, Stat.DarkResistance, Stat.PhantomResistance, Stat.PhysicalResistance },
                ["元素亲和"] = new List<Stat> { Stat.FireAffinity, Stat.IceAffinity, Stat.LightningAffinity, Stat.WindAffinity, Stat.HolyAffinity, Stat.DarkAffinity, Stat.PhantomAffinity },
                ["特殊效果"] = new List<Stat> { Stat.LifeSteal, Stat.CriticalChance, Stat.CriticalDamage, Stat.DamageReduction, Stat.ReflectDamage, Stat.BlockChance, Stat.EvasionChance, Stat.MagicShield, Stat.Healing },
                ["负重背包"] = new List<Stat> { Stat.BagWeight, Stat.WearWeight, Stat.HandWeight, Stat.PickUpRadius },
                ["倍率加成"] = new List<Stat> { Stat.ExperienceRate, Stat.DropRate, Stat.GoldRate }
            };

            var result = new List<object>();
            foreach (var group in statGroups)
            {
                var items = group.Value.Select(s => new StatTypeInfo
                {
                    Value = (int)s,
                    Name = StatChineseName(s, group.Key),
                    Group = group.Key
                }).ToList();
                result.Add(new { group = group.Key, stats = items });
            }

            return new JsonResult(new { success = true, data = result });
        }

        /// <summary>
        /// C300：属性类型的中文名。直接取 Stat 枚举成员上 StatDescription 的 Title（本来就写着中文），
        /// 最小/最大成对出现的补上「（最小）」「（最大）」，否则下拉框里两个「物防」分不清；
        /// 元素类按分组补后缀（火焰→火焰攻击 / 火焰抵抗 / 火焰亲和），把 Title 里的「属性: 」前缀去掉。
        /// 反射取不到就退回英文枚举名，不能因为汉化把后台页面搞挂。
        /// </summary>
        private static string StatChineseName(Stat stat, string groupName)
        {
            try
            {
                var members = typeof(Stat).GetMember(stat.ToString());

                if (members != null && members.Length > 0)
                {
                    var description = members[0]
                        .GetCustomAttributes(typeof(StatDescription), false)
                        .OfType<StatDescription>()
                        .FirstOrDefault();

                    if (description != null && !string.IsNullOrWhiteSpace(description.Title))
                    {
                        string name = description.Title.Trim();

                        // 元素亲和的原 Title 是「属性: 火焰」，前缀去掉再补「亲和」
                        if (name.StartsWith("属性:", StringComparison.Ordinal))
                            name = name.Substring(3).Trim();

                        switch (groupName)
                        {
                            case "元素攻击":
                                if (!name.EndsWith("攻击", StringComparison.Ordinal)) name += "攻击";
                                break;
                            case "元素抵抗":
                                if (!name.EndsWith("抵抗", StringComparison.Ordinal) && !name.EndsWith("抗性", StringComparison.Ordinal)) name += "抵抗";
                                break;
                            case "元素亲和":
                                if (!name.EndsWith("亲和", StringComparison.Ordinal)) name += "亲和";
                                break;
                        }

                        // 最小/最大成对：Mode 就是 Min/Max 的直接给，用 MinStat/MaxStat 配对判断的补后缀
                        if (description.Mode == StatType.Min || (description.MinStat == stat && description.MaxStat != stat))
                            return name + "（最小）";

                        if (description.Mode == StatType.Max || (description.MaxStat == stat && description.MinStat != stat))
                            return name + "（最大）";

                        return name;
                    }
                }
            }
            catch
            {
                // 反射失败不能影响后台，退回英文名
            }

            return stat.ToString();
        }

        // 套装选项列表（物品编辑下拉）
        public IActionResult OnGetSetOptions()
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            var sets = (SEnvir.SetInfoList?.Binding ?? Enumerable.Empty<SetInfo>())
                .Select(s => new { index = s.Index, name = s.SetName ?? "" })
                .OrderBy(x => x.index)
                .ToList();
            return new JsonResult(new { success = true, data = sets });
        }

        /// <summary>2.2.2 把十项开关 / 出售比例 / 套装统一写回物品（SellRate 存储小数，0.5=50%；UI 传百分比）。</summary>
        private static void ApplyItemFlags(ItemInfo item, bool canRepair, bool canSell, bool canStore, bool canTrade, bool canDrop,
            bool canDeathDrop, bool allowMonsterDrop, bool canAutoPot, double sellRatePct, int setIndex)
        {
            item.CanRepair = canRepair;
            item.CanSell = canSell;
            item.CanStore = canStore;
            item.CanTrade = canTrade;
            item.CanDrop = canDrop;
            item.CanDeathDrop = canDeathDrop;
            item.BlockMonsterDrop = !allowMonsterDrop;
            item.CanAutoPot = canAutoPot;
            item.SellRate = sellRatePct > 0 ? (decimal)Math.Round(sellRatePct / 100.0, 4) : 0m;
            item.Set = setIndex > 0
                ? SEnvir.SetInfoList?.Binding.FirstOrDefault(s => s.Index == setIndex)
                : null;
        }

        // 新建物品
        public IActionResult OnPostCreateItem(
            string itemName,
            int itemType,
            int requiredClass,
            int requiredGender,
            int requiredType,
            int requiredAmount,
            int shape,
            int effect,
            int image,
            int durability,
            int price,
            int weight,
            int stackSize,
            int rarity,
            bool canRepair, bool canSell, bool canStore, bool canTrade, bool canDrop,
            bool canDeathDrop, bool allowMonsterDrop, bool canAutoPot,
            double sellRatePct, int setIndex,
            string? stats)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

                Message = "权限不足，需要 SuperAdmin 权限";
                LoadItems();
                return Page();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(itemName))
                {
                    if (IsAjaxRequest())
                        return new JsonResult(new { success = false, message = "物品名称不能为空" });

                    Message = "物品名称不能为空";
                    LoadItems();
                    return Page();
                }

                // 3.0.0.147：新建物品 + 写属性全部回主线程（CreateNewObject 含 Index 自增）
                int createdIndex = -1;
                object createdView = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var newItem = SEnvir.ItemInfoList?.CreateNewObject();
                    if (newItem == null) return;

                    newItem.ItemName = itemName;
                    newItem.ItemType = (ItemType)itemType;
                    newItem.RequiredClass = (RequiredClass)requiredClass;
                    newItem.RequiredGender = (RequiredGender)requiredGender;
                    newItem.RequiredType = (RequiredType)requiredType;
                    newItem.RequiredAmount = requiredAmount;
                    newItem.Shape = shape;
                    newItem.Effect = (ItemEffect)effect;
                    newItem.Image = image;
                    newItem.Durability = durability;
                    newItem.Price = price;
                    newItem.Weight = weight;
                    newItem.StackSize = stackSize > 0 ? stackSize : 1;
                    newItem.Rarity = (Rarity)rarity;

                    ApplyItemFlags(newItem, canRepair, canSell, canStore, canTrade, canDrop,
                        canDeathDrop, allowMonsterDrop, canAutoPot, sellRatePct, setIndex);

                    // 2.2.2 E：异步入队落库
                    SEnvir.QueueSaveSystem($"新建物品 {newItem.Index}");

                    // 处理属性
                    if (!string.IsNullOrWhiteSpace(stats))
                    {
                        UpdateItemStats(newItem, stats);
                    }

                    SEnvir.Log($"[Admin] 新建物品: [{newItem.Index}] {itemName}");
                    createdIndex = newItem.Index;
                    createdView = ToViewModel(newItem);
                }, 10000, $"Items.CreateItem {itemName}");

                if (!ran || createdIndex < 0)
                {
                    if (IsAjaxRequest())
                        return new JsonResult(new { success = false, message = "服务器繁忙，创建指令未在 10 秒内执行，请稍后重试" });

                    Message = "服务器繁忙，创建指令未在 10 秒内执行，请稍后重试";
                    LoadItems();
                    return Page();
                }

                if (IsAjaxRequest())
                {
                    return new JsonResult(new
                    {
                        success = true,
                        message = $"物品 [{createdIndex}] {itemName} 创建成功",
                        data = createdView
                    });
                }

                Message = $"物品 [{createdIndex}] {itemName} 创建成功";
            }
            catch (System.Exception ex)
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = $"创建失败: {ex.Message}" });

                Message = $"创建失败: {ex.Message}";
            }

            if (IsAjaxRequest())
                return new JsonResult(new { success = false, message = "未知错误" });

            LoadItems();
            return Page();
        }

        // 编辑物品
        public IActionResult OnPostUpdateItem(
            int itemIndex,
            string itemName,
            int itemType,
            int requiredClass,
            int requiredGender,
            int requiredType,
            int requiredAmount,
            int shape,
            int effect,
            int image,
            int durability,
            int price,
            int weight,
            int stackSize,
            int rarity,
            bool canRepair, bool canSell, bool canStore, bool canTrade, bool canDrop,
            bool canDeathDrop, bool allowMonsterDrop, bool canAutoPot,
            double sellRatePct, int setIndex,
            string? stats)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

                Message = "权限不足，需要 SuperAdmin 权限";
                LoadItems();
                return Page();
            }

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null)
                {
                    if (IsAjaxRequest())
                        return new JsonResult(new { success = false, message = $"物品索引 {itemIndex} 不存在" });

                    Message = $"物品索引 {itemIndex} 不存在";
                    LoadItems();
                    return Page();
                }

                var oldName = item.ItemName;

                item.ItemName = itemName;
                item.ItemType = (ItemType)itemType;
                item.RequiredClass = (RequiredClass)requiredClass;
                item.RequiredGender = (RequiredGender)requiredGender;
                item.RequiredType = (RequiredType)requiredType;
                item.RequiredAmount = requiredAmount;
                item.Shape = shape;
                item.Effect = (ItemEffect)effect;
                item.Image = image;
                item.Durability = durability;
                item.Price = price;
                item.Weight = weight;
                item.StackSize = stackSize > 0 ? stackSize : 1;
                item.Rarity = (Rarity)rarity;

                ApplyItemFlags(item, canRepair, canSell, canStore, canTrade, canDrop,
                    canDeathDrop, allowMonsterDrop, canAutoPot, sellRatePct, setIndex);

                // 处理属性
                if (!string.IsNullOrWhiteSpace(stats))
                {
                    UpdateItemStats(item, stats);
                }

                // 2.2.2 E：异步入队落库
                SEnvir.QueueSaveSystem($"物品 itemId={itemIndex}");

                SEnvir.Log($"[Admin] 修改物品: [{itemIndex}] {oldName} -> {itemName}");
                if (IsAjaxRequest())
                {
                    return new JsonResult(new
                    {
                        success = true,
                        message = $"物品 [{itemIndex}] {itemName} 已更新",
                        data = ToViewModel(item)
                    });
                }

                Message = $"物品 [{itemIndex}] {itemName} 已更新";
            }
            catch (System.Exception ex)
            {
                if (IsAjaxRequest())
                    return new JsonResult(new { success = false, message = $"修改失败: {ex.Message}" });

                Message = $"修改失败: {ex.Message}";
            }

            if (IsAjaxRequest())
                return new JsonResult(new { success = false, message = "未知错误" });

            LoadItems();
            return Page();
        }

        /// <summary>
        /// 更新物品属性
        /// </summary>
        /// <param name="item">物品对象</param>
        /// <param name="statsJson">属性JSON字符串，格式: [{"statType":1,"amount":10},...]</param>
        private void UpdateItemStats(ItemInfo item, string statsJson)
        {
            if (item == null || item.ItemStats == null) return;

            try
            {
                var statInputs = System.Text.Json.JsonSerializer.Deserialize<List<StatInput>>(
                    statsJson,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (statInputs == null) return;

                // 构建要保存的属性字典
                var newStats = new Dictionary<Stat, int>();
                foreach (var input in statInputs)
                {
                    var stat = (Stat)input.StatType;
                    if (input.Amount != 0)
                    {
                        newStats[stat] = input.Amount;
                    }
                }

                // 3.0.0.147：属性增删改一律经主线程（已在主线程时直接执行）
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    // 删除不再需要的属性
                    var toRemove = item.ItemStats.Where(s => !newStats.ContainsKey(s.Stat)).ToList();
                    foreach (var stat in toRemove)
                    {
                        item.ItemStats.Remove(stat);
                        // 从数据库中删除
                        stat.Delete();
                    }

                    // 更新或添加属性
                    foreach (var kvp in newStats)
                    {
                        var existingStat = item.ItemStats.FirstOrDefault(s => s.Stat == kvp.Key);
                        if (existingStat != null)
                        {
                            // 更新现有属性
                            existingStat.Amount = kvp.Value;
                            if (existingStat.Item != item)
                                existingStat.Item = item;
                        }
                        else
                        {
                            // 创建新属性
                            var newStat = SEnvir.ItemInfoStatList?.CreateNewObject();
                            if (newStat != null)
                            {
                                newStat.Stat = kvp.Key;
                                newStat.Amount = kvp.Value;
                                // 通过父集合添加，确保关联与回显一致
                                item.ItemStats.Add(newStat);
                            }
                        }
                    }

                    // 触发属性重算
                    item.StatsChanged();
                }, 8000, $"Items.UpdateStats {item.Index}");

                if (!ran)
                    SEnvir.Log($"[Admin] 更新物品属性超时未执行：Item[{item?.Index}]");
            }
            catch (System.Exception ex)
            {
                var preview = statsJson == null ? "" : statsJson[..System.Math.Min(200, statsJson.Length)];
                SEnvir.Log($"[Admin] 更新物品属性失败: {ex.Message}, StatsJsonPreview={preview}");
            }
        }

        // ==================== 3.0.0.87 掉落配置（物品侧：这个物品由哪些怪爆） ====================

        /// <summary>读取某个物品的全部爆出记录（怪物 / 爆率 / 数量 / 掉落组 / 仅部件 / 节日活动专属）</summary>
        public IActionResult OnGetItemDrops(int itemIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
                return new JsonResult(new { success = false, message = "权限不足" });

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null)
                    return new JsonResult(new { success = false, message = "物品不存在" });

                var drops = item.Drops
                    .Where(d => d.Monster != null)
                    .OrderByDescending(d => d.Monster.Level)
                    .ThenBy(d => d.Monster.Index)
                    .Select(d => new DropEntryViewModel
                    {
                        MonsterIndex = d.Monster.Index,
                        MonsterName = d.Monster.MonsterName ?? "",
                        MonsterLevel = d.Monster.Level,
                        IsBoss = d.Monster.IsBoss,
                        Tier = GetMonsterTier(d.Monster),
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
                        itemIndex = item.Index,
                        itemName = item.ItemName ?? "",
                        rarity = (int)item.Rarity,
                        blocked = item.BlockMonsterDrop,
                        drops
                    }
                });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>按名字片段/ID 搜索怪物（输入 1 个字即可），最多返回 limit 条</summary>
        public IActionResult OnGetSearchMonsters(string? q, int limit = 30)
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

                if (limit < 1 || limit > 200) limit = 30;

                var list = all
                    .Where(m => (m.MonsterName?.Contains(kw, System.StringComparison.OrdinalIgnoreCase) ?? false)
                                || m.Index.ToString() == kw)
                    .OrderBy(m => m.Level)
                    .ThenBy(m => m.Index)
                    .Take(limit)
                    .Select(m => new
                    {
                        index = m.Index,
                        name = m.MonsterName ?? "",
                        level = m.Level,
                        isBoss = m.IsBoss,
                        dropCount = m.Drops?.Count ?? 0
                    })
                    .ToList();

                return new JsonResult(new { success = true, data = list });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        /// <summary>新增或修改一条爆出记录（物品不存在该怪物时自动新建）</summary>
        public IActionResult OnPostSaveItemDrop(int itemIndex, int monsterIndex, int chance, int amount,
            int dropSet, bool partOnly, bool easter)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null) return new JsonResult(new { success = false, message = "物品不存在" });

                var monster = SEnvir.MonsterInfoList?.Binding?.FirstOrDefault(m => m.Index == monsterIndex);
                if (monster == null) return new JsonResult(new { success = false, message = "怪物不存在" });

                if (chance < 1) chance = 1;
                if (amount < 1) amount = 1;

                // 3.0.0.147：掉落增改回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var drop2 = item.Drops.FirstOrDefault(d => d.Monster == monster);
                    bool isNewLocal = drop2 == null;
                    if (isNewLocal)
                    {
                        drop2 = SEnvir.DropInfoList?.CreateNewObject();
                        if (drop2 == null)
                        {
                            doneMsg = "创建掉落记录失败";
                            return;
                        }
                        drop2.Item = item;
                        drop2.Monster = monster;
                        monster.Drops.Add(drop2);
                    }

                    drop2.Chance = chance;
                    drop2.Amount = amount;
                    drop2.DropSet = dropSet;
                    drop2.PartOnly = partOnly;
                    drop2.EasterEvent = easter;

                    SEnvir.Log($"[Admin] 掉落配置(物品侧) {(isNewLocal ? "新增" : "修改")}: {item.ItemName}[{item.Index}] @ {monster.MonsterName}[{monster.Index}] 1/{chance} 数量{amount} 掉落组{dropSet} 仅部件{partOnly} 节日{easter}");

                    doneMsg = isNewLocal
                        ? $"已添加：{monster.MonsterName} 掉 {item.ItemName}（1/{chance}）"
                        : $"已修改：{monster.MonsterName} 掉 {item.ItemName}（1/{chance}）";
                }, 8000, $"Items.SaveDrop {itemIndex}/{monsterIndex}");

                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，保存指令未在 8 秒内执行，请稍后重试" });

                // 3.0.0.180-C293：掉落属于 Users 库，属性赋值不会自动置脏，
                // 以前不点「保存并生效」就直接重启 = 回档。这里改完立刻入队落库。
                SEnvir.QueueSaveSystem($"掉落(物品侧) {itemIndex}/{monsterIndex}");

                return new JsonResult(new { success = true, message = doneMsg });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"保存失败: {ex.Message}" });
            }
        }

        /// <summary>删除某物品在某怪物身上的爆出记录</summary>
        public IActionResult OnPostDeleteItemDrop(int itemIndex, int monsterIndex)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null) return new JsonResult(new { success = false, message = "物品不存在" });

                var drop = item.Drops.FirstOrDefault(d => d.Monster != null && d.Monster.Index == monsterIndex);
                if (drop == null) return new JsonResult(new { success = false, message = "该记录不存在" });

                string mn = drop.Monster?.MonsterName ?? monsterIndex.ToString();

                // 3.0.0.147：Delete 回主线程
                bool ran = SEnvir.RunOnMainThread(() => drop.Delete(), 8000, $"Items.DeleteDrop {itemIndex}/{monsterIndex}");
                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，删除指令未在 8 秒内执行，请稍后重试" });

                SEnvir.Log($"[Admin] 掉落配置(物品侧) 删除: {item.ItemName}[{item.Index}] @ {mn}");

                // 3.0.0.180-C293：删除同样立刻落库，避免重启回档
                SEnvir.QueueSaveSystem($"删除掉落(物品侧) {itemIndex}/{monsterIndex}");

                return new JsonResult(new { success = true, message = $"已删除：{mn} 掉 {item.ItemName}" });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"删除失败: {ex.Message}" });
            }
        }

        /// <summary>怪物档位判定：与 dbq/爆率脚本口径一致 —— 非 BOSS 为普通怪，BOSS 且等级≥250 为大 BOSS，其余为精英怪（小 BOSS）</summary>
        private static string GetMonsterTier(MonsterInfo monster)
        {
            if (monster == null) return "?";
            if (!monster.IsBoss) return "普通怪";
            return monster.Level >= 250 ? "大BOSS" : "精英怪";
        }

        /// <summary>批量调整某物品的全部爆率：整体倍数相乘（可为小数，不允许负数，结果四舍五入取整）</summary>
        public IActionResult OnPostScaleItemDrops(int itemIndex, double factor)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            if (double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0)
                return new JsonResult(new { success = false, message = "倍率必须是大于 0 的数字" });

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null) return new JsonResult(new { success = false, message = "物品不存在" });

                int total = 0, changed = 0;
                string doneMsg = null;

                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    foreach (var d in item.Drops.Where(d => d.Monster != null))
                    {
                        total++;
                        long nc = (long)System.Math.Round(d.Chance * factor, System.MidpointRounding.AwayFromZero);
                        if (nc < 1) nc = 1;
                        if (nc > int.MaxValue) nc = int.MaxValue;
                        if ((int)nc != d.Chance)
                        {
                            d.Chance = (int)nc;
                            changed++;
                        }
                    }

                    SEnvir.Log($"[Admin] 批量爆率(整体): {item.ItemName}[{item.Index}] ×{factor} 调整 {changed}/{total} 条");
                    doneMsg = $"已按 ×{factor} 调整「{item.ItemName}」的爆率：{changed}/{total} 条发生变化";
                }, 15000, $"Items.ScaleDrops {itemIndex}");

                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，指令未在 15 秒内执行，请稍后重试" });
                return new JsonResult(new { success = true, message = doneMsg });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"批量调整失败: {ex.Message}" });
            }
        }

        /// <summary>按怪物档位分别批量调整爆率：普通怪 / 精英怪（小BOSS） / 大BOSS，各自相乘；倍率留空或 ≤0 表示该档不动</summary>
        public IActionResult OnPostScaleItemDropsByTier(int itemIndex, double normal, double elite, double boss)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
                return new JsonResult(new { success = false, message = "权限不足，需要 SuperAdmin 权限" });

            foreach (var f in new[] { normal, elite, boss })
            {
                if (double.IsNaN(f) || double.IsInfinity(f) || f < 0)
                    return new JsonResult(new { success = false, message = "倍率不能是负数" });
            }

            bool doNormal = normal > 0, doElite = elite > 0, doBoss = boss > 0;
            if (!doNormal && !doElite && !doBoss)
                return new JsonResult(new { success = false, message = "请至少填写一个档位的倍率（大于 0）" });

            try
            {
                var item = SEnvir.ItemInfoList?.Binding?.FirstOrDefault(i => i.Index == itemIndex);
                if (item == null) return new JsonResult(new { success = false, message = "物品不存在" });

                int total = 0;
                var hit = new System.Collections.Generic.Dictionary<string, int>();
                string doneMsg = null;

                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    foreach (var d in item.Drops.Where(d => d.Monster != null))
                    {
                        total++;
                        string tier = GetMonsterTier(d.Monster);
                        double f = 0;
                        if (tier == "普通怪" && doNormal) f = normal;
                        else if (tier == "精英怪" && doElite) f = elite;
                        else if (tier == "大BOSS" && doBoss) f = boss;
                        if (f <= 0) continue;

                        long nc = (long)System.Math.Round(d.Chance * f, System.MidpointRounding.AwayFromZero);
                        if (nc < 1) nc = 1;
                        if (nc > int.MaxValue) nc = int.MaxValue;
                        if ((int)nc != d.Chance)
                        {
                            d.Chance = (int)nc;
                            hit[tier] = (hit.TryGetValue(tier, out int c) ? c : 0) + 1;
                        }
                    }

                    string detail = string.Join("，", hit.Select(kv => kv.Key + " " + kv.Value + " 条"));
                    SEnvir.Log($"[Admin] 批量爆率(分档): {item.ItemName}[{item.Index}] 普通×{normal} 精英×{elite} 大BOSS×{boss} → {detail}");
                    doneMsg = $"已按档位调整「{item.ItemName}」：{detail}（共 {total} 条记录）";
                }, 15000, $"Items.ScaleDropsTier {itemIndex}");

                if (!ran) return new JsonResult(new { success = false, message = "服务器繁忙，指令未在 15 秒内执行，请稍后重试" });

                // 3.0.0.180-C293：分档批量改爆率后立刻落库
                SEnvir.QueueSaveSystem($"批量爆率(分档) {itemIndex}");

                return new JsonResult(new { success = true, message = doneMsg });
            }
            catch (System.Exception ex)
            {
                return new JsonResult(new { success = false, message = $"分档调整失败: {ex.Message}" });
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

    public class ItemViewModel
    {
        public int Index { get; set; }
        public string ItemName { get; set; } = "";
        public string ItemType { get; set; } = "";
        public string RequiredType { get; set; } = "";
        public int RequiredAmount { get; set; }
        public int Price { get; set; }
        public int StackSize { get; set; }
        public string Rarity { get; set; } = "";
        public string Effect { get; set; } = "";
        public double SellRatePct { get; set; }
        public bool CanSell { get; set; }
        public string SetName { get; set; } = "";
    }

    public class ItemDetailViewModel
    {
        public int Index { get; set; }
        public string ItemName { get; set; } = "";
        public int ItemType { get; set; }
        public int RequiredClass { get; set; }
        public int RequiredGender { get; set; }
        public int RequiredType { get; set; }
        public int RequiredAmount { get; set; }
        public int Shape { get; set; }
        public int Effect { get; set; }
        public int Image { get; set; }
        public int Durability { get; set; }
        public int Price { get; set; }
        public int Weight { get; set; }
        public int StackSize { get; set; }
        public int Rarity { get; set; }
        // 2.2.2 十项属性开关 + 出售比例 + 套装
        public bool CanRepair { get; set; }
        public bool CanSell { get; set; }
        public bool CanStore { get; set; }
        public bool CanTrade { get; set; }
        public bool CanDrop { get; set; }
        public bool CanDeathDrop { get; set; }
        public bool AllowMonsterDrop { get; set; }
        public bool CanAutoPot { get; set; }
        public double SellRatePct { get; set; }
        public int SetIndex { get; set; }
        public string SetName { get; set; } = "";
        public List<ItemStatViewModel> Stats { get; set; } = new();
    }

    public class ItemStatViewModel
    {
        public int StatType { get; set; }
        public string StatName { get; set; } = "";
        public int Amount { get; set; }
    }

    /// <summary>掉落配置行（物品页与怪物页共用）</summary>
    public class DropEntryViewModel
    {
        public int MonsterIndex { get; set; }
        public string MonsterName { get; set; } = "";
        public int MonsterLevel { get; set; }
        public bool IsBoss { get; set; }
        /// <summary>怪物档位：普通怪 / 精英怪（小BOSS） / 大BOSS</summary>
        public string Tier { get; set; } = "";
        public int ItemIndex { get; set; }
        public string ItemName { get; set; } = "";
        public string ItemType { get; set; } = "";
        public int ItemRarity { get; set; }
        /// <summary>爆率分母：1/Chance</summary>
        public int Chance { get; set; }
        public int Amount { get; set; }
        public int DropSet { get; set; }
        public bool PartOnly { get; set; }
        /// <summary>节日活动专属（只有活动怪才掉）</summary>
        public bool Easter { get; set; }
    }

    public class StatTypeInfo
    {
        public int Value { get; set; }
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
    }

    /// <summary>
    /// 用于接收前端提交的属性数据
    /// </summary>
    public class StatInput
    {
        public int StatType { get; set; }
        public int Amount { get; set; }
    }
}
