using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;
using Zircon.Server.Models;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Web.Pages
{
    /// <summary>
    /// 商城管理：直接增删改 StoreInfo（游戏内商城/商店卖的商品），
    /// 运行时 PlayerObject.MarketPlaceStoreBuy 读取的正是这些记录。
    /// </summary>
    [Authorize]
    public class ShopModel : PageModel
    {
        public List<StoreRow> Stores { get; set; } = new();
        public List<ItemRow> ItemMatches { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? ItemSearch { get; set; }

        public string? Message { get; set; }

        public class StoreRow
        {
            public int Index { get; set; }
            public int ItemIndex { get; set; }
            public string ItemName { get; set; } = "";
            public int Price { get; set; }
            public int HuntGoldPrice { get; set; }
            public string Filter { get; set; } = "";
            public bool Available { get; set; }
            public int Duration { get; set; }
        }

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
            LoadStores();
            LoadItemMatches();
        }

        private void LoadStores()
        {
            Stores.Clear();

            if (SEnvir.StoreInfoList?.Binding == null) return;

            var query = SEnvir.StoreInfoList.Binding.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(Keyword))
            {
                string kw = Keyword.Trim();
                query = query.Where(s =>
                    (s.Item != null && (s.Item.ItemName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)) ||
                    (s.Filter?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    s.Index.ToString().Contains(kw) ||
                    (s.Item != null && s.Item.Index.ToString().Contains(kw)));
            }

            Stores = query
                .OrderBy(s => s.Filter)
                .ThenBy(s => s.Index)
                .Select(s => new StoreRow
                {
                    Index = s.Index,
                    ItemIndex = s.Item?.Index ?? 0,
                    ItemName = s.Item?.ItemName ?? "（未关联物品）",
                    Price = s.Price,
                    HuntGoldPrice = s.HuntGoldPrice,
                    Filter = s.Filter ?? "",
                    Available = s.Available,
                    Duration = s.Duration,
                })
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
                .Select(i => new ItemRow { Index = i.Index, ItemName = i.ItemName ?? "" })
                .ToList();
        }

        private ItemInfo? FindItem(int itemIndex)
        {
            if (itemIndex <= 0 || SEnvir.ItemInfoList?.Binding == null) return null;
            return SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == itemIndex);
        }

        private StoreInfo? FindStore(int storeIndex)
        {
            if (SEnvir.StoreInfoList?.Binding == null) return null;
            return SEnvir.StoreInfoList.Binding.FirstOrDefault(s => s.Index == storeIndex);
        }

        public IActionResult OnPostCreate(int itemIndex, int price, int huntGoldPrice, string? filter, bool available, int duration)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadStores();
                return Page();
            }

            try
            {
                var item = FindItem(itemIndex);
                if (item == null)
                {
                    Message = $"物品ID {itemIndex} 不存在，请先用“查物品ID”确认";
                    LoadStores();
                    return Page();
                }

                // 3.0.0.147：CreateNewObject 回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var store = SEnvir.StoreInfoList?.CreateNewObject();
                    if (store == null)
                    {
                        doneMsg = "创建商城记录失败";
                        return;
                    }

                    store.Item = item;
                    store.Price = price < 0 ? 0 : price;
                    store.HuntGoldPrice = huntGoldPrice < 0 ? 0 : huntGoldPrice;
                    store.Filter = filter ?? "";
                    store.Available = available;
                    store.Duration = duration < 0 ? 0 : duration;

                    doneMsg = $"已添加商品：{item.ItemName}（记录ID {store.Index}）。改完后点右上角“保存并生效”才会写入数据库。";
                }, 8000, $"Shop.Create {item?.ItemName}");

                Message = ran ? (doneMsg ?? "操作已完成") : "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
            }
            catch (Exception ex)
            {
                Message = $"添加失败: {ex.Message}";
            }

            LoadStores();
            return Page();
        }

        public IActionResult OnPostUpdate(int storeIndex, int itemIndex, int price, int huntGoldPrice, string? filter, bool available, int duration)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadStores();
                return Page();
            }

            try
            {
                var store = FindStore(storeIndex);
                if (store == null)
                {
                    Message = $"商城记录 {storeIndex} 不存在";
                    LoadStores();
                    return Page();
                }

                var item = FindItem(itemIndex);
                if (item == null)
                {
                    Message = $"物品ID {itemIndex} 不存在";
                    LoadStores();
                    return Page();
                }

                store.Item = item;
                store.Price = price < 0 ? 0 : price;
                store.HuntGoldPrice = huntGoldPrice < 0 ? 0 : huntGoldPrice;
                store.Filter = filter ?? "";
                store.Available = available;
                store.Duration = duration < 0 ? 0 : duration;

                Message = $"已修改商品：{item.ItemName}（记录ID {storeIndex}）。改完后点右上角“保存并生效”。";
            }
            catch (Exception ex)
            {
                Message = $"修改失败: {ex.Message}";
            }

            LoadStores();
            return Page();
        }

        public IActionResult OnPostToggle(int storeIndex)
        {
            if (!HasPermission(AccountIdentity.Admin))
            {
                Message = "权限不足，需要 Admin 权限";
                LoadStores();
                return Page();
            }

            try
            {
                var store = FindStore(storeIndex);
                if (store == null)
                {
                    Message = $"商城记录 {storeIndex} 不存在";
                }
                else
                {
                    store.Available = !store.Available;
                    Message = $"{store.Item?.ItemName} 已{(store.Available ? "上架" : "下架")}，记得点“保存并生效”。";
                }
            }
            catch (Exception ex)
            {
                Message = $"操作失败: {ex.Message}";
            }

            LoadStores();
            return Page();
        }

        public IActionResult OnPostDelete(int storeIndex)
        {
            if (!HasPermission(AccountIdentity.SuperAdmin))
            {
                Message = "权限不足，删除需要 SuperAdmin 权限";
                LoadStores();
                return Page();
            }

            try
            {
                // 3.0.0.147：Delete 回主线程
                string doneMsg = null;
                bool ran = SEnvir.RunOnMainThread(() =>
                {
                    var store = FindStore(storeIndex);
                    if (store == null)
                    {
                        doneMsg = $"商城记录 {storeIndex} 不存在";
                        return;
                    }

                    string name = store.Item?.ItemName ?? "（未关联物品）";
                    store.Delete();
                    doneMsg = $"已删除商城记录：{name}（ID {storeIndex}），记得点“保存并生效”。";
                }, 8000, $"Shop.Delete {storeIndex}");

                Message = ran ? (doneMsg ?? "操作已完成") : "操作失败：服务器繁忙，指令未在 8 秒内执行（已入队，可能会稍后执行）";
            }
            catch (Exception ex)
            {
                Message = $"删除失败: {ex.Message}";
            }

            LoadStores();
            return Page();
        }
    }
}

