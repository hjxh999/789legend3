using Library;
using Library.SystemModels;

namespace Client
{
    /// <summary>
    /// 3.0.0.29 分左右装备：戒指/手镯名字带「(左)」只能进左槽、带「(右)」只能进右槽。
    /// 服务端 PlayerObject.CanWearItem 有同款判定，这里只负责提前拦下并给玩家看得懂的提示。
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

        public static bool IsPaired(ItemInfo info)
        {
            bool ringOrBracelet = info != null && (info.ItemType == ItemType.Ring || info.ItemType == ItemType.Bracelet);
            return ringOrBracelet && (IsLeft(info) || IsRight(info));
        }

        public static bool MatchesSlot(ItemInfo info, EquipmentSlot slot)
        {
            if (!IsPaired(info)) return true;

            if (IsLeft(info))
                return slot == EquipmentSlot.RingL || slot == EquipmentSlot.BraceletL;

            return slot == EquipmentSlot.RingR || slot == EquipmentSlot.BraceletR;
        }

        public static string MismatchText(ItemInfo info)
        {
            if (IsLeft(info)) return "这是左件，只能戴在左边那个槽";
            if (IsRight(info)) return "这是右件，只能戴在右边那个槽";
            return "左右不匹配";
        }
    }
}
