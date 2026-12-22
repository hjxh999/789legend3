using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;
using Library.SystemModels;
using Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// 套装管理：直接操作数据库里的 SetInfo / SetInfoStat，并给物品挂/摘套装（ItemInfo.Set）。
    /// 运行时 PlayerObject 会按角色身上同套装的件数与 SetStats 结算属性。
    /// </summary>
    [Authorize]
    public class SetsModel : PageModel
    {
        public List<SetInfo> Sets { get; set; } = new();
        public List<ItemRow> ItemMatches { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? ItemSearch { get; set; }

        [BindProperty(SupportsGet = true)]
        public int CurrentPage { get; set; } = 1;

        /// <summary>要默认展开的套装 ID（加属性/改属性后回跳时带上，保证页面停在原套装上而不是回到列表顶部）</summary>
        [BindProperty(SupportsGet = true)]
        public int Open { get; set; }

        public int PageSize { get; set; } = 20;
        public int TotalCount { get; set; }
        public int TotalPages => TotalCount <= 0 ? 1 : (TotalCount + PageSize - 1) / PageSize;

        public string? Message { get; set; }

        public List<Stat> Stats => Enum.GetValues(typeof(Stat)).Cast<Stat>().ToList();

        // 属性中文名：取 Library 里 Stat 自带的中文 Title（物防下限/火焰抗性 这种），不再显示英文枚举名
        public static string StatName(Stat s) => Server.Web.Services.StatDisplay.StatName(s);
        public static string ClassName(RequiredClass c) => Server.Web.Services.StatDisplay.ClassName(c);

        // Stat 枚举有上百项，逐行渲染 select 会把页面撑到几十 MB，这里只输出一份 JSON 给前端复用
        public string StatsJson { get; } = System.Text.Json.JsonSerializer.Serialize(
            Enum.GetValues(typeof(Stat)).Cast<Stat>().Select(s => new { v = (int)s, t = Server.Web.Services.StatDisplay.StatName(s) }));

        public List<RequiredClass> Classes => Enum.GetValues(typeof(RequiredClass)).Cast<RequiredClass>().ToList();

        public class ItemRow
        {
            public int Index { get; set; }
            public string ItemName { get; set; } = "";
        }

        private bool HasPermission(AccountIdentity required)
        {
            var permissionClaim = User.FindFirst("Permission")?.Value;
            if (string.IsNullOrEmpty(permissionClaim)) return false;

            if (int.TryParse(permissionClaim, out int permValue))
                return permValue >= (int)required;

            return false;
        }

        public void OnGet()
        {
            LoadSets();
            LoadItemMatches();
            if (string.IsNullOrEmpty(Message)) Message = TempData["SetsMessage"] as string;
        }

        private void LoadSets()
        {
            Sets.Clear();

            if (SEnvir.SetInfoList?.Binding == null) return;

            var query = SEnvir.SetInfoList.Binding.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(Keyword))
            {
                string kw = Keyword.Trim();
                query = query.Where(s =>
                    (s.SetName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    s.Index.ToString().Contains(kw));
            }

            TotalCount = query.Count();

            Sets = query
                .OrderBy(s => s.Index)
                .Skip((Math.Max(1, CurrentPage) - 1) * PageSize)
                .Take(PageSize)
                .ToList();
        }

        private void LoadItemMatches()
        {
            ItemMatches.Clear();

            if (string.IsNullOrWhiteSpace(ItemSearch)) return;
            if (SEnvir.ItemInfoList?.Binding == null) return;

            string kw = ItemSearch.Trim();

            ItemMatches = SEnvir.ItemInfoList.Binding
                .Where(i => (i.ItemName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) || i.Index.ToString() == kw)
                .OrderBy(i => i.Index)
                .Take(60)
                .Select(i => new ItemRow { Index = i.Index, ItemName = i.ItemName ?? "", })
                .ToList();
        }

        private SetInfo? FindSet(int setIndex)
        {
            if (SEnvir.SetInfoList?.Binding == null) return null;
            return SEnvir.SetInfoList.Binding.FirstOrDefault(s => s.Index == setIndex);
        }

        private ItemInfo? FindItem(int itemIndex)
        {
            if (itemIndex <= 0 || SEnvir.ItemInfoList?.Binding == null) return null;
            return SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == itemIndex);
        }

        public List<ItemInfo> GetSetItems(SetInfo set)
        {
            if (SEnvir.ItemInfoList?.Binding == null) return new List<ItemInfo>();
            return SEnvir.ItemInfoList.Binding.Where(i => i.Set == set).OrderBy(i => i.Index).ToList();
        }

        /// <summary>把套装里所有属性行的职业取并集，页面上显示成“战士、法师”。</summary>
        public string SetClassText(SetInfo set)
        {
            int mask = 0;
            foreach (var st in set.SetStats) mask |= (int)st.Class;

            var parts = new List<string>();
            if ((mask & (int)RequiredClass.Warrior) == (int)RequiredClass.Warrior) parts.Add("战士");
            if ((mask & (int)RequiredClass.Wizard) == (int)RequiredClass.Wizard) parts.Add("法师");
            if ((mask & (int)RequiredClass.Taoist) == (int)RequiredClass.Taoist) parts.Add("道士");
            if ((mask & (int)RequiredClass.Assassin) == (int)RequiredClass.Assassin) parts.Add("刺客");

            if (parts.Count == 0) return "无职业生效（请勾选）";
            if (parts.Count == 4) return "全职业";
            return string.Join("、", parts);
        }

        /// <summary>某个职业是否对这套装的全部属性都生效。</summary>
        public bool SetHasClass(SetInfo set, RequiredClass cls)
        {
            if (set.SetStats.Count == 0) return false;

            int bit = (int)cls;
            foreach (var st in set.SetStats)
                if (((int)st.Class & bit) != bit) return false;

            return true;
        }

        /// <summary>一键把本套装全部属性行的职业改成勾选的职业组合。</summary>
        public IActionResult OnPostApplyClass(int setIndex, int[] classes)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var set = FindSet(setIndex);
                if (set == null)
                {
                    Message = $"套装 {setIndex} 不存在";
                    LoadSets();
                    return Page();
                }

                int mask = 0;
                foreach (int c in classes ?? Array.Empty<int>()) mask |= c;

                if (mask == 0)
                {
                    Message = "至少要勾选一个职业，否则没人能触发套装属性";
                    LoadSets();
                    return Page();
                }

                if (set.SetStats.Count == 0)
                {
                    Message = $"套装“{set.SetName}”还没有属性，先加属性再设职业";
                    LoadSets();
                    return Page();
                }

                var cls = (RequiredClass)mask;
                int count = 0;
                foreach (var st in set.SetStats)
                {
                    st.Class = cls;
                    count++;
                }

                Message = $"已把套装“{set.SetName}”的 {count} 条属性职业改为：{ClassName(cls)}。点“保存并生效”写库。";
            }
            catch (Exception ex)
            {
                Message = $"设置套装职业失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostCreateSet(string? setName)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(setName))
                {
                    Message = "套装名称不能为空";
                    LoadSets();
                    return Page();
                }

                // 3.0.0.147：CreateNewObject 回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var set = SEnvir.SetInfoList?.CreateNewObject();
                    if (set == null)
                    {
                        doneMsg = "创建套装失败";
                        return;
                    }

                    set.SetName = setName.Trim();
                    doneMsg = $"已创建套装“{set.SetName}”（ID {set.Index}）。接着加属性、把物品挂进来，最后点“保存并生效”。";
                }, 8000, "Sets.CreateSet");

                if (!ran)
                {
                    Message = "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
                    LoadSets();
                    return Page();
                }

                Message = doneMsg ?? "操作已完成";
            }
            catch (Exception ex)
            {
                Message = $"创建套装失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostUpdateSet(int setIndex, string? setName)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var set = FindSet(setIndex);
                if (set == null)
                {
                    Message = $"套装 {setIndex} 不存在";
                }
                else if (!string.IsNullOrWhiteSpace(setName))
                {
                    set.SetName = setName.Trim();
                    Message = $"套装 {setIndex} 已改名为“{set.SetName}”。";
                }
            }
            catch (Exception ex)
            {
                Message = $"修改套装失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostDeleteSet(int setIndex)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，删除套装需要 SuperAdmin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                // 3.0.0.147：删套装连带摘物品、删属性，全部回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var set = FindSet(setIndex);
                    if (set == null)
                    {
                        doneMsg = $"套装 {setIndex} 不存在";
                        return;
                    }

                    string name = set.SetName ?? "(无名)";

                    // 先摘掉挂在套装上的物品
                    foreach (var item in GetSetItems(set)) item.Set = null;

                    // 再删属性
                    foreach (var st in set.SetStats.ToList()) st.Delete();

                    set.Delete();

                    doneMsg = $"已删除套装“{name}”（物品已自动摘除），记得点“保存并生效”。";
                }, 8000, $"Sets.DeleteSet {setIndex}");

                Message = ran ? (doneMsg ?? "操作已完成") : "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
            }
            catch (Exception ex)
            {
                Message = $"删除套装失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostAddStat(int setIndex, int stat, int amount, int reqClass, int level)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var set = FindSet(setIndex);
                if (set == null)
                {
                    Message = $"套装 {setIndex} 不存在";
                    LoadSets();
                    return Page();
                }

                // 3.0.0.147：CreateNewObject 回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var st = SEnvir.SetInfoStatList?.CreateNewObject();
                    if (st == null)
                    {
                        doneMsg = "创建套装属性失败";
                        return;
                    }

                    st.Set = set;
                    st.Stat = (Stat)stat;
                    st.Amount = amount;
                    st.Class = (RequiredClass)reqClass;
                    st.Level = level;

                    doneMsg = $"已给套装“{set.SetName}”加属性：{st.Stat} +{st.Amount}。";
                }, 8000, $"Sets.AddStat {setIndex}");

                Message = ran ? (doneMsg ?? "操作已完成") : "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
            }
            catch (Exception ex)
            {
                Message = $"加套装属性失败: {ex.Message}";
            }

            // 回跳到同一个套装的展开面板（用户要求：加属性后不要跳回套装列表首页，全部加完点“保存并生效”才回列表）
            TempData["SetsMessage"] = Message;
            return RedirectToPage("/Sets", new { Open = setIndex, Keyword = Keyword, ItemSearch = ItemSearch, CurrentPage = CurrentPage });
        }

        public IActionResult OnPostUpdateStat(int statIndex, int setIndex, int stat, int amount, int reqClass, int level)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var st = SEnvir.SetInfoStatList?.Binding?.FirstOrDefault(s => s.Index == statIndex);
                var set = FindSet(setIndex);

                if (st == null || set == null)
                {
                    Message = "套装属性或所属套装不存在";
                    LoadSets();
                    return Page();
                }

                st.Set = set;
                st.Stat = (Stat)stat;
                st.Amount = amount;
                st.Class = (RequiredClass)reqClass;
                st.Level = level;

                Message = $"套装属性 {statIndex} 已更新。";
            }
            catch (Exception ex)
            {
                Message = $"修改套装属性失败: {ex.Message}";
            }

            TempData["SetsMessage"] = Message;
            return RedirectToPage("/Sets", new { Open = setIndex, Keyword = Keyword, ItemSearch = ItemSearch, CurrentPage = CurrentPage });
        }

        public IActionResult OnPostDeleteStat(int statIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                // 3.0.0.147：Delete 回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var st = SEnvir.SetInfoStatList?.Binding?.FirstOrDefault(s => s.Index == statIndex);
                    if (st == null)
                    {
                        doneMsg = $"套装属性 {statIndex} 不存在";
                        return;
                    }

                    st.Delete();
                    doneMsg = $"已删除套装属性 {statIndex}。";
                }, 8000, $"Sets.DeleteStat {statIndex}");

                Message = ran ? (doneMsg ?? "操作已完成") : "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
            }
            catch (Exception ex)
            {
                Message = $"删除套装属性失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostAddItem(int setIndex, int itemIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var set = FindSet(setIndex);
                var item = FindItem(itemIndex);

                if (set == null)
                {
                    Message = $"套装 {setIndex} 不存在";
                    LoadSets();
                    return Page();
                }

                if (item == null)
                {
                    Message = $"物品ID {itemIndex} 不存在，请先在“查物品ID”里确认";
                    LoadSets();
                    return Page();
                }

                item.Set = set;
                Message = $"已把“{item.ItemName}”挂进套装“{set.SetName}”。";
            }
            catch (Exception ex)
            {
                Message = $"加入套装失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }

        public IActionResult OnPostRemoveItem(int itemIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadSets();
                return Page();
            }

            try
            {
                var item = FindItem(itemIndex);
                if (item == null)
                {
                    Message = $"物品ID {itemIndex} 不存在";
                }
                else
                {
                    string name = item.ItemName ?? "";
                    item.Set = null;
                    Message = $"已把“{name}”从套装里摘除。";
                }
            }
            catch (Exception ex)
            {
                Message = $"移出套装失败: {ex.Message}";
            }

            LoadSets();
            return Page();
        }
    }
}
