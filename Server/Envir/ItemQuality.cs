using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Library;
using Library.SystemModels;
using Server.DBModels;

namespace Server.Envir
{
    /// <summary>
    /// 极品词条的分组类型（决定“这条概率命中后往装备上加点什么”）。
    /// 分组本身固定在代码里，后台能改的是：每组的概率、数值、两级追加概率/追加值、启用开关，以及规则行的增删。
    /// </summary>
    public enum QualityGroup
    {
        /// <summary>单个属性：加 Stat 指定的那一个属性</summary>
        Single = 0,
        /// <summary>魔法属性自动判断：装备本身没有任何 MC/SC 时 MC、SC 各加一次；有 MC 只加 MC；有 SC 只加 SC（沿用原版逻辑）</summary>
        MagicAuto = 1,
        /// <summary>随机一种元素攻击（火/冰/雷/风/神圣/暗黑/幻影）</summary>
        ElementAttack = 2,
        /// <summary>随机一种元素抗性，正值</summary>
        ElementResistance = 3,
        /// <summary>随机一种元素抗性，负值（数值按正数填，实际扣）</summary>
        ElementResistanceNegative = 4,
        /// <summary>魔法百分比双加：MCPercent 与 SCPercent 各加一次（盾牌专用）</summary>
        MagicPercent = 5
    }

    /// <summary>一条极品词条规则</summary>
    public class QualityRule
    {
        /// <summary>适用装备类型（ItemType 枚举名：Weapon/Shield/Armour/Helmet/Necklace/Bracelet/Ring/Shoes）</summary>
        public string ItemType { get; set; } = "Weapon";

        /// <summary>分组（QualityGroup 的整数值）</summary>
        public int Group { get; set; }

        /// <summary>Group=Single 时生效：属性名（Stat 枚举名，如 MaxDC / MaxAC / Accuracy）</summary>
        public string Stat { get; set; } = "";

        /// <summary>出现概率 1/Chance，0 或负数=关闭这条</summary>
        public int Chance { get; set; }

        /// <summary>命中后基础数值</summary>
        public int Value { get; set; } = 1;

        /// <summary>第一级追加：1/Bonus1Chance 再加 Bonus1Value</summary>
        public int Bonus1Chance { get; set; }
        public int Bonus1Value { get; set; }

        /// <summary>第二级追加：1/Bonus2Chance 再加 Bonus2Value</summary>
        public int Bonus2Chance { get; set; }
        public int Bonus2Value { get; set; }

        /// <summary>是否启用</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>整份极品规则配置（落到 datas/QualityRules.json）</summary>
    public class ItemQualityConfig
    {
        /// <summary>极品总概率：1/ChanceDenominator 的装备会带极品词条（原版 15）</summary>
        public int ChanceDenominator { get; set; } = 15;

        /// <summary>非普通品质（蓝/紫等）的几率倍数：分母乘这个数，越大越稀有（原版 2）</summary>
        public int RarityMultiplier { get; set; } = 2;

        public List<QualityRule> Rules { get; set; } = new();

        public ItemQualityConfig Clone()
        {
            return new ItemQualityConfig
            {
                ChanceDenominator = ChanceDenominator,
                RarityMultiplier = RarityMultiplier,
                Rules = Rules.Select(r => new QualityRule
                {
                    ItemType = r.ItemType,
                    Group = r.Group,
                    Stat = r.Stat,
                    Chance = r.Chance,
                    Value = r.Value,
                    Bonus1Chance = r.Bonus1Chance,
                    Bonus1Value = r.Bonus1Value,
                    Bonus2Chance = r.Bonus2Chance,
                    Bonus2Value = r.Bonus2Value,
                    Enabled = r.Enabled
                }).ToList()
            };
        }
    }

    /// <summary>
    /// 极品随机属性的运行时入口：
    /// 1) 掉落/生成装备时由 SEnvir.CreateDropItem 调用 Apply 按规则加词条；
    /// 2) 规则来自 datas/QualityRules.json，后台“极品属性”页保存后立即 Reload，无需重启。
    /// </summary>
    public static class ItemQuality
    {
        private static readonly object Sync = new object();
        private static ItemQualityConfig? _config;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public static string FilePath => Path.Combine(Directory.GetCurrentDirectory(), "datas", "QualityRules.json");

        /// <summary>当前规则（首次访问时自动从文件加载，文件不存在则按原版数值生成一份）</summary>
        public static ItemQualityConfig Current
        {
            get
            {
                lock (Sync)
                {
                    if (_config == null) _config = LoadOrCreate();
                    return _config;
                }
            }
        }

        private static ItemQualityConfig LoadOrCreate()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    var cfg = JsonSerializer.Deserialize<ItemQualityConfig>(json, JsonOptions);
                    if (cfg != null)
                    {
                        if (cfg.ChanceDenominator <= 0) cfg.ChanceDenominator = 15;
                        if (cfg.RarityMultiplier <= 0) cfg.RarityMultiplier = 2;
                        cfg.Rules ??= new List<QualityRule>();
                        return cfg;
                    }
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[极品] 读取 {FilePath} 失败，改用默认规则：{ex.Message}");
            }

            var def = CreateDefault();
            try
            {
                WriteFile(def);
                SEnvir.Log($"[极品] 已生成默认规则文件：{FilePath}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[极品] 写默认规则文件失败：{ex.Message}");
            }
            return def;
        }

        /// <summary>保存规则到文件（旧文件按时间命名备份），并立即生效</summary>
        public static string Save(ItemQualityConfig cfg)
        {
            lock (Sync)
            {
                string? backup = null;

                try
                {
                    if (File.Exists(FilePath))
                    {
                        string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                        backup = Path.Combine(Path.GetDirectoryName(FilePath)!, $"QualityRules {stamp}.json.bak");
                        int idx = 1;
                        while (File.Exists(backup))
                        {
                            backup = Path.Combine(Path.GetDirectoryName(FilePath)!, $"QualityRules {stamp} ({idx}).json.bak");
                            idx++;
                        }
                        File.Copy(FilePath, backup);
                    }
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[极品] 备份旧规则失败：{ex.Message}");
                    backup = null;
                }

                WriteFile(cfg);
                _config = cfg;
                SEnvir.Log($"[极品] 规则已保存并生效{(backup == null ? "" : "，旧文件备份：" + Path.GetFileName(backup))}");
                return backup ?? "";
            }
        }

        private static void WriteFile(ItemQualityConfig cfg)
        {
            string dir = Path.GetDirectoryName(FilePath)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(cfg, JsonOptions));
        }

        public static void Reload()
        {
            lock (Sync)
            {
                _config = LoadOrCreate();
            }
        }

        /// <summary>某些调用点显式传入概率（例如新手装备 1/2），这里判断是否需要走极品词条</summary>
        /// <param name="customChance">-1=用后台总概率；0=不出极品；&gt;0=用这个分母</param>
        public static bool ShouldUpgrade(ItemInfo info, int customChance, out int denominator)
        {
            denominator = customChance;

            try
            {
                if (denominator == 0) return false;

                if (denominator < 0)
                {
                    denominator = Current.ChanceDenominator;
                    if (denominator <= 0) return false;
                }

                if (info.Rarity != Rarity.Common)
                {
                    int mult = Current.RarityMultiplier <= 0 ? 2 : Current.RarityMultiplier;
                    long scaled = (long)denominator * mult;
                    denominator = scaled > int.MaxValue ? int.MaxValue : (int)scaled;
                }

                return SEnvir.Random.Next(denominator) == 0;
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[极品] 极品概率判定出错，本次按“不出极品”处理：{ex.Message}");
                return false;
            }
        }

        /// <summary>按当前规则给一件装备加极品词条</summary>
        public static void Apply(UserItem item)
        {
            if (item?.Info == null) return;

            try
            {
                var cfg = Current;
                string type = item.Info.ItemType.ToString();

                foreach (var rule in cfg.Rules)
                {
                    if (rule == null || !rule.Enabled) continue;
                    if (rule.Chance <= 0) continue;
                    if (!string.Equals(rule.ItemType, type, StringComparison.OrdinalIgnoreCase)) continue;

                    if (SEnvir.Random.Next(rule.Chance) != 0) continue;

                    int value = rule.Value;

                    if (rule.Bonus1Chance > 0 && SEnvir.Random.Next(rule.Bonus1Chance) == 0)
                        value += rule.Bonus1Value;

                    if (rule.Bonus2Chance > 0 && SEnvir.Random.Next(rule.Bonus2Chance) == 0)
                        value += rule.Bonus2Value;

                    ApplyOne(item, rule, value);
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[极品] 给 {item.Info.ItemName} 加极品词条出错：{ex.Message}");
            }
        }

        private static readonly Stat[] AttackElements =
        {
            Stat.FireAttack, Stat.IceAttack, Stat.LightningAttack, Stat.WindAttack,
            Stat.HolyAttack, Stat.DarkAttack, Stat.PhantomAttack
        };

        private static readonly Stat[] ResistanceElements =
        {
            Stat.FireResistance, Stat.IceResistance, Stat.LightningResistance, Stat.WindResistance,
            Stat.HolyResistance, Stat.DarkResistance, Stat.PhantomResistance, Stat.PhysicalResistance
        };

        private static void ApplyOne(UserItem item, QualityRule rule, int value)
        {
            if (value == 0) return;

            switch ((QualityGroup)rule.Group)
            {
                case QualityGroup.Single:
                    if (!Enum.TryParse(rule.Stat, true, out Stat stat)) return;
                    item.AddStat(stat, value, StatSource.Added);
                    break;

                case QualityGroup.MagicAuto:
                {
                    bool noMagic =
                        item.Info.Stats[Stat.MinMC] == 0 && item.Info.Stats[Stat.MaxMC] == 0 &&
                        item.Info.Stats[Stat.MinSC] == 0 && item.Info.Stats[Stat.MaxSC] == 0;

                    if (noMagic)
                    {
                        item.AddStat(Stat.MaxMC, value, StatSource.Added);
                        item.AddStat(Stat.MaxSC, value, StatSource.Added);
                    }

                    if (item.Info.Stats[Stat.MinMC] > 0 || item.Info.Stats[Stat.MaxMC] > 0)
                        item.AddStat(Stat.MaxMC, value, StatSource.Added);

                    if (item.Info.Stats[Stat.MinSC] > 0 || item.Info.Stats[Stat.MaxSC] > 0)
                        item.AddStat(Stat.MaxSC, value, StatSource.Added);

                    break;
                }

                case QualityGroup.MagicPercent:
                    item.AddStat(Stat.MCPercent, value, StatSource.Added);
                    item.AddStat(Stat.SCPercent, value, StatSource.Added);
                    break;

                case QualityGroup.ElementAttack:
                    item.AddStat(AttackElements[SEnvir.Random.Next(AttackElements.Length)], value, StatSource.Added);
                    break;

                case QualityGroup.ElementResistance:
                    item.AddStat(ResistanceElements[SEnvir.Random.Next(ResistanceElements.Length)], value, StatSource.Added);
                    break;

                case QualityGroup.ElementResistanceNegative:
                    item.AddStat(ResistanceElements[SEnvir.Random.Next(ResistanceElements.Length)], -Math.Abs(value), StatSource.Added);
                    break;
            }
        }

        /// <summary>按原版硬编码数值生成一份默认规则（未改动的服行为与以前一致）</summary>
        public static ItemQualityConfig CreateDefault()
        {
            var cfg = new ItemQualityConfig
            {
                ChanceDenominator = 15,
                RarityMultiplier = 2
            };

            void Add(string type, QualityGroup group, string stat, int chance, int value,
                int b1c = 0, int b1v = 0, int b2c = 0, int b2v = 0)
            {
                cfg.Rules.Add(new QualityRule
                {
                    ItemType = type,
                    Group = (int)group,
                    Stat = stat ?? "",
                    Chance = chance,
                    Value = value,
                    Bonus1Chance = b1c,
                    Bonus1Value = b1v,
                    Bonus2Chance = b2c,
                    Bonus2Value = b2v,
                    Enabled = true
                });
            }

            // 武器
            Add("Weapon", QualityGroup.Single, "MaxDC", 5, 1, 50, 1, 250, 1);
            Add("Weapon", QualityGroup.MagicAuto, "", 5, 1, 50, 1, 250, 1);
            Add("Weapon", QualityGroup.Single, "Accuracy", 5, 1, 250, 1, 1250, 1);
            Add("Weapon", QualityGroup.ElementAttack, "", 3, 1, 5, 1, 25, 1);

            // 盾牌
            Add("Shield", QualityGroup.Single, "DCPercent", 10, 1, 50, 1, 250, 1);
            Add("Shield", QualityGroup.MagicPercent, "", 10, 1, 50, 1, 250, 1);
            Add("Shield", QualityGroup.Single, "BlockChance", 10, 1, 50, 1, 250, 1);
            Add("Shield", QualityGroup.Single, "EvasionChance", 10, 1, 50, 1, 250, 1);
            Add("Shield", QualityGroup.Single, "PoisonResistance", 10, 1, 50, 1, 250, 1);
            Add("Shield", QualityGroup.ElementResistance, "", 10, 2);
            Add("Shield", QualityGroup.ElementResistanceNegative, "", 20, 2);
            Add("Shield", QualityGroup.ElementResistance, "", 450, 2);
            Add("Shield", QualityGroup.ElementResistanceNegative, "", 900, 2);

            // 衣服
            Add("Armour", QualityGroup.Single, "MaxAC", 2, 1, 15, 1, 150, 1);
            Add("Armour", QualityGroup.Single, "MaxMR", 2, 1, 15, 1, 150, 1);
            Add("Armour", QualityGroup.ElementResistance, "", 10, 2);
            Add("Armour", QualityGroup.ElementResistanceNegative, "", 20, 2);
            Add("Armour", QualityGroup.ElementResistance, "", 450, 2);
            Add("Armour", QualityGroup.ElementResistanceNegative, "", 900, 2);

            // 头盔
            Add("Helmet", QualityGroup.Single, "MaxAC", 5, 1, 25, 1, 250, 1);
            Add("Helmet", QualityGroup.Single, "MaxMR", 5, 1, 25, 1, 250, 1);
            Add("Helmet", QualityGroup.ElementResistance, "", 10, 1);
            Add("Helmet", QualityGroup.ElementResistanceNegative, "", 20, 1);
            Add("Helmet", QualityGroup.ElementResistance, "", 450, 1);
            Add("Helmet", QualityGroup.ElementResistanceNegative, "", 900, 1);

            // 项链
            Add("Necklace", QualityGroup.Single, "MaxDC", 5, 1, 25, 1, 250, 1);
            Add("Necklace", QualityGroup.MagicAuto, "", 5, 1, 25, 1, 250, 1);
            Add("Necklace", QualityGroup.Single, "Accuracy", 5, 1, 25, 1, 250, 1);
            Add("Necklace", QualityGroup.Single, "Agility", 5, 1, 25, 1, 250, 1);
            Add("Necklace", QualityGroup.ElementAttack, "", 3, 1, 5, 1, 25, 1);

            // 手镯
            Add("Bracelet", QualityGroup.Single, "MaxAC", 5, 1, 15, 1, 150, 1);
            Add("Bracelet", QualityGroup.Single, "MaxMR", 5, 1, 15, 1, 150, 1);
            Add("Bracelet", QualityGroup.Single, "MaxDC", 5, 1, 25, 1, 250, 1);
            Add("Bracelet", QualityGroup.MagicAuto, "", 5, 1, 25, 1, 250, 1);
            Add("Bracelet", QualityGroup.Single, "Accuracy", 5, 1, 25, 1, 250, 1);
            Add("Bracelet", QualityGroup.Single, "Agility", 5, 1, 25, 1, 250, 1);
            Add("Bracelet", QualityGroup.ElementResistance, "", 10, 1);
            Add("Bracelet", QualityGroup.ElementResistanceNegative, "", 20, 1);
            Add("Bracelet", QualityGroup.ElementResistance, "", 300, 1);
            Add("Bracelet", QualityGroup.ElementResistanceNegative, "", 600, 1);

            // 戒指
            Add("Ring", QualityGroup.Single, "MaxDC", 5, 1, 25, 1, 250, 1);
            Add("Ring", QualityGroup.MagicAuto, "", 5, 1, 25, 1, 250, 1);
            Add("Ring", QualityGroup.Single, "PickUpRadius", 3, 1, 15, 1, 150, 1);
            Add("Ring", QualityGroup.ElementAttack, "", 3, 1, 5, 1, 25, 1);

            // 靴子
            Add("Shoes", QualityGroup.Single, "MaxAC", 5, 1, 15, 1, 150, 1);
            Add("Shoes", QualityGroup.Single, "MaxMR", 5, 1, 15, 1, 150, 1);
            Add("Shoes", QualityGroup.Single, "Comfort", 5, 1, 25, 1, 250, 1);
            Add("Shoes", QualityGroup.ElementResistance, "", 10, 1);
            Add("Shoes", QualityGroup.ElementResistanceNegative, "", 20, 1);
            Add("Shoes", QualityGroup.ElementResistance, "", 450, 1);
            Add("Shoes", QualityGroup.ElementResistanceNegative, "", 900, 1);

            return cfg;
        }
    }
}
