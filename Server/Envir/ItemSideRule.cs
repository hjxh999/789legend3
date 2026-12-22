using Library;
using Library.SystemModels;

namespace Server.Envir
{
    /// <summary>
    /// 3.0.0.29 分左右装备规则：戒指/手镯里名字带「(左)」的只能进左槽、带「(右)」的只能进右槽。
    /// 只对 Ring / Bracelet 生效，其余物品类型一律放行（保持原 CorrectSlot 行为）。
    /// </summary>
    public static class ItemSideRule
    {
        public static bool IsLeft(ItemInfo info)
        {
            string name = info?.ItemName;
            return !string.IsNullOrEmpty(name) && (name.Contains("(左)") || name.Contains("（左）"));
        }

        public static bool IsRight(ItemInfo info)
        {
            string name = info?.ItemName;
            return !string.IsNullOrEmpty(name) && (name.Contains("(右)") || name.Contains("（右）"));
        }

        /// <summary>该物品是否区分左右（只对戒指、手镯有意义）</summary>
        public static bool IsPaired(ItemInfo info)
        {
            bool ringOrBracelet = info != null && (info.ItemType == ItemType.Ring || info.ItemType == ItemType.Bracelet);
            return ringOrBracelet && (IsLeft(info) || IsRight(info));
        }

        /// <summary>左右侧与目标槽位是否匹配；不分左右的物品一律返回 true</summary>
        public static bool MatchesSlot(ItemInfo info, EquipmentSlot slot)
        {
            if (!IsPaired(info)) return true;

            if (IsLeft(info))
                return slot == EquipmentSlot.RingL || slot == EquipmentSlot.BraceletL;

            return slot == EquipmentSlot.RingR || slot == EquipmentSlot.BraceletR;
        }

        /// <summary>不匹配时的说明文字</summary>
        public static string MismatchText(ItemInfo info)
        {
            if (IsLeft(info)) return "这是左件，只能戴在左边那个槽";
            if (IsRight(info)) return "这是右件，只能戴在右边那个槽";
            return "左右不匹配";
        }
    }
}
