using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Text;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class BuffDialog : DXWindow
    {
        #region Buff 名字与属性中文化（信息栏 + 悬浮提示共用）
        private static readonly Dictionary<string, string> StatChineseFallback = new Dictionary<string, string>
        {
            { "EvasionChance", "闪避几率" },
            { "BlockChance", "格挡几率" },
            { "ParalysisChance", "麻痹几率" },
            { "SlowChance", "减速几率" },
            { "SilenceChance", "沉默几率" },
            { "DamageReduction", "伤害减免" },
            { "DamageAdd", "伤害加成" },
            { "MagicShield", "魔法盾减伤" },
            { "SuperiorMagicShield", "护身法盾减伤" },
            { "PhysicalResistance", "物理抵抗" },
            { "CritReduction", "暴击减免" },
            { "AttackSpeed", "攻击速度" },
            { "FrostBiteDamage", "冰冻累计伤害" },
            { "FrostBiteMaxDamage", "冰冻伤害上限" },
            { "Invincibility", "无敌" },
            { "PetDCPercent", "宝宝攻击加成" },
            { "HealthPercent", "生命百分比" },
            { "MCPercent", "魔法百分比" },
            { "DamageAbsorb", "伤害吸收" },
            { "ReflectDamage", "反射伤害" },
        };

        private static bool HasAsciiLetter(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) return true;
            return false;
        }

        public static string StatToChinese(Stat stat)
        {
            string name = Enum.GetName(typeof(Stat), stat);
            string title = null;
            try
            {
                MemberInfo[] infos = typeof(Stat).GetMember(name);
                if (infos != null && infos.Length > 0)
                {
                    StatDescription desc = infos[0].GetCustomAttribute<StatDescription>();
                    if (desc != null) title = desc.Title;
                }
            }
            catch { }

            if (string.IsNullOrEmpty(title) || HasAsciiLetter(title))
            {
                if (name != null && StatChineseFallback.TryGetValue(name, out string cn)) return cn;
                return string.IsNullOrEmpty(title) ? name : title;
            }

            return title;
        }

        // 把一组 Stats 拼成中文一句话；任何英文键名都会被替换成中文
        public static string StatsToChinese(Stats stats)
        {
            if (stats == null || stats.Count == 0) return string.Empty;

            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<Stat, int> pair in stats.Values)
            {
                if (pair.Key == Stat.Duration) continue;

                string line = stats.GetDisplay(pair.Key);
                if (string.IsNullOrEmpty(line) || HasAsciiLetter(line))
                    line = StatToChinese(pair.Key) + ": " + pair.Value;

                if (sb.Length > 0) sb.Append("\n");
                sb.Append(line);
            }
            return sb.ToString();
        }

        public static string GetBuffName(BuffType type)
        {
            switch (type)
            {
                case BuffType.Server: return "服务器设置";
                case BuffType.HuntGold: return "猎币";
                case BuffType.Observable: return "观众";
                case BuffType.Veteran: return "老兵";
                case BuffType.Brown: return "灰名";
                case BuffType.PKPoint: return "PK 点";
                case BuffType.Redemption: return "救赎之钥石";
                case BuffType.Castle: return "城堡主";
                case BuffType.Guild: return "帮会";
                case BuffType.MapEffect: return "地图效果";
                case (BuffType)104: return "明王降世";
                case (BuffType)501: return "苍龙护体";
                case (BuffType)600: return "护身法盾";
                case (BuffType)601: return "激励";
                case (BuffType)604: return "神力爆发";
                case BuffType.ItemBuff: return "物品增益";
                case BuffType.ItemBuffPermanent: return "永久物品增益";
                case BuffType.Defiance: return "反抗";
                case BuffType.Might: return "力量";
                case BuffType.Endurance: return "忍耐力";
                case BuffType.ReflectDamage: return "反射伤害";
                case BuffType.Renounce: return "凝血";
                case BuffType.MagicShield: return "魔法盾";
                case BuffType.ShieldOfPreservation: return "魔光盾";
                case BuffType.FrostBite: return "冻伤";
                case BuffType.JudgementOfHeaven: return "天神审判";
                case BuffType.Heal: return "恢复";
                case BuffType.Invisibility: return "隐身";
                case BuffType.MagicResistance: return "魔法抵抗";
                case BuffType.Resilience: return "快速恢复";
                case BuffType.ElementalSuperiority: return "元素优势";
                case BuffType.BloodLust: return "嗜血";
                case BuffType.StrengthOfFaith: return "信仰的力量";
                case BuffType.CelestialLight: return "天光";
                case BuffType.Transparency: return "秒影无踪";
                case BuffType.LifeSteal: return "生命窃取";
                case BuffType.PoisonousCloud: return "毒云";
                case BuffType.FullBloom: return "盛放";
                case BuffType.WhiteLotus: return "白莲";
                case BuffType.RedLotus: return "红莲";
                case BuffType.Cloak: return "潜行";
                case BuffType.GhostWalk: return "幽灵漫步";
                case BuffType.TheNewBeginning: return "心击一战";
                case BuffType.DarkConversion: return "黑暗转换";
                case BuffType.DragonRepulse: return "龙击";
                case BuffType.Evasion: return "回避";
                case BuffType.RagingWind: return "狂风";
                case BuffType.MagicWeakness: return "魔法弱点";
                case BuffType.Companion: return "小伙伴";
                default: return type.ToString();
            }
        }

        // 这些 buff 是常驻/杂项，进信息栏只会刷屏，不播报
        public static bool IsQuietBuff(BuffType type)
        {
            switch (type)
            {
                case BuffType.ItemBuff:
                case BuffType.ItemBuffPermanent:
                case BuffType.Ranking:
                case BuffType.Developer:
                case BuffType.Server:
                case BuffType.MapEffect:
                case BuffType.Guild:
                case BuffType.Brown:
                case BuffType.PKPoint:
                case BuffType.HuntGold:
                case BuffType.Companion:
                case BuffType.Castle:
                case BuffType.Observable:
                case BuffType.Veteran:
                    return true;
                default:
                    return false;
            }
        }
        #endregion

        #region Properties
        private Dictionary<ClientBuffInfo, DXImageControl> Icons = new Dictionary<ClientBuffInfo, DXImageControl>();

        public override WindowType Type => WindowType.BuffBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisiblity => true;
        #endregion

        public BuffDialog()
        {
            HasTitle = false;
            HasFooter = false;
            HasTopBorder = false;
            TitleLabel.Visible = false;
            CloseButton.Visible = false;
            Opacity = 0.6F;
            
            Size = new Size(30, 30);
        }

        #region Methods
        public void BuffsChanged()
        {
            foreach (DXImageControl control in Icons.Values)
                control.Dispose();

            Icons.Clear();

            List<ClientBuffInfo> buffs = MapObject.User.Buffs.ToList();

            Stats permStats = new Stats();

            for (int i = buffs.Count - 1; i >= 0; i--)
            {
                ClientBuffInfo buff = buffs[i];

                switch (buff.Type)
                {
                    case BuffType.ItemBuff:
                        if (buff.RemainingTime != TimeSpan.MaxValue) continue;

                        permStats.Add(Globals.ItemInfoList.Binding.First(x => x.Index == buff.ItemIndex).Stats);

                        buffs.Remove(buff);
                        break;
                    case BuffType.Ranking:
                    case BuffType.Developer:
                        buffs.Remove(buff);
                        break;
                }
            }
            
            if (permStats.Count > 0)
                buffs.Add(new ClientBuffInfo { Index = 0, Stats = permStats, Type = BuffType.ItemBuffPermanent, RemainingTime = TimeSpan.MaxValue });

            buffs.Sort((x1, x2) => x2.RemainingTime.CompareTo(x1.RemainingTime));




            foreach (ClientBuffInfo buff in buffs)
            {
                DXImageControl icon;
                Icons[buff] = icon = new DXImageControl
                {
                    Parent = this,
                    LibraryFile = LibraryFile.CBIcon,
                };

                switch (buff.Type)
                {
                    case BuffType.Heal:
                        icon.Index = 78;
                        break;
                    case BuffType.Invisibility:
                        icon.Index = 74;
                        break;
                    case BuffType.MagicResistance:
                        icon.Index = 92;
                        break;
                    case BuffType.Resilience:
                        icon.Index = 91;
                        break;
                    case BuffType.PoisonousCloud:
                        icon.Index = 98;
                        break;
                    case BuffType.Castle:
                        icon.Index = 242;
                        break;
                    case BuffType.FullBloom:
                        icon.Index = 162;
                        break;
                    case BuffType.WhiteLotus:
                        icon.Index = 163;
                        break;
                    case BuffType.RedLotus:
                        icon.Index = 164;
                        break;
                    case BuffType.MagicShield:
                        icon.Index = 100;
                        break;
                    case BuffType.ShieldOfPreservation:   // 魔光盾：换独立图标，别和魔法盾长得一样
                        icon.Index = 101;
                        break;
                    case BuffType.FrostBite:
                        icon.Index = 221;
                        break;
                    case BuffType.ElementalSuperiority:
                        icon.Index = 93;
                        break;
                    case BuffType.BloodLust:
                        icon.Index = 90;
                        break;
                    case BuffType.Cloak:
                        icon.Index = 160;
                        break;
                    case BuffType.GhostWalk:
                        icon.Index = 160;
                        break;
                    case BuffType.Observable:
                        icon.Index = 172;
                        break;
                    case BuffType.TheNewBeginning:
                        icon.Index = 166;
                        break;
                    case BuffType.Veteran:
                        icon.Index = 171;
                        break;

                    case BuffType.Brown:
                        icon.Index = 229;
                        break;
                    case BuffType.PKPoint:
                        icon.Index = 266;
                        break;
                    case BuffType.Redemption:
                        icon.Index = 258;
                        break;
                    case BuffType.Renounce:
                        icon.Index = 94;
                        break;
                    case BuffType.Defiance:
                        icon.Index = 97;
                        break;
                    case BuffType.Might:
                        icon.Index = 96;
                        break;
                    case BuffType.ReflectDamage:
                        icon.Index = 98;
                        break;
                    case BuffType.Endurance:
                        icon.Index = 95;
                        break;
                    case BuffType.JudgementOfHeaven:
                        icon.Index = 99;
                        break;
                    case BuffType.StrengthOfFaith:
                        icon.Index = 141;
                        break;
                    case BuffType.CelestialLight:
                        icon.Index = 142;
                        break;
                    case BuffType.Transparency:
                        icon.Index = 160;
                        break;
                    case BuffType.LifeSteal:
                        icon.Index = 98;
                        break;
                    case BuffType.DarkConversion:
                        icon.Index = 166;
                        break;
                    case BuffType.DragonRepulse:
                        icon.Index = 165;
                        break;
                    case BuffType.Evasion:
                        icon.Index = 167;
                        break;
                    case BuffType.RagingWind:
                        icon.Index = 168;
                        break;
                    case BuffType.MagicWeakness:
                        icon.Index = 182;
                        break;
                    case BuffType.ItemBuff:
                        icon.Index = Globals.ItemInfoList.Binding.First(x => x.Index == buff.ItemIndex).BuffIcon;
                        break;
                    case BuffType.PvPCurse:
                        icon.Index = 241;
                        break;

                    // P6 新技能：增益图标借用技能图标（MIcon 36×36，按面板 24×24 缩放）
                    case (BuffType)104: // 明王降世
                        icon.LibraryFile = LibraryFile.MagicIcon;
                        icon.Index = 406;
                        icon.FixedSize = true;
                        icon.Size = new Size(24, 24);
                        break;
                    case (BuffType)501: // 苍龙护体
                        icon.LibraryFile = LibraryFile.MagicIcon;
                        icon.Index = 412;
                        icon.FixedSize = true;
                        icon.Size = new Size(24, 24);
                        break;
                    case (BuffType)600: // 护身法盾 / 道力魔盾
                        icon.LibraryFile = LibraryFile.MagicIcon;
                        icon.Index = 410;
                        icon.FixedSize = true;
                        icon.Size = new Size(24, 24);
                        break;
                    case (BuffType)601: // 激励
                        icon.LibraryFile = LibraryFile.MagicIcon;
                        icon.Index = 418;
                        icon.FixedSize = true;
                        icon.Size = new Size(24, 24);
                        break;
                    case (BuffType)604: // 神力爆发：直接用技能图标 504
                        icon.LibraryFile = LibraryFile.MagicIcon;
                        icon.Index = 504;
                        icon.FixedSize = true;
                        icon.Size = new Size(24, 24);
                        break;

                    case BuffType.ItemBuffPermanent:
                        icon.Index = 81;
                        break;
                    case BuffType.HuntGold:
                        icon.Index = 264;
                        break;
                    case BuffType.Companion:
                        icon.Index = 137;
                        break;
                    case BuffType.MapEffect:
                        icon.Index = 76;
                        break;
                    case BuffType.Guild:
                        icon.Index = 140;
                        break;
                    default:
                        icon.Index = 73;
                        break;
                }

                icon.ProcessAction = () =>
                {
                    if (MouseControl == icon)
                        icon.Hint = GetBuffHint(buff);
                };
            }

            for (int i = 0; i < buffs.Count; i++)
                Icons[buffs[i]].Location = new Point(3 + (i%6)*27, 3 + (i/6)*27);

            Size = new Size(3 + Math.Min(6, Math.Max(1, Icons.Count))*27, 3 + Math.Max(1, 1 +  (Icons.Count - 1)/6) * 27);

            // buff 图标组固定贴整个画面最右侧（右上角），宽度随图标数量变化时重新贴边
            if (GameScene.Game != null)
                Location = new Point(Math.Max(0, GameScene.Game.Size.Width - Size.Width - 5), 0);
        }
        private string GetBuffHint(ClientBuffInfo buff)
        {
            string text = string.Empty;

            Stats stats = buff.Stats;

            switch (buff.Type)
            {
                case BuffType.Server:
                    text = $"服务器设置\n";
                    break;
                case BuffType.HuntGold:
                    text = $"猎币\n";
                    break;
                case BuffType.Observable:
                    text = $"观众\n\n" +
                           $"你允许观众观看你的游玩.\n";
                    break;
                case BuffType.Veteran:
                    text = $"老兵\n";
                    break;
                case BuffType.Brown:
                    text = $"灰名\n";
                    break;
                case BuffType.PKPoint:
                    text = $"PK 点\n";
                    break;
                case BuffType.Redemption:
                    text = $"救赎之钥石\n";
                    break;
                case BuffType.Castle:
                    text = $"城堡主\n";
                    break;
                case BuffType.Guild:
                    text = $"帮会\n";
                    break;
                case BuffType.MapEffect:
                    text = $"地图效果\n";
                    break;
                case (BuffType)104:
                    text = $"明王降世\n";
                    break;
                case (BuffType)501:
                    text = $"苍龙护体\n";
                    break;
                case BuffType.ItemBuff:
                    ItemInfo info = Globals.ItemInfoList.Binding.First(x => x.Index == buff.ItemIndex);
                    text = info.ItemName + "\n";
                    stats = info.Stats;
                    break;
                case BuffType.ItemBuffPermanent:
                    text = "永久物品增益\n";
                    break;
                case BuffType.Defiance:
                    text = $"反抗\n";
                    break;
                case BuffType.Might:
                    text = $"力量\n";
                    break;
                case BuffType.Endurance:
                    text = $"忍耐力\n";
                    break;
                case BuffType.ReflectDamage:
                    text = $"反射伤害\n";
                    break;
                case BuffType.Renounce:
                    text = $"凝血\n";
                    break;
                case BuffType.MagicShield:
                    text = $"魔法盾\n";
                    break;
                case BuffType.SuperiorMagicShield:
                    text = GameScene.Game?.User?.Class == MirClass.Taoist ? "道力魔盾\n" : "护身法盾\n";
                    break;
                case (BuffType)601:
                    text = $"激励\n";
                    break;
                case (BuffType)604:
                    text = $"神力爆发\n";
                    break;
                case BuffType.ShieldOfPreservation:
                    text = $"魔光盾\n";
                    break;
                case BuffType.FrostBite:
                    text = $"冻伤\n";
                    break;
                case BuffType.JudgementOfHeaven:
                    text = $"天神审判\n";
                    break;
                case BuffType.Heal:
                    text = $"恢复\n";
                    break;
                case BuffType.Invisibility:
                    text = $"隐身\n";

                    text += $"视线躲藏.\n";
                    break;
                case BuffType.MagicResistance:
                    text = $"魔法抵抗\n";
                    break;
                case BuffType.Resilience:
                    text = $"快速恢复\n";
                    break;
                case BuffType.ElementalSuperiority:
                    text = $"元素优势\n";
                    break;
                case BuffType.BloodLust:
                    text = $"嗜血\n";
                    break;
                case BuffType.StrengthOfFaith:
                    text = $"信仰的力量\n";
                    break;
                case BuffType.CelestialLight:
                    text = $"天光\n";
                    break;
                case BuffType.Transparency:
                    text = $"秒影无踪\n";
                    break;
                case BuffType.LifeSteal:
                    text = $"生命窃取\n";
                    break;
                case BuffType.PoisonousCloud:
                    text = $"毒云\n";
                    break;
                case BuffType.FullBloom:
                    text = $"盛放\n";
                    break;
                case BuffType.WhiteLotus:
                    text = $"白莲\n";
                    break;
                case BuffType.RedLotus:
                    text = $"红莲\n";
                    break;
                case BuffType.Cloak:
                    text = $"潜行\n";
                    break;
                case BuffType.GhostWalk:
                    text = $"幽灵漫步\n\n" +
                           $"让你在隐形状态下快速移动.";
                    break;
                case BuffType.TheNewBeginning:
                    text = $"心击一战\n\n" +
                           $"可堆叠。隐身状态下每攻击一次消耗一层，\n" +
                           $"并保持隐身；层数用完后由银轮按概率兜底.";
                    break;
                case BuffType.DarkConversion:
                    text = $"黑暗转换\n";
                    break;
                case BuffType.DragonRepulse:
                    text = $"龙击\n";
                    break;
                case BuffType.Evasion:
                    text = $"回避\n";
                    break;
                case BuffType.RagingWind:
                    text = $"狂风\n";
                    break;
                case BuffType.MagicWeakness:
                    text = $"魔法弱点\n\n" +
                           $"你的魔法抵抗力大幅降低.\n";
                    break;
                case BuffType.Companion:
                    text = $"小伙伴\n";
                    break;
            }
            
            if (stats != null && stats.Count > 0)
            {
                string statText = StatsToChinese(stats);

                if (!string.IsNullOrEmpty(statText))
                {
                    text += $"\n{statText}";

                    if (buff.RemainingTime != TimeSpan.MaxValue)
                        text += $"\n";
                }
            }

            if (buff.RemainingTime != TimeSpan.MaxValue)
                text += $"\n持续：{Functions.ToString(buff.RemainingTime, true)}";

            if (buff.Pause) text += "\n暂停（无效）.";

            return text;
        }

        public override void Process()
        {
            base.Process();

            foreach (KeyValuePair<ClientBuffInfo, DXImageControl> pair in Icons)
            {
                if (pair.Key.Pause)
                {
                    pair.Value.ForeColour = Color.IndianRed;
                    continue;
                }
                    if (pair.Key.RemainingTime == TimeSpan.MaxValue) continue;

                if (pair.Key.RemainingTime.TotalSeconds >= 10)
                {
                    pair.Value.ForeColour = Color.White;
                    continue;
                }
                
                float rate = pair.Key.RemainingTime.Milliseconds / (float)1000;

                pair.Value.ForeColour = Functions.Lerp(Color.White, Color.CadetBlue, rate);
            }

            Hint = Icons.Count > 0 ? null : "增益";


        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                foreach (KeyValuePair<ClientBuffInfo, DXImageControl> pair in Icons)
                {
                    if (pair.Value == null) continue;

                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }

                Icons.Clear();
                Icons = null;
            }

        }

        #endregion
    }

}
