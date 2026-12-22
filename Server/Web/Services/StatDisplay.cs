using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using Library;

namespace Server.Web.Services
{
    /// <summary>
    /// 把枚举转成后台显示用的中文名。
    /// 属性名取自 Library 里 Stat 枚举自带的中文 Title，再按上下限/攻击/抗性细分。
    /// </summary>
    public static class StatDisplay
    {
        // 少数枚举没有写中文 Title（内部标记类属性），这里补一下，避免后台出现英文
        // 注意：必须放在 StatMap 之前，静态字段按文本顺序初始化
        private static readonly Dictionary<string, string> ManualNames = new()
        {
            ["WeaponElement"] = "武器元素（内部）",
            ["ItemIndex"] = "物品编号（内部）",
            ["ClearRing"] = "清除戒指（内部）",
            ["TeleportRing"] = "传送戒指（内部）",
            ["IgnoreStealth"] = "无视隐身（内部）",
            ["FootballArmourAction"] = "球衣特效（内部）",
        };

        private static readonly Dictionary<Stat, string> StatMap = BuildStats();
        private static readonly Dictionary<RequiredClass, string> ClassMap = BuildClasses();

        static Dictionary<Stat, string> BuildStats()
        {
            var map = new Dictionary<Stat, string>();

            foreach (Stat s in Enum.GetValues(typeof(Stat)))
            {
                var name = s.ToString();
                var field = typeof(Stat).GetField(name);
                var attr = field?.GetCustomAttribute<StatDescription>();
                string title = attr?.Title;

                if (string.IsNullOrWhiteSpace(title))
                {
                    map[s] = ManualNames.TryGetValue(name, out var manual) ? manual : name;
                    continue;
                }

                switch (attr.Mode)
                {
                    case StatType.Min: title += "下限"; break;
                    case StatType.Max: title += "上限"; break;
                    case StatType.AttackElement: title += "攻击"; break;
                    case StatType.ElementResistance: title += "抗性"; break;
                    case StatType.Percent: title += "（百分比）"; break;
                    default:
                        // 自然魔力/精神魔力这类上下限共用同一个 Title，按枚举名区分
                        if (name.StartsWith("Min")) title += "下限";
                        else if (name.StartsWith("Max")) title += "上限";
                        break;
                }

                // 还有重名（隐身/斗篷这种）就挂上枚举名，避免下拉里两条一模一样选错
                if (map.ContainsValue(title)) title = $"{title}（{name}）";

                map[s] = title;
            }

            return map;
        }

        static Dictionary<RequiredClass, string> BuildClasses()
        {
            var map = new Dictionary<RequiredClass, string>();

            foreach (RequiredClass c in Enum.GetValues(typeof(RequiredClass)))
            {
                var field = typeof(RequiredClass).GetField(c.ToString());
                var desc = field?.GetCustomAttribute<DescriptionAttribute>()?.Description;
                map[c] = string.IsNullOrWhiteSpace(desc) ? c.ToString() : desc;
            }

            return map;
        }

        public static string StatName(Stat s) => StatMap.TryGetValue(s, out var n) ? n : s.ToString();

        public static string ClassName(RequiredClass c) => ClassMap.TryGetValue(c, out var n) ? n : c.ToString();
    }
}
