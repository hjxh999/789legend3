using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using SlimDX;
using Library;
using Library.Network;
using Library.Network.ClientPackets;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Timers;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using System.Data.SqlTypes;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    public sealed class BigPatchDialog : DXWindow
    {
        public DXTabControl TabControl;
        public DXCommonlyTab Commonly;
        public DXPlayerHelperTab Helper;
        public DXProtectionTab Protect;
        public DXAnsweringTab Answering;
        public DXUserNoteBookTab NoteBook;
        public DXSystemMsgRecordTab MsgRecord;
        public DXAutoPickItemTab AutoPick;
        public DXViewRangeObjectTab ViewRange;
        public DXMagicHelperTab Magic { get; set; }
        public DateTime _ProtectTime;

        private ClientUserMagic FlamingSword = null;
        private ClientUserMagic DragonRise = null;
        private ClientUserMagic BladeStorm = null;
        private ClientUserMagic SwiftBlade = null;
        private ClientUserMagic SeismicSlam = null;  // 战士技能：天雷锤

        public DateTime AutoSkillsTime { get; set; } = DateTime.MinValue;
        public DateTime AutoChargeTime { get; set; } = DateTime.MinValue;
        private bool _pausedAutoHangupForHeal = false;

        // 3.0.0.48「三档捡取」：C165 起改为位组合，三个选项互不干涉：
        //   1 = 极品（带随机附加属性）  2 = 白板高级(Superior)  4 = 白板稀世(Elite)
        // 0 表示三个都没勾（只按自动捡取列表）。
        private static int _pickGrade = 0;

        public const int PickBitJipin = 1;
        public const int PickBitSuperior = 2;
        public const int PickBitElite = 4;

        public static int 人物捡取档位
        {
            get { return _pickGrade; }
        }
        // 3.0.0.63「不捡任何碎片」：与三档正交的独立开关，勾上后自动捡取一律跳过 ItemEffect.ItemPart。
        // 存 NoPickFragment=1/0（同一份角色 ini 的 [BigPatch] 段）。
        private static bool _noPickFragment = false;

        // 3.0.0.106-C15「伙伴自动捡取档位」：C165 起同样是位组合（1=极品 2=高级 4=稀世）。
        // 与人物内挂三档同口径、同一份角色 ini 的 [BigPatch] 段（CompanionPickFlags=）。
        private static int _companionPickGrade = -1; // -1=未设置（跟随人物档位） 0=关闭（按过滤列表） 1..7=位组合
        public static int 伙伴捡取档位
        {
            get { return _companionPickGrade; }
        }
        // 3.0.0.106-C20「伙伴不捡碎片」：独立硬开关，与档位互不影响。落盘 CompanionNoPart=1。
        private static bool _companionNoPart = false;
        public static bool 伙伴不捡碎片
        {
            get { return _companionNoPart; }
        }
        // 三档复选框互斥联动时抑制重入
        private static bool _suppressPickGradeEvent = false;
        // 3.0.0.71「Tab捡取 / 快速自动捡取」双向互斥时抑制重入
        private static bool _suppressTabPickEvent = false;

        // 自己丢弃过的物品 Index：自动捡物跳过这些地面物品，手动点地捡回不受影响。
        // 会话级有效，重新登录自然清空；超过 512 条整体清空，避免长时间挂机无限增长。
        private static readonly HashSet<int> _selfDropped = new HashSet<int>();

        public static void MarkSelfDrop(int index)
        {
            if (_selfDropped.Count > 512) _selfDropped.Clear();
            _selfDropped.Add(index);
        }

        public static bool IsSelfDropped(int index)
        {
            return _selfDropped.Contains(index);
        }

        // 3.0.0.50：按物品名找背包格的统一入口。原来 6 处各自 FirstOrDefault 遍历 40+ 格做中文字符串比较，
        // 挂机脱困是秒级频率，且服务端一改物品名就静默失效。
        // 这里把「物品名 -> ItemInfo.Index」解析一次后缓存，之后只比整数；解析不到时退回名称比较，行为与旧版一致。
        private static readonly Dictionary<string, int> _itemNameIndexCache = new Dictionary<string, int>();

        public static DXItemCell FindInventoryCellByName(string itemName)
        {
            if (string.IsNullOrEmpty(itemName)) return null;
            if (GameScene.Game?.InventoryBox?.Grid?.Grid == null) return null;

            DXItemCell[] cells = GameScene.Game.InventoryBox.Grid.Grid;

            int index;
            if (!_itemNameIndexCache.TryGetValue(itemName, out index))
            {
                index = 0;

                if (Globals.ItemInfoList?.Binding != null)
                {
                    foreach (ItemInfo info in Globals.ItemInfoList.Binding)
                    {
                        if (info == null || info.ItemName != itemName) continue;
                        index = info.Index;
                        break;
                    }
                }

                _itemNameIndexCache[itemName] = index;
            }

            for (int i = 0; i < cells.Length; i++)
            {
                DXItemCell cell = cells[i];
                if (cell?.Item?.Info == null) continue;

                if (index > 0)
                {
                    if (cell.Item.Info.Index == index) return cell;
                }
                else if (cell.Item.Info.ItemName == itemName)
                {
                    return cell;
                }
            }

            return null;
        }

        // ！ 修复：死亡回城节流时间戳，避免死亡期间每帧发 TownRevive 包
        private DateTime _lastTownReviveTime = DateTime.MinValue;

        // 自动召唤：刚发出召唤请求、宝宝还没出现在客户端时的短保护，
        // 避免同一只反复重召（服务端会把它召回再刷出，看起来永远只有一只）。
        private MagicType _pendingSummon = (MagicType)0;
        private DateTime _pendingSummonUntil = DateTime.MinValue;

        public override WindowType Type
        {
            get
            {
                return WindowType.BigPatchWindow;
            }
        }

        public override bool CustomSize
        {
            get
            {
                return false;
            }
        }

        public override bool AutomaticVisiblity
        {
            get
            {
                return true;
            }
        }

        public static DXCheckBox CreateCheckBox(DXControl parent, string name, int x, int y, EventHandler<EventArgs> Changed, bool Checked = false)
        {
            DXCheckBox dxCheckBox1 = new DXCheckBox();
            dxCheckBox1.AutoSize = true;

            dxCheckBox1.Text = name;
            dxCheckBox1.Parent = parent;
            dxCheckBox1.Checked = Checked;

            //dxCheckBox1.bAlignRight = false;
            //DXCheckBox dxCheckBox2 = dxCheckBox1;
            dxCheckBox1.Location = new Point(x, y);
            dxCheckBox1.CheckedChanged += Changed;
            dxCheckBox1.UpdateControl();
            return dxCheckBox1;
        }

        /// <summary>3.0.0.106-C23：内挂挂机范围模式按钮（1=仅本图避通道 2=含下一地图 3=含上一地图）。</summary>
        public static DXButton CreateHangModeButton(DXControl parent, string text, int x, int y, int mode, int width = 96)
        {
            DXButton button = new DXButton
            {
                Parent = parent,
                ButtonType = ButtonType.SmallButton,
                Size = new Size(width, 20),
                Location = new Point(x, y),
                Hint = text + "（再点一次关闭范围限制）",
            };
            button.Label.Text = text;
            button.MouseClick += (o, e) => SetHangRangeMode(mode);
            return button;
        }

        /// <summary>3.0.0.106-C23：切换挂机范围模式，同一按钮再点一次 = 关闭（回到不限范围）。</summary>
        public static void SetHangRangeMode(int mode)
        {
            Config.挂机范围模式 = Config.挂机范围模式 == mode ? 0 : mode;
            Config.范围挂机 = Config.挂机范围模式 > 0;

            // 3.0.0.106-C23：坐标框已删，中心与半径要用默认值兜底
            if (Config.挂机范围模式 > 0)
            {
                if (Config.范围距离 <= 0) Config.范围距离 = 15;

                if (GameScene.Game?.User != null
                    && (Config.范围挂机坐标.X <= 0 || Config.范围挂机坐标.Y <= 0))
                    Config.范围挂机坐标 = new Point(GameScene.Game.User.CurrentLocation.X, GameScene.Game.User.CurrentLocation.Y);
            }

            GameScene.Game?.BigPatchBox?.Helper?.RefreshHangModeButtons();
        }

        public BigPatchDialog()
        {
            TitleLabel.Text = "辅助功能";            HasFooter = false;
            SetClientSize(new Size(550, 500));
            DXTabControl dxTabControl = new DXTabControl();
            dxTabControl.Parent = this;
            dxTabControl.Location = ClientArea.Location;
            dxTabControl.Size = ClientArea.Size;
            TabControl = dxTabControl;
            DXCommonlyTab dxCommonlyTab = new DXCommonlyTab();
            dxCommonlyTab.Parent = TabControl;
            dxCommonlyTab.Border = true;
            dxCommonlyTab.TabButton.Label.Text = "常用";
            dxCommonlyTab.TabButton.Label.Hint = "一些常用的功能设置";
            Commonly = dxCommonlyTab;
            DXPlayerHelperTab dxPlayerHelperTab = new DXPlayerHelperTab();
            dxPlayerHelperTab.Parent = TabControl;
            dxPlayerHelperTab.Border = true;
            dxPlayerHelperTab.TabButton.Label.Text = "辅助";
            dxPlayerHelperTab.TabButton.Label.Hint = "游戏相关的一些自定义调整";
            Helper = dxPlayerHelperTab;
            DXProtectionTab dxProtectionTab = new DXProtectionTab();
            dxProtectionTab.Parent = TabControl;
            dxProtectionTab.Border = true;
            dxProtectionTab.TabButton.Label.Text = "保护";
            dxProtectionTab.TabButton.Label.Hint = "自动使用物品，以及遇到特殊情况的自动应对方案";
            Protect = dxProtectionTab;
            DXAnsweringTab dxAnsweringTab = new DXAnsweringTab();
            dxAnsweringTab.Parent = TabControl;
            dxAnsweringTab.Border = true;
            dxAnsweringTab.TabButton.Label.Text = "聊天";
            dxAnsweringTab.TabButton.Label.Hint = "自动回复以及自动喊话";
            Answering = dxAnsweringTab;
            DXUserNoteBookTab dxUserNoteBookTab = new DXUserNoteBookTab();
            dxUserNoteBookTab.Parent = TabControl;
            dxUserNoteBookTab.Border = true;
            dxUserNoteBookTab.TabButton.Label.Text = "便签";
            dxUserNoteBookTab.TabButton.Label.Hint = "方便用户记录一些文本";
            NoteBook = dxUserNoteBookTab;
            DXSystemMsgRecordTab systemMsgRecordTab = new DXSystemMsgRecordTab();
            systemMsgRecordTab.Parent = TabControl;
            systemMsgRecordTab.Border = true;
            systemMsgRecordTab.TabButton.Label.Text = "记录";
            systemMsgRecordTab.TabButton.Label.Hint = "系统消息记录";
            MsgRecord = systemMsgRecordTab;
            DXAutoPickItemTab dxAutoPickItemTab = new DXAutoPickItemTab();
            dxAutoPickItemTab.Parent = TabControl;
            dxAutoPickItemTab.Border = true;
            dxAutoPickItemTab.TabButton.Label.Text = "拾取";
            dxAutoPickItemTab.TabButton.Label.Hint = "自动拾取的设置";
            AutoPick = dxAutoPickItemTab;
            DXMagicHelperTab dxMagicHelperTab = new DXMagicHelperTab();
            dxMagicHelperTab.Parent = TabControl;
            dxMagicHelperTab.Border = true;
            dxMagicHelperTab.TabButton.Label.Text = "魔法";
            dxMagicHelperTab.TabButton.Label.Hint = "内容会自动刷新";
            Magic = dxMagicHelperTab;
            DXViewRangeObjectTab viewRangeObjectTab = new DXViewRangeObjectTab();
            viewRangeObjectTab.Parent = TabControl;
            viewRangeObjectTab.Border = true;
            viewRangeObjectTab.TabButton.Label.Text = "帮助";
            viewRangeObjectTab.TabButton.Label.Hint = "关于辅助的解释说明";
            ViewRange = viewRangeObjectTab;
        }

        public void UpdateLinks(StartInformation info)
        {
            LoadRolePremium();
            if (Commonly != null && Commonly.ChkPickGrade1 != null)
            {
                Commonly.SyncPickGradeChecks();
                // 档位来自角色 ini，勾选态常常没变化、不会触发 CheckedChanged，
                // 这里显式补一次联动，保证档位开启时自动捡取一定是开着的。
                Commonly.ApplyPremiumPickLinkage();
            }

            if (Helper != null)
            {
                switch (info.Class)
                {
                    case MirClass.Warrior:
                        Helper.Warrior.Visible = true;
                        break;
                    case MirClass.Wizard:
                        Helper.Wizard.Visible = true;
                        break;
                    case MirClass.Taoist:
                        Helper.Taoist.Visible = true;
                        break;
                    case MirClass.Assassin:
                        Helper.Assassin.Visible = true;
                        break;
                }
            }
            if (Protect == null)
                return;
            foreach (ClientAutoPotionLink autoPotionLink in info.AutoPotionLinks)
            {
                if (autoPotionLink.Slot >= 0 && autoPotionLink.Slot < Protect.Links.Length)
                    Protect.Links[autoPotionLink.Slot] = autoPotionLink;
            }

            Protect.AutoBestPotion = info.AutoBestPotion;
            Protect.UpdateLinks();
        }

        public void OnTimerChanged(long AutoTime)
        {
            TimeSpan timeSpan = new TimeSpan(0, 0, (int)AutoTime);
            if (Helper == null)
                return;
            DXLabel timeLable = Helper.TimeLable;

            timeLable.Text = (timeSpan.Hours + timeSpan.Days * 24).ToString() + " 小时 " + timeSpan.Minutes + " 分钟 " + timeSpan.Seconds + " 秒";
            /*
            string[] strArray = new string[5];
            int index1 = 0;
            int num = timeSpan.Hours + timeSpan.Days * 24;
            string str1 = num.ToString();
            strArray[index1] = str1;
            strArray[1] = ":";
            int index2 = 2;
            num = timeSpan.Minutes;
            string str2 = num.ToString();
            strArray[index2] = str2;
            strArray[3] = ":";
            int index3 = 4;
            num = timeSpan.Seconds;
            string str3 = num.ToString();
            strArray[index3] = str3;
            string str4 = string.Concat(strArray);
            timeLable.Text = str4;
            */
            //if (AutoTime == 0L)
            //    Helper.AndroidPlayer.Checked = false;
        }

        public DateTime FourFlowerTime { get; set; } = DateTime.MinValue;

        public void CastFourFlowers()
        {
            // 四朵花是刺客的主输出：设置攻击魔法后，下一次普攻由服务端替换成该技能。
            // 层层递进：无花 → 百花盛开 → 白莲 → 红莲 → 香棘（香棘打完清层，重新开始）。
            if (!Config.自动四花) return;

            var scene = GameScene.Game;
            if (scene == null || scene.User == null) return;
            if (scene.User.Class != MirClass.Assassin) return;
            if (CEnvir.Now < FourFlowerTime) return;
            FourFlowerTime = CEnvir.Now.AddMilliseconds(300);

            var user = scene.User;

            bool full = user.Buffs.Any(x => x.Type == BuffType.FullBloom);
            bool white = user.Buffs.Any(x => x.Type == BuffType.WhiteLotus);
            bool red = user.Buffs.Any(x => x.Type == BuffType.RedLotus);

            MagicType type;
            if (!full && !white && !red) type = MagicType.FullBloom;
            else if (full) type = MagicType.WhiteLotus;
            else if (white) type = MagicType.RedLotus;
            else type = MagicType.SweetBrier;

            // 没学这一层：停在当前层继续平砍，不影响后面
            var magic = scene.GetMagic(type);
            if (magic == null) return;
            // 已经设好，等这一下打出去
            if (user.AttackMagic == type) return;
            // 冷却 / MP 不够就等下一轮，不阻塞
            if (CEnvir.Now < magic.NextCast) return;
            if (magic.Cost > user.CurrentMP) return;

            scene.UseMagic(type);
        }

        public void ReadySkillInfo()
        {
            if (FlamingSword == null)
            {
                foreach(var pair in MapObject.User.Magics)
                {
                    if (pair.Key.Magic == MagicType.FlamingSword)
                    {
                        FlamingSword = pair.Value;
                        break;
                    }
                }
            }

            if (DragonRise == null)
            {
                foreach (var pair in MapObject.User.Magics)
                {
                    if (pair.Key.Magic == MagicType.DragonRise)
                    {
                        DragonRise = pair.Value;
                        break;
                    }
                }
            }

            if (BladeStorm == null)
            {
                foreach (var pair in MapObject.User.Magics)
                {
                    if (pair.Key.Magic == MagicType.BladeStorm)
                    {
                        BladeStorm = pair.Value;
                        break;
                    }
                }
            }

            if (SwiftBlade == null)
            {
                foreach (var pair in MapObject.User.Magics)
                {
                    if (pair.Key.Magic == MagicType.SwiftBlade)
                    {
                        SwiftBlade = pair.Value;
                        break;
                    }
                }
            }

            if (SeismicSlam == null)
            {
                foreach (var pair in MapObject.User.Magics)
                {
                    if (pair.Key.Magic == MagicType.SeismicSlam)
                    {
                        SeismicSlam = pair.Value;
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// 自动充能剑法（自动烈火 / 自动翔空 / 自动莲月）。
        /// 这三个是「充能型」技能：充能成功后 12 秒内有效，普通攻击会自动替换成对应剑法。
        /// 单独调用、不受安全区与战斗状态限制，也不受 AutoSkills 里前置 buff 段的 return 阻塞；
        /// 只在这三个还没充能（服务端回包 CanXxx = false）时补一次。
        /// 服务端三者共享 2 秒冷却，一次只能充一个，已充能的自动让位给下一个。
        /// </summary>
        public void AutoChargeSword()
        {
            if (Config.暂停辅助功能) return;
            var scene = GameScene.Game;
            if (scene == null || MapObject.User == null) return;
            if (!Config.自动莲月 && !Config.自动烈火 && !Config.自动翔空) return;

            if (CEnvir.Now < AutoChargeTime) return;
            if (MapObject.User.Horse != HorseType.None) return;

            AutoChargeTime = CEnvir.Now.AddMilliseconds(300);

            // 每次都从当前角色的技能表实时取，避免重登/换角色后缓存指向旧实例
            var user = scene.User;

            // 一次只充一个：莲月 → 烈火 → 翔空，第一个「勾选了 + 未充能 + 冷却已到」的充上
            if (Config.自动莲月 && !user.CanBladeStorm && TryChargeSword(scene, MagicType.BladeStorm)) return;
            if (Config.自动烈火 && !user.CanFlamingSword && TryChargeSword(scene, MagicType.FlamingSword)) return;
            if (Config.自动翔空 && !user.CanDragonRise && TryChargeSword(scene, MagicType.DragonRise)) return;
        }

        private bool TryChargeSword(GameScene scene, MagicType type)
        {
            var magic = scene.GetMagic(type);
            if (magic == null || CEnvir.Now < magic.NextCast) return false;

            scene.UseMagic(type);
            return true;
        }

        private bool TryMagicOn(MagicType type, MapObject target)
        {
            var scene = GameScene.Game;
            if (scene?.User == null) return false;

            var magic = scene.GetMagic(type);
            if (magic == null) return false;
            if (CEnvir.Now < magic.NextCast) return false;
            if (magic.Cost > scene.User.CurrentMP) return false;

            scene.UseMagic(type, target);
            return true;
        }

        /// <summary>
        /// 尝试维持一个自身 buff：身上没有、技能已学、冷却已到、MP 足够时释放一次。
        /// 返回 true 表示本轮已释放（调用方应结束本帧）。
        /// 技能没学 / 冷却中 / MP 不够都返回 false —— 这样单个 buff 维持不了时，
        /// 不会把这个职业后面所有自动技能一起挡住。
        /// </summary>
        private bool TryBuff(MagicType type, BuffType buff, MapObject target = null)
        {
            var scene = GameScene.Game;
            if (scene?.User == null) return false;
            if (scene.User.Buffs.Any(x => x.Type == buff)) return false;

            return TryMagicOn(type, target);
        }

        public void AutoSkills()
        {
            // 如果暂停辅助功能，直接返回
            if (Config.暂停辅助功能) return;

            // 进服之后才学会的技能也要能被内挂认出来：每轮补刷技能缓存。
            // ReadySkillInfo 只填空字段、已赋值直接跳过，幂等无副作用。
            ReadySkillInfo();

            if (CEnvir.Now < AutoSkillsTime || CEnvir.Now < GameScene.Game.User.NextMagicTime) return;
            if (MapObject.User.Horse != HorseType.None) return;

            AutoSkillsTime = CEnvir.Now.AddMilliseconds(300);

            switch (GameScene.Game.User.Class)
            {
                case MirClass.Warrior:
                    // 充能型剑法（莲月/烈火/翔空）已移到 UpdateAutoAssist 里的 AutoChargeSword，
                    // 不再受「战斗状态」和前置 buff 段的 return 阻塞。

                    if (Config.自动铁布衫 && TryBuff(MagicType.Defiance, BuffType.Defiance)) return;

                    if (Config.自动金刚之躯 && TryBuff(MagicType.Endurance, BuffType.Endurance)) return;

                    // 只有血量高于80%时才使用破血
                    if (Config.自动破血 && GameScene.Game.User.CurrentHP > GameScene.Game.User.Stats[Stat.Health] * 0.8
                        && TryBuff(MagicType.Might, BuffType.Might)) return;

                    if (Config.自动移花接木 && TryBuff(MagicType.ReflectDamage, BuffType.ReflectDamage)) return;

                    // —— 2026-12-09 新增：战士高阶技能自动化 ——
                    // 明王降世(125)：无敌 buff，自动保持
                    if (Config.自动明王降世 && TryBuff(MagicType.Invincibility, BuffType.Invincibility)) return;

                    // 天魔附体(127)：战士自身攻击强化 buff，自动保持
                    if (Config.自动天魔附体 && TryBuff(MagicType.Tianmofuti, BuffType.Tianmofuti, GameScene.Game.User)) return;

                    // 神力爆发(128)：战士终极爆发 buff，自动保持
                    if (Config.自动神力爆发战士 && TryBuff(MagicType.DivinePower, (BuffType)604)) return;

                    // 君临步(120)：被围困（身边 3 格内可攻击目标 >= 4）时脱离
                    if (Config.自动君临步 && CountNearbyEnemies(3) >= 4 && TryMagicOn(MagicType.ReigningStep, null)) return;

                    // 攻击型自动技能：必须有玩家点选的攻击目标才放，不能只看“附近有怪”。
                    // 否则没锁定目标时会朝鼠标方向/上次朝向空放，看起来像对着空气乱挥。
                    // 屠龙斩 > 魔魂天咒 > 旋风斩
                    if (IsInCombat(6) && HasCurrentTarget() != null)
                    {
                        if (Config.自动屠龙斩 && TryMagicOn(MagicType.MaelstromBlade, null)) return;
                        if (Config.自动魔魂天咒 && TryMagicOn(MagicType.CrushingWave, null)) return;
                        if (Config.自动旋风斩 && TryMagicOn(MagicType.SwirlingBlade, null)) return;
                    }

                    // 快刀斩马、天雷锤是攻击型技能，只在战斗状态下执行
                    if (IsInCombat())
                    {
                        if (Config.自动快刀斩马)
                        {
                            // 快刀斩马：只有在有目标时才释放
                            var swift = HasCurrentTarget() != null ? GameScene.Game.GetMagic(MagicType.SwiftBlade) : null;
                            if (swift != null && CEnvir.Now > swift.NextCast)
                                GameScene.Game.UseMagic(MagicType.SwiftBlade);
                        }
                        else if (Config.自动天雷锤)
                        {   
                            // 天雷锤：如果有近距离目标，向目标方向释放；否则向鼠标方向释放
                            int? targetDistance = HasCurrentTarget();
                            var slam = GameScene.Game.GetMagic(MagicType.SeismicSlam);
                            if (targetDistance != null && targetDistance < 4 && slam != null && CEnvir.Now > slam.NextCast)
                            {
                                // 有近距离目标，向目标方向释放
                                var target = MapObject.TargetObject != null && GameScene.Game.CanAttackTarget(MapObject.TargetObject) 
                                    ? MapObject.TargetObject 
                                    : GameScene.Game.MouseObject;
                                GameScene.Game.UseMagic(MagicType.SeismicSlam, target);
                            }
                        }
                    }

                    // 还原原始实现：半月/十方只看战斗状态和朝向扇形内的可攻击格，
                    // 不再额外要求 CountNearbyEnemies>0。该计数会把斜向/隔墙的怪算漏，
                    // 导致明明贴脸却不出刀。
                    if ((Config.自动半月弯刀 || Config.自动十方斩) && IsInCombat(4))
                    {
                        int halfCount = 0;
                        int surgeCount = 0;
                        var scene = GameScene.Game;
                        if (CanAttack(Functions.Move(scene.User.CurrentLocation, scene.User.Direction)))
                            halfCount++;

                        if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, -1))))
                            halfCount++;

                        if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 1))))
                            halfCount++;

                        if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 2))))
                            halfCount++;

                        if (Config.自动十方斩)
                        {
                            if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 3))))
                                surgeCount++;

                            if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 4))))
                                surgeCount++;

                            if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 5))))
                                surgeCount++;

                            if (CanAttack(Functions.Move(scene.User.CurrentLocation, Functions.ShiftDirection(scene.User.Direction, 6))))
                                surgeCount++;
                        }

                        if (Config.自动十方斩 && surgeCount >= 3)
                        {
                            if (!scene.User.CanDestructiveBlow)
                                GameScene.Game.UseMagic(MagicType.DestructiveSurge);
                            else if (scene.User.CanThrusting)
                                GameScene.Game.UseMagic(MagicType.Thrusting);
                        }
                        else
                        {
                            if (scene.User.CanDestructiveBlow)
                                GameScene.Game.UseMagic(MagicType.DestructiveSurge);
                            else if (Config.自动半月弯刀 && halfCount >= 3)
                            {
                                if (!scene.User.CanHalfMoon)
                                    GameScene.Game.UseMagic(MagicType.HalfMoon);
                                else if (scene.User.CanThrusting)
                                    GameScene.Game.UseMagic(MagicType.Thrusting);
                            }
                            else
                            {
                                if (scene.User.CanHalfMoon)
                                    GameScene.Game.UseMagic(MagicType.HalfMoon);
                                else if (!scene.User.CanThrusting)
                                    GameScene.Game.UseMagic(MagicType.Thrusting);
                            }
                        }
                    }

                    break;
                case MirClass.Wizard:
                    // 三选一自动盾：护身法盾(2) > 魔光盾(1) > 魔法盾(0)，选中的没学就自动降到下一档
                    if (Config.自动魔法盾)
                    {
                        MagicType shieldMagic;
                        BuffType shieldBuff;

                        if (Config.自动盾选择 >= 2 && GameScene.Game.GetMagic(MagicType.SuperiorMagicShield) != null)
                        {
                            shieldMagic = MagicType.SuperiorMagicShield;
                            shieldBuff = BuffType.SuperiorMagicShield;
                        }
                        else if (Config.自动盾选择 >= 1 && GameScene.Game.GetMagic(MagicType.ShieldOfPreservation) != null)
                        {
                            shieldMagic = MagicType.ShieldOfPreservation;
                            shieldBuff = BuffType.ShieldOfPreservation;
                        }
                        else
                        {
                            shieldMagic = MagicType.MagicShield;
                            shieldBuff = BuffType.MagicShield;
                        }

                        if (TryBuff(shieldMagic, shieldBuff)) return;
                    }

                    // 焚魂魔功(234)：以血换法术伤害，自动保持嗜血 buff
                    if (Config.自动焚魂魔功 && TryBuff(MagicType.RetrogressionOfEnergy, BuffType.BloodLust)) return;

                    // 神力爆发(128)：法师终极爆发 buff，自动保持
                    if (Config.自动神力爆发法师 && TryBuff(MagicType.DivinePower, (BuffType)604)) return;

                    if (Config.自动凝血 && TryBuff(MagicType.Renounce, BuffType.Renounce)) return;

                    if (Config.自动天打雷劈 && TryBuff(MagicType.JudgementOfHeaven, BuffType.JudgementOfHeaven)) return;

                    //if (Config.自动魔光盾 && GameScene.Game.User.Buffs.All(x => x.Type != BuffType.ShieldOfPreservation))
                    //    GameScene.Game.UseMagic(MagicType.ShieldOfPreservation);

                    if (Config.自动法师连续技能
                    && GameScene.Game.LastMagic != null
                    && (GameScene.Game.CanAttackTarget(GameScene.Game.LastTarget)
                    || GameScene.Game.CanAttackTarget(GameScene.Game.MouseObject)))
                    {
                        var target = GameScene.Game.CanAttackTarget(GameScene.Game.LastTarget) ? GameScene.Game.LastTarget : GameScene.Game.MouseObject;
                        if (!Functions.InRange(GameScene.Game.User.CurrentLocation, target.CurrentLocation, Globals.MagicRange)) break;

                        var helpper = GameScene.Game.GetMagicHelpper(GameScene.Game.LastMagic.Magic);

                        if (helpper == null) break;

                        if (!helpper.LockMonster && target.Race == ObjectType.Monster) break;
                        if (!helpper.LockPlayer && target.Race == ObjectType.Player) break;

                        switch (GameScene.Game.LastMagic.Magic)
                        {
                            case MagicType.FireBall:
                            case MagicType.LightningBall:
                            case MagicType.IceBolt:
                            case MagicType.GustBlast:
                            case MagicType.ElectricShock:
                            case MagicType.AdamantineFireBall:
                            case MagicType.ThunderBolt:
                            case MagicType.IceBlades:
                            case MagicType.Cyclone:
                            case MagicType.ScortchedEarth:
                            case MagicType.LightningBeam:
                            case MagicType.FrozenEarth:
                            case MagicType.BlowEarth:
                            case MagicType.ExpelUndead:
                            case MagicType.FireStorm:
                            case MagicType.LightningWave:
                            case MagicType.IceStorm:
                            case MagicType.DragonTornado:
                            case MagicType.GreaterFrozenEarth:
                            case MagicType.ChainLightning:
                            case MagicType.MeteorShower:
                            case MagicType.Asteroid:
                                GameScene.Game.UseMagic(GameScene.Game.LastMagic.Magic);
                                break;
                        }
                    }
                    break;

                case MirClass.Taoist:
                    AutoHealing();

                    // 自动召唤宝宝：只召自身已学会的最强两只（大圣→炎魔→超强骷髅→神兽→骷髅），
                    // 已存在的同类直接跳过，最多同时保留两只。
                    if (Config.自动召唤宝宝)
                    {
                        int ownPets = CountOwnPets();
                        if (ownPets < 2)
                        {
                            var learned = new List<MagicType>();
                            foreach (MagicType summon in new[]
                            {
                                MagicType.Zhaohuandashen,       // 343 大圣召唤术
                                MagicType.SummonDemonicCreature,// 336 炎魔召唤术
                                MagicType.SummonJinSkeleton,    // 334 超强召唤骷髅
                                MagicType.SummonShinsu,         // 333 召唤神兽
                                MagicType.SummonSkeleton        // 332 召唤骷髅
                            })
                            {
                                if (GameScene.Game.GetMagic(summon) != null)
                                    learned.Add(summon);
                            }

                            foreach (MagicType summon in learned.Take(2))
                            {
                                if (HasOwnPetOfSummon(summon))
                                {
                                    if (_pendingSummon == summon)
                                        _pendingSummon = (MagicType)0;
                                    continue;
                                }

                                // 刚召过同一只，给服务器/客户端 3 秒同步时间，避免反复召回重刷。
                                if (_pendingSummon == summon && CEnvir.Now < _pendingSummonUntil)
                                    continue;

                                if (TryMagicOn(summon, GameScene.Game.User))
                                {
                                    _pendingSummon = summon;
                                    _pendingSummonUntil = CEnvir.Now.AddSeconds(3);
                                    return;
                                }
                            }
                        }
                    }

                    if (Config.自动阴阳盾 && TryBuff(MagicType.CelestialLight, BuffType.CelestialLight)) return;

                    // 神灵守护(325)：自身 AC/MR 强化，自动保持
                    if (Config.自动神灵守护 && TryBuff(MagicType.DragonBreath, BuffType.Resilience, GameScene.Game.User)) return;

                    // 苍龙护体(127)：道士自身/友方攻击强化，自动给自己保持
                    if (Config.自动苍龙护体 && TryBuff(MagicType.Tianmofuti, BuffType.Tianmofuti, GameScene.Game.User)) return;

                    // 道力魔盾(242)：道士版护身法盾，自动保持
                    if (Config.自动道力魔盾 && TryBuff(MagicType.SuperiorMagicShield, BuffType.SuperiorMagicShield)) return;

                    // 神力爆发(128)：道士终极爆发 buff，自动保持
                    if (Config.自动神力爆发道士 && TryBuff(MagicType.DivinePower, (BuffType)604)) return;

                    if (Config.自动强魔震法 && TryBuff(MagicType.ElementalSuperiority, BuffType.ElementalSuperiority, GameScene.Game.User)) return;

                    if (Config.有宠物时自动移花接玉 && GameScene.Game.User.Buffs.All(x => x.Type != BuffType.StrengthOfFaith))
                    {
                        var faith = GameScene.Game.GetMagic(MagicType.StrengthOfFaith);
                        if (faith != null && CEnvir.Now >= faith.NextCast)
                        {
                            foreach (MapObject ob in GameScene.Game.MapControl.Objects)
                            {
                                if (!(ob is MonsterObject mon) || mon.Dead || mon.PetOwner != GameScene.Game.User.Name) continue;
                                if (mon.CompanionObject != null) continue;

                                GameScene.Game.UseMagic(MagicType.StrengthOfFaith);
                                return;
                            }
                        }
                    }

                    if (Config.自动吸星大法 && TryBuff(MagicType.LifeSteal, BuffType.LifeSteal)) return;

                    if (Config.自动施放幽灵盾 && TryBuff(MagicType.MagicResistance, BuffType.MagicResistance, GameScene.Game.User)) return;

                    if (Config.自动施放神圣战甲术 && TryBuff(MagicType.Resilience, BuffType.Resilience, GameScene.Game.User)) return;

                    if (Config.开始挂机)
                        if (GameScene.Game.AutoPoison())
                            return;

                    if (Config.自动施放幽灵盾 || Config.自动给宠物施放猛虎强势 || Config.自动施放神圣战甲术)
                    {
                        foreach (MapObject ob in GameScene.Game.MapControl.Objects)
                        {
                            if (!(ob is MonsterObject mon) || mon.Dead || mon.PetOwner != GameScene.Game.User.Name) continue;
                            if (mon.CompanionObject != null) continue;
                            if (!Functions.InRange(GameScene.Game.User.CurrentLocation, mon.CurrentLocation, Globals.MagicRange)) continue;

                            // don't buff pets immediately after summon, give them 3 seconds to stabilize
                            if (mon.SummonedTime != DateTime.MinValue && CEnvir.Now < mon.SummonedTime.AddSeconds(4)) continue;

                            if (Config.自动施放幽灵盾 && mon.VisibleBuffs.All(x => x != BuffType.MagicResistance)
                                && TryMagicOn(MagicType.MagicResistance, ob)) return;

                            if (Config.自动施放神圣战甲术 && mon.VisibleBuffs.All(x => x != BuffType.Resilience)
                                && TryMagicOn(MagicType.Resilience, ob)) return;

                            if (Config.自动给宠物施放猛虎强势 && mon.VisibleBuffs.All(x => x != BuffType.BloodLust)
                                && TryMagicOn(MagicType.BloodLust, ob)) return;
                        }
                    }

                    if (GameScene.Game.User.Buffs.Any(x => x.Type == BuffType.Transparency || x.Type == BuffType.Invisibility))
                        return;

                    if (Config.自动道士连续技能
                    && GameScene.Game.LastMagic != null
                    && (GameScene.Game.CanAttackTarget(GameScene.Game.LastTarget)
                    || GameScene.Game.CanAttackTarget(GameScene.Game.MouseObject)))
                    {
                        var target = GameScene.Game.CanAttackTarget(GameScene.Game.LastTarget) ? GameScene.Game.LastTarget : GameScene.Game.MouseObject;
                        if (!Functions.InRange(GameScene.Game.User.CurrentLocation, target.CurrentLocation, Globals.MagicRange)) break;
                        
                        var helpper = GameScene.Game.GetMagicHelpper(GameScene.Game.LastMagic.Magic);

                        if (helpper == null) break;

                        if (!helpper.LockMonster && target.Race == ObjectType.Monster) break;
                        if (!helpper.LockPlayer && target.Race == ObjectType.Player) break;

                        switch (GameScene.Game.LastMagic.Magic)
                        {
                            case MagicType.Heal:
                            case MagicType.ExplosiveTalisman:
                            case MagicType.EvilSlayer:
                            case MagicType.GreaterEvilSlayer:
                            //case MagicType.MassHeal:
                            case MagicType.ImprovedExplosiveTalisman:
                                GameScene.Game.UseMagic(GameScene.Game.LastMagic.Magic);
                                break;
                        }
                    }
                    break;

                case MirClass.Assassin:
                    // 风之闪避、风之守护：技能没学/冷却/MP 不够时不再卡住（同战士剑法的老问题）
                    if (Config.自动风之闪避 && TryBuff(MagicType.Evasion, BuffType.Evasion)) return;

                    if (Config.自动风之守护 && TryBuff(MagicType.RagingWind, BuffType.RagingWind)) return;

                    // 激励(441)：自身暴击/减伤 buff，自动保持
                    if (Config.自动激励 && TryBuff(MagicType.Concentration, BuffType.Concentration)) return;

                    // 神力爆发(128)：刺客终极爆发 buff，自动保持
                    if (Config.自动神力爆发刺客 && TryBuff(MagicType.DivinePower, (BuffType)604)) return;

                    if (IsInCombat())
                    {
                        // 一闪(434)：正前方 2~3 格直线攻击；必须有点选的攻击目标才放，
                        // 不再用“周围 3 格有怪”代替目标判定，避免朝空方向空挥。
                        if (Config.自动一闪 && HasCurrentTarget() != null && TryMagicOn(MagicType.FlashOfLight, null)) return;

                        // 心机一转(423)：必须选中可攻击目标，给对方挂撕裂增伤
                        if (Config.自动心机一转)
                        {
                            MapObject target = MapObject.TargetObject != null && GameScene.Game.CanAttackTarget(MapObject.TargetObject)
                                ? MapObject.TargetObject
                                : MapObject.MouseObject;
                            if (target != null && GameScene.Game.CanAttackTarget(target)
                                && TryMagicOn(MagicType.ChangeOfSeasons, target)) return;
                        }
                    }

                    break;
            }
        }
        private void AutoHealing()
        {
            //生命值低于一半时施展秒影后持续用群疗或治愈术直至恢复血量
            // 如果临时暂停挂机，则血量恢复到50以上恢复挂机
            if (_pausedAutoHangupForHeal)
            {
                if ((double)GameScene.Game.User.CurrentHP > (double)GameScene.Game.User.Stats[Stat.Health] * 0.5)
                {
                    Config.开始挂机 = true; // 恢复挂机，仅在暂停的情况下恢复
                    // ！ 修复：同步 UI 复选框状态，避免用户看到复选框勾选但实际未挂机
                    if (Helper?.AndroidPlayer != null) Helper.AndroidPlayer.Checked = true;
                    _pausedAutoHangupForHeal = false;
                }
            }
            if (Config.自动施展秒影恢复血量)
            {
                bool userDangers = GameScene.Game.User.CurrentHP < GameScene.Game.User.Stats[Stat.Health] / 2;
                MapObject target = null;

                if (userDangers) target = GameScene.Game.User;
                else
                {
                    List<MonsterObject> list = new List<MonsterObject>();
                    foreach (var ob in GameScene.Game.MapControl.Objects)
                    {
                        if (ob is MonsterObject mon && !mon.Dead && mon.PetOwner == GameScene.Game.User.Name && mon.CompanionObject == null)
                        {
                            if (!GameScene.Game.DataDictionary.TryGetValue(mon.ObjectID, out var monData)) continue;
                            if (monData.Health > 0 && monData.Health < monData.MaxHealth / 2)
                            {
                                target = mon;
                                break;
                            }
                        }
                    }
                }

                if (target == null) return;

                // 如果目标是自己且生命低于50%，临时暂停挂机
                if (target == GameScene.Game.User)
                {
                    double hpRatio = (double)GameScene.Game.User.CurrentHP / (double)GameScene.Game.User.Stats[Stat.Health];
                    if (hpRatio < 0.5 && !_pausedAutoHangupForHeal)
                    {
                        if (Config.开始挂机)
                        {
                            // 挂机暂停
                            GameScene.Game.ReceiveChat("血量低于50，隐身治疗，并暂停挂机（强制停止行为）", MessageType.Hint);
                            Config.开始挂机 = false;
                            // ！ 修复：同步 UI 复选框状态，避免用户看到复选框勾选但实际已暂停
                            if (Helper?.AndroidPlayer != null) Helper.AndroidPlayer.Checked = false;
                            _pausedAutoHangupForHeal = true;
                            // 强制清理当前目标、寻路与动作队列，立即停止移动/攻击
                            PerformHardPause();
                        }
                    }
                }

                if (GameScene.Game.User.Buffs.All(x => x.Type != BuffType.Transparency))
                {
                    var invisibleMagic = GameScene.Game.GetMagic(MagicType.Transparency);
                    if (invisibleMagic != null)
                    {
                        GameScene.Game.UseMagic(MagicType.Transparency, null);
                        return;
                    }
                }
                else if ((target == GameScene.Game.User && GameScene.Game.User.Buffs.All(x => x.Type != BuffType.Heal)) || target != GameScene.Game.User)
                {
                    var healMagic = GameScene.Game.GetMagic(MagicType.MassHeal);
                    if (healMagic != null)
                    {
                        GameScene.Game.UseMagic(MagicType.MassHeal, target);
                        return;
                    }

                    healMagic = GameScene.Game.GetMagic(MagicType.Heal);
                    if (healMagic != null)
                        GameScene.Game.UseMagic(MagicType.Heal, target);

                    return;
                }
            }
        }

        // 强制停止玩家所有自动行为：清除目标、取消寻路、清空动作队列并设置站立动作
        private void PerformHardPause()
        {
            try
            {
                // 清除目标相关引用
                MapObject.TargetObject = null;
                MapObject.MouseObject = null;
                MapObject.MagicObject = null;

                // 取消自动寻路并清空当前路径
                if (GameScene.Game?.MapControl != null)
                {
                    GameScene.Game.MapControl.AutoPath = false;
                    GameScene.Game.MapControl.CurrentPath = null;
                }

                // 清空玩家客户端动作队列并强制站立
                if (MapObject.User != null)
                {
                    MapObject.User.ActionQueue.Clear();
                    // 重置下次动作时间，防止短时间内再次触发移动
                    MapObject.User.NextActionTime = CEnvir.Now;
                    MapObject.User.SetAction(new ObjectAction(MirAction.Standing, MapObject.User.Direction, MapObject.User.CurrentLocation));
                }

                GameScene.Game.ReceiveChat("已强制停止挂机行为：目标/路径/动作队列已清除。", MessageType.Hint);
            }
            catch (Exception ex)
            {
                // 保守处理，避免因未预见的空引用导致循环错误
                CEnvir.SaveError(ex.ToString());
            }
        }
        public bool CanAttack(Point pi)
        {
            var scene = GameScene.Game;
            if (pi.X < 0 || pi.X >= scene.MapControl.Width || pi.Y < 0 || pi.Y >= scene.MapControl.Height)
                return false;

            if (GameScene.Game.MapControl.Cells[pi.X, pi.Y].Objects != null)
                foreach (var ob in GameScene.Game.MapControl.Cells[pi.X, pi.Y].Objects)
                    if (scene.CanAttackTarget(ob))
                        return true;

            return false;
        }

        /// <summary>
        /// 统计身边 range 格内可攻击目标数量（君临步「被围困」判定用）
        /// </summary>
        public int CountNearbyEnemies(int range)
        {
            var scene = GameScene.Game;
            if (scene?.User == null) return 0;

            int count = 0;
            foreach (MapObject ob in scene.MapControl.Objects)
            {
                if (ob == null || ob.Dead || ob == scene.User) continue;
                if (!Functions.InRange(ob.CurrentLocation, scene.User.CurrentLocation, range)) continue;
                if (!scene.CanAttackTarget(ob)) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 统计当前属于自己的宝宝数量（道士自动召唤用）
        /// </summary>
        public int CountOwnPets()
        {
            var scene = GameScene.Game;
            if (scene?.User == null) return 0;

            int count = 0;
            foreach (MapObject ob in scene.MapControl.Objects)
            {
                if (!(ob is MonsterObject mon) || mon.Dead) continue;
                if (mon.CompanionObject != null) continue; // 小伙伴不算战斗宝宝
                if (mon.PetOwner != scene.User.Name) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 判断身上是否已有该召唤技能对应的宝宝。按怪物原始名匹配，
        /// 小伙伴改名后仍用 MonsterInfo.MonsterName 判断，不会误判。
        /// </summary>
        public bool HasOwnPetOfSummon(MagicType summon)
        {
            var scene = GameScene.Game;
            if (scene?.User == null) return false;

            foreach (MapObject ob in scene.MapControl.Objects)
            {
                if (!(ob is MonsterObject mon) || mon.Dead) continue;
                if (mon.CompanionObject != null) continue; // 小伙伴不算战斗宝宝
                if (mon.PetOwner != scene.User.Name) continue;

                string name = mon.MonsterInfo?.MonsterName ?? mon.Name ?? string.Empty;

                switch (summon)
                {
                    case MagicType.Zhaohuandashen:
                        if (name.Contains("大圣") || name.Contains("齐天")) return true;
                        break;
                    case MagicType.SummonDemonicCreature:
                        if (name.Contains("炎魔")) return true;
                        break;
                    case MagicType.SummonJinSkeleton:
                        if (name.Contains("超强骷髅")) return true;
                        break;
                    case MagicType.SummonShinsu:
                        if (name.Contains("神兽")) return true;
                        break;
                    case MagicType.SummonSkeleton:
                        if (name == "骷髅") return true;
                        break;
                }
            }

            return false;
        }

        /// <summary>
        /// 检查玩家是否在战斗状态
        /// </summary>
        /// <param name="seconds">战斗状态持续秒数，默认2秒</param>
        /// <returns>如果在战斗状态返回true</returns>
        public bool IsInCombat(int seconds = 2)
        {
            return CEnvir.Now < GameScene.Game.User.CombatTime.AddSeconds(seconds);
        }

        /// <summary>
        /// 检查是否有当前目标（鼠标悬停目标或锁定目标）并返回距离
        /// </summary>
        /// <returns>如果有可攻击的目标返回距离，否则返回null</returns>
        public int? HasCurrentTarget()
        {
            var scene = GameScene.Game;
            MapObject target = null;
            
            // 优先检查锁定目标
            if (MapObject.TargetObject != null && scene.CanAttackTarget(MapObject.TargetObject))
                target = MapObject.TargetObject;
            // 其次检查鼠标悬停目标
            else if (scene.MouseObject != null && scene.CanAttackTarget(scene.MouseObject))
                target = scene.MouseObject;
            
            if (target != null)
            {
                // 返回与目标的距离
                return Functions.Distance(scene.User.CurrentLocation, target.CurrentLocation);
            }
            
            return null;
        }

        public void UpdateAutoAssist()
        {
            // 充能剑法优先：不受安全区/战斗状态限制，勾了就一直维持
            AutoChargeSword();

            CastFourFlowers();

            if (Config.在安全处有效)
                AutoSkills();
            else if (!Config.在安全处有效 && !MapObject.User.InSafeZone)
                AutoSkills();

            if (Config.快速自动拾取)
                PickupItems();

            if (Config.自动关组)
            {
                if (GameScene.Game.GroupBox.AllowGroup)
                    CEnvir.Enqueue(new GroupSwitch { Allow = !GameScene.Game.GroupBox.AllowGroup });
            }

            if (Config.是否开启随机保护)
            {
                float num = (float)Config.血量剩下百分之多少时自动随机 / 100f;
                if ((double)GameScene.Game.User.CurrentHP < (double)GameScene.Game.User.Stats[Stat.Health] * (double)num && CEnvir.Now > _ProtectTime)
                {
                    DXItemCell dxItemCell = FindInventoryCellByName("随机传送卷");
                    if (dxItemCell != null && dxItemCell.UseItem())
                        _ProtectTime = CEnvir.Now.AddSeconds(5.0);
                }
            }
            if (Config.是否开启回城保护)
            {
                float num = (float)Config.血量剩下百分之多少时自动回城 / 100f;
                if ((double)GameScene.Game.User.CurrentHP < (double)GameScene.Game.User.Stats[Stat.Health] * (double)num)
                {
                    DXItemCell dxItemCell = FindInventoryCellByName("回城卷");
                    if (dxItemCell != null && dxItemCell.UseItem())
                        Config.是否开启回城保护 = false;
                }
            }

            if (Config.自动学习技能书 && CEnvir.Now > GameScene.Game.UseItemTime && MapObject.User.Horse == HorseType.None)
            {
                if (!_AutoUseBook(GameScene.Game.InventoryBox.Grid.Grid))
                    _AutoUseBook(GameScene.Game.CompanionBox.InventoryGrid.Grid);
            }

            if (!Config.开始挂机)
                return;

            if (GameScene.Game.User.Dead && Config.死亡回城 && CEnvir.Now > _lastTownReviveTime)
            {
                // ！ 修复：3秒节流，避免死亡期间每帧发 TownRevive 包
                CEnvir.Enqueue(new TownRevive());
                _lastTownReviveTime = CEnvir.Now.AddSeconds(3.0);
            }

            if (Config.是否开启每间隔自动随机 && CEnvir.Now > _ProtectTime)
            {
                DXItemCell dxItemCell = FindInventoryCellByName("随机传送卷");
                if (dxItemCell != null && dxItemCell.UseItem())
                    _ProtectTime = CEnvir.Now.AddSeconds((double)Config.隔多少秒自动随机一次);
            }


            if (Config.是否开启指定时间无经验或者未杀死目标自动随机)
                Helper.ExpAutoRandoms();
        }
        private bool _AutoUseBook(DXItemCell[] grid)
        {

            foreach (var cell in grid)
                if (cell?.Item?.Info != null && !cell.Locked && cell.Item.Info.ItemType == ItemType.Book && GameScene.Game.CanUseItem(cell.Item))
                {
                    GameScene.Game.UseItemTime = CEnvir.Now.AddMilliseconds(500);
                    cell.Locked = true;
                    CEnvir.Enqueue(new C.ItemUse { Link = new CellLinkInfo { GridType = cell.GridType, Slot = cell.Slot, Count = 1 } });
                    return true;
                }

            return false;
        }
        public void UserChanged()
        {
            Magic.UpdateMagic();
            Helper.UpdateMagic();
        }

        public void ReceiveChat(string message, MessageType type)
        {
            if (type != MessageType.WhisperIn && MessageType.GMWhisperIn != type)
                return;
            string text = Answering?.CombAutoReplayText?.SelectedLabel?.Text;
            if (text != null)
            {
                string[] strArray = message.Split(new char[2]
                {
          '=',
          '>'
                });
                if (strArray.Length == 0)
                    return;
                CEnvir.Enqueue((Packet)new Chat()
                {
                    Text = ("/" + strArray[0] + " " + text)
                });
            }
        }
        private static string RoleAssistPath()
        {
            string desc = CEnvir.LogonCharacterDesc;
            if (string.IsNullOrEmpty(desc)) return null;
            return "./" + desc + "-Assist.ini";
        }

        // C165：把老版「三档序号」映射成新位组合：1→极品 2→极品+高级 3→极品+高级+稀世
        private static int LegacyGradeToFlags(int grade)
        {
            switch (grade)
            {
                case 1: return PickBitJipin;
                case 2: return PickBitJipin | PickBitSuperior;
                case 3: return PickBitJipin | PickBitSuperior | PickBitElite;
                default: return 0;
            }
        }

        // C165：写回老字段时给个最近的等价序号（老客户端回滚后仍能捡到主要品类）
        private static int FlagsToLegacyGrade(int flags)
        {
            if (flags <= 0) return 0;
            if ((flags & (PickBitSuperior | PickBitElite)) == (PickBitSuperior | PickBitElite)) return 3;
            if ((flags & PickBitSuperior) != 0) return 2;
            return 1;
        }

        private static void LoadRolePremium()
        {
            _pickGrade = 0;
            _noPickFragment = false;

            int flagsNew = -1;      // PickFlags=（C165 新字段，优先）
            int flagsLegacy = -1;   // PickGrade=（老序号字段）
            int cFlagsNew = -1;     // CompanionPickFlags=
            int cFlagsLegacy = -1;  // CompanionPickGrade=
            bool premiumOld = false;
            try
            {
                string path = RoleAssistPath();
                if (path == null || !File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path);
                bool inSec = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[")) { inSec = (t == "[BigPatch]"); }
                    else if (inSec && t.StartsWith("PickFlags="))
                    {
                        int g;
                        if (int.TryParse(t.Substring("PickFlags=".Length).Trim(), out g))
                            flagsNew = (g < 0 || g > 7) ? -1 : g;
                    }
                    else if (inSec && t.StartsWith("PickGrade="))
                    {
                        int g;
                        if (int.TryParse(t.Substring("PickGrade=".Length).Trim(), out g))
                            flagsLegacy = (g < 0 || g > 3) ? -1 : g;
                    }
                    else if (inSec && t.StartsWith("NoPickFragment="))
                    {
                        _noPickFragment = (t.Substring("NoPickFragment=".Length).Trim() == "1");
                    }
                    else if (inSec && t.StartsWith("CompanionPickFlags="))
                    {
                        int cg;
                        if (int.TryParse(t.Substring("CompanionPickFlags=".Length).Trim(), out cg))
                            cFlagsNew = (cg < 0 || cg > 7) ? -1 : cg;
                    }
                    else if (inSec && t.StartsWith("CompanionPickGrade="))
                    {
                        int cg;
                        if (int.TryParse(t.Substring("CompanionPickGrade=".Length).Trim(), out cg))
                            cFlagsLegacy = (cg < -1 || cg > 3) ? -1 : cg;
                    }
                    else if (inSec && t.StartsWith("CompanionNoPart="))
                    {
                        _companionNoPart = (t.Substring("CompanionNoPart=".Length).Trim() == "1");
                    }
                    // 兼容旧版：PremiumPickOnly=1 等价于「极品 + 高级」
                    else if (inSec && t.StartsWith("PremiumPickOnly="))
                    {
                        premiumOld = (t.Substring("PremiumPickOnly=".Length).Trim() == "1");
                    }
                }

                if (flagsNew >= 0) _pickGrade = flagsNew;
                else if (flagsLegacy > 0) _pickGrade = LegacyGradeToFlags(flagsLegacy);
                else if (premiumOld) _pickGrade = PickBitJipin | PickBitSuperior;
                else _pickGrade = 0;

                if (cFlagsNew >= 0) _companionPickGrade = cFlagsNew;
                else if (cFlagsLegacy > 0) _companionPickGrade = LegacyGradeToFlags(cFlagsLegacy);
                else _companionPickGrade = cFlagsLegacy; // 0=显式关闭 -1=跟随人物
            }
            catch { }
        }

        private static void SaveRolePremium(int grade)
        {
            try
            {
                string path = RoleAssistPath();
                if (path == null) return;
                using (StreamWriter sw = new StreamWriter(path))
                {
                    sw.WriteLine("[BigPatch]");
                    sw.WriteLine("PickFlags=" + grade);
                    sw.WriteLine("PickGrade=" + FlagsToLegacyGrade(grade));
                    sw.WriteLine("NoPickFragment=" + (_noPickFragment ? "1" : "0"));
                    // 旧字段继续写，回滚到旧版时仍能读到「开启」状态
                    sw.WriteLine("PremiumPickOnly=" + (grade > 0 ? "1" : "0"));
                    sw.WriteLine("CompanionPickFlags=" + _companionPickGrade);
                    sw.WriteLine("CompanionPickGrade=" + (_companionPickGrade < 0 ? -1 : FlagsToLegacyGrade(_companionPickGrade)));
                    sw.WriteLine("CompanionNoPart=" + (_companionNoPart ? "1" : "0"));
                }
            }
            catch { }
        }

        /// <summary>3.0.0.106-C15：伙伴捡取档位落盘（复用同一份角色 ini，不动人物档位）。</summary>
        public static void SaveCompanionPickGrade(int grade)
        {
            if (grade < -1) grade = -1;
            if (grade > 7) grade = 7;

            _companionPickGrade = grade;

            SaveRolePremium(_pickGrade);
        }

        /// <summary>3.0.0.106-C20：伙伴「不捡碎片」开关落盘（同一份角色 ini）。</summary>
        public static void SaveCompanionNoPart(bool noPart)
        {
            _companionNoPart = noPart;

            SaveRolePremium(_pickGrade);
        }

        /// 三档捡取判定（C165 起三个选项互不干涉，flags 是位组合）：
        /// 1=极品（带随机附加属性，不分品阶）；2=白板高级(Superior)；4=白板稀世(Elite)。
        /// 「捡稀世」只包含稀世，不再连带把白板高级一起捡进来。
        private bool PassPickGrade(ItemObject item, int flags)
        {
            if (flags <= 0) return false;
            if (item == null || item.Item == null || item.Item.Info == null) return false;
            ItemInfo info = item.Item.Info;

            // 装备碎片：沿用旧「只捡极品」口径视为可捡，否则材料类永远捡不到。
            // 3.0.0.63：勾了「不捡任何碎片」时这里也要一起否掉，不能靠下游单独拦。
            if (info.Effect == ItemEffect.ItemPart) return !_noPickFragment;

            // 技能书没有随机附加属性，按品阶听各自的勾选：稀世书要 4、高级书要 2
            if (info.ItemType == ItemType.Book)
            {
                if (info.Rarity == Rarity.Elite) return (flags & PickBitElite) != 0;
                if (info.Rarity == Rarity.Superior) return (flags & PickBitSuperior) != 0;
                return false;
            }

            bool hasStats = item.Item.AddedStats != null && item.Item.AddedStats.Count > 0;

            // 白板/带词条分开判：勾了对应品阶就捡该品阶全部（含带词条的）；
            // 「极品」这一项只放行带随机附加属性的，不分品阶。
            if (info.Rarity == Rarity.Elite)
                return (flags & PickBitElite) != 0 || ((flags & PickBitJipin) != 0 && hasStats);
            if (info.Rarity == Rarity.Superior)
                return (flags & PickBitSuperior) != 0 || ((flags & PickBitJipin) != 0 && hasStats);

            // 普通品阶：只有勾「极品」且带附加属性才捡
            return (flags & PickBitJipin) != 0 && hasStats;
        }

        /// <summary>3.0.0.56：能出极品词条的装备类型，与后台「极品属性」页 QualityRules 的 ItemType 集合一致。</summary>
        private static bool IsQualityGear(ItemType type)
        {
            switch (type)
            {
                case ItemType.Weapon:
                case ItemType.Armour:
                case ItemType.Helmet:
                case ItemType.Necklace:
                case ItemType.Bracelet:
                case ItemType.Ring:
                case ItemType.Shoes:
                case ItemType.Shield:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 3.0.0.57：档位诊断日志。3.0.0.56 是每 500ms 对每件被拦装备各写一次盘（同步 IO + 杀软扫描），
        /// 怪物爆一地装备时主线程每半秒开合上百次文件，直接把客户端卡死。
        /// 改为：同一件物品只记一次（按 ObjectID 去重）+ 内存缓冲，2 秒或 200 行落一次盘。
        /// </summary>
        private static readonly HashSet<uint> _pickGradeLogged = new HashSet<uint>();
        private static readonly List<string> _pickGradeBuffer = new List<string>();
        private static DateTime _pickGradeFlushTime = DateTime.MinValue;

        private static void PickGradeLog(ItemObject item, bool listPick, string result)
        {
            try
            {
                if (!_pickGradeLogged.Add(item.ObjectID)) return;
                if (_pickGradeLogged.Count > 8192) _pickGradeLogged.Clear();

                _pickGradeBuffer.Add(string.Format("{0:MM-dd HH:mm:ss} | {1} | {2} | {3} | add={4} | list={5} | grade={6} | {7}",
                    DateTime.Now,
                    item.Item.Info.ItemName,
                    item.Item.Info.ItemType,
                    item.Item.Info.Rarity,
                    item.Item.AddedStats == null ? 0 : item.Item.AddedStats.Count,
                    listPick, _pickGrade, result));

                DateTime now = DateTime.Now;
                if (_pickGradeBuffer.Count < 200 && (now - _pickGradeFlushTime).TotalSeconds < 2.0) return;

                _pickGradeFlushTime = now;
                FlushPickGradeLog();
            }
            catch { }
        }

        private static void FlushPickGradeLog()
        {
            if (_pickGradeBuffer.Count == 0) return;

            try
            {
                string path = "./PickGrade.log";
                if (File.Exists(path) && new FileInfo(path).Length > 96 * 1024)
                    File.Delete(path);

                File.AppendAllText(path, string.Join("\r\n", _pickGradeBuffer) + "\r\n");
            }
            catch { }
            finally
            {
                _pickGradeBuffer.Clear();
            }
        }

        public bool NeedPick(ItemInfo item)
        {
            // 3.0.0.63：勾了「不捡任何碎片」→ 自动挂机连"走过去捡"都不发起（手动点击捡不受影响）
            if (_noPickFragment && item != null && item.Effect == ItemEffect.ItemPart)
                return false;

            if (AutoPick.ItemFilter.dictItems.TryGetValue(item.Index, out var info))
                return info.pick || info.picks;

            return false;
        }
        public bool PickupItems()
        {
            AutoPick?.SycFilters(false);
            bool flag = false;
            if (AutoPick != null && !GameScene.Game.Observer && (!GameScene.Game.User.Dead && !(CEnvir.Now < GameScene.Game.PickUpTime)))
            {
                GameScene.Game.PickUpTime = CEnvir.Now.AddMilliseconds(500.0);
                int stat = GameScene.Game.User.Stats[Stat.PickUpRadius];
                int x = GameScene.Game.User.CurrentLocation.X;
                int y = GameScene.Game.User.CurrentLocation.Y;

                List<PickItemInfo> user_items = new List<PickItemInfo>();
                List<PickItemInfo> compain_items = new List<PickItemInfo>();

                for (int index1 = 0; index1 <= stat; ++index1)
                {
                    for (int index2 = y - index1; index2 <= y + index1; ++index2)
                    {
                        if (index2 >= 0)
                        {
                            if (index2 < GameScene.Game.MapControl.Height)
                            {
                                int index3 = x - index1;
                                while (index3 <= x + index1)
                                {
                                    if (index3 >= 0)
                                    {
                                        if (index3 < GameScene.Game.MapControl.Width)
                                        {
                                            Cell cell = GameScene.Game.MapControl.Cells[index3, index2];
                                            if (cell?.Objects != null)
                                            {
                                                foreach (MapObject mapObject in cell.Objects)
                                                {
                                                    if (mapObject.Race == ObjectType.Item)
                                                    {
                                                        ItemObject itemObject = (ItemObject)mapObject;
                                                        if (IsSelfDropped(itemObject.Item.Index)) continue;
                                                        string str = itemObject.Item.Info.ItemName;
                                                        int num = itemObject.Item.Info.Index;

                                                        if (itemObject.Item.Info.Effect == ItemEffect.Gold)
                                                        {
                                                            if (itemObject.Item.Count + GameScene.Game.User.Gold > Globals.MaxGold) continue;
                                                        }

                                                        if (itemObject.Item.Info.Effect == ItemEffect.ItemPart)
                                                        {
                                                            str = itemObject.Name;
                                                            // 3.0.0.50 修复：碎片的 AddedStats 可能为空（旧数据/异常包），原来直接取会空引用崩在自动捡取里
                                                            num = itemObject.Item.AddedStats == null ? 0 : itemObject.Item.AddedStats[Stat.ItemIndex];
                                                        }

                                                        // ① 金币直接放行（旧版开「只捡极品」会把金币过滤掉）。
                                                        bool listPick = false;
                                                        bool listCompanion = false;
                                                        if (itemObject.Item.Info.Effect == ItemEffect.Gold)
                                                        {
                                                            listPick = true;
                                                        }
                                                        else if (AutoPick.ItemFilter.dictItems.TryGetValue(num, out var item))
                                                        {
                                                            listPick = item.pick;
                                                            listCompanion = item.picks && !item.pick;
                                                        }

                                                        // 3.0.0.63：勾了「不捡任何碎片」→ 自动捡取直接跳过所有碎片，
                                                        // 不论它在自动捡取列表里是否勾了「捡」。手动点击地上的碎片照常能捡。
                                                        if (_noPickFragment && itemObject.Item.Info.Effect == ItemEffect.ItemPart)
                                                        {
                                                            PickGradeLog(itemObject, listPick, "frag-blocked");
                                                            continue;
                                                        }

                                                        // 3.0.0.56：三档捡取对「装备」是硬过滤——只看档位。
                                                        //    药水/材料/矿/卷轴/碎片/金币等非装备仍按自动捡取列表走。
                                                        //    3.0.0.85：技能书也纳入档位判定（书没有附加属性，改按品阶判定）。
                                                        //    3.0.0.86：档位只是过滤器，物品栏勾选才是前置条件——
                                                        //    列表里没勾「捡」的装备/技能书，即使够极品也不捡（用户实测要求）。
                                                        bool gradeOn = _pickGrade > 0;
                                                        bool compGradeOn = _companionPickGrade > 0;
                                                        bool isBook = itemObject.Item.Info.ItemType == ItemType.Book;
                                                        bool isGear = IsQualityGear(itemObject.Item.Info.ItemType) || isBook;

                                                        // 3.0.0.175-C114：人物与小伙伴各用各的档位。
                                                        // 原来两类物品统一走人物 _pickGrade，小伙伴面板里的档位形同虚设。
                                                        // 伙伴档位未设置（-1）时继承人物档位，保持老玩家手感不变。
                                                        if (isGear && (gradeOn || compGradeOn))
                                                        {
                                                            if (!listPick && !listCompanion)
                                                            {
                                                                PickGradeLog(itemObject, listPick, isBook ? "book-unchecked" : "gear-unchecked");
                                                                continue;
                                                            }
                                                            int g = (listCompanion && !listPick)
                                                                ? (_companionPickGrade > 0 ? _companionPickGrade : _pickGrade)
                                                                : _pickGrade;
                                                            if (g > 0 && !PassPickGrade(itemObject, g))
                                                            {
                                                                PickGradeLog(itemObject, listPick, isBook ? "book-blocked" : "gear-blocked");
                                                                continue;
                                                            }
                                                        }
                                                        else if (!listPick && !listCompanion && !(gradeOn && PassPickGrade(itemObject, _pickGrade)))
                                                        {
                                                            continue;
                                                        }

                                                        if (listCompanion)
                                                        {
                                                            compain_items.Add(new PickItemInfo()
                                                            {
                                                                ItemIndex = itemObject.Item.Info.Index,
                                                                xPos = index3,
                                                                yPos = index2
                                                            });
                                                        }
                                                        else
                                                        {
                                                            user_items.Add(new PickItemInfo()
                                                            {
                                                                ItemIndex = itemObject.Item.Info.Index,
                                                                xPos = index3,
                                                                yPos = index2
                                                            });
                                                        }
                                                        flag = true;
    
                                                    }
                                                }
                                            }
                                        }
                                        else
                                            break;
                                    }
                                    index3 += Math.Abs(index2 - y) == index1 ? 1 : index1 * 2;
                                }
                            }
                            else
                                break;
                        }
                    }
                }


                if (user_items.Count > 0 || compain_items.Count > 0)
                    CEnvir.Enqueue(new PickUpS()
                    {
                        CompanionItems = compain_items,
                        UserItems = user_items,
                    });
            }


            return flag;
        }

        //public static int GetItemId(int index)
        //{
        //    ItemInfo item = Globals.ItemInfoList.Binding.First(x => x.Index == index);
        //    return item.ItemId;
        //}

        public CItemFilterSet GetFilterItem(int idx)
        {
            BigPatchDialog.CItemFilterSet citemFilterSet = (BigPatchDialog.CItemFilterSet)null;
            if (AutoPick != null && AutoPick.ItemFilter != null && (AutoPick.ItemFilter.dictItems != null && AutoPick.ItemFilter.dictItems.TryGetValue(idx, out var result)))
                citemFilterSet = result;
            return citemFilterSet;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            AutoPick?.ItemFilter.Uninitalize();
            if (!disposing)
                return;
            Commonly?.Dispose();
            Helper?.Dispose();
            Protect?.Dispose();
            Answering?.Dispose();
            NoteBook?.Dispose();
            MsgRecord?.Dispose();
            AutoPick?.Dispose();
            ViewRange?.Dispose();
            Magic?.Dispose();
        }

        public class DXGroupBox : DXControl
        {
            public DXLabel Name;

            public DXGroupBox()
            {
                DXLabel dxLabel = new DXLabel();
                dxLabel.Parent = this;
                dxLabel.Outline = true;
                dxLabel.ForeColour = Color.FromArgb(70, 58, 35);
                dxLabel.Location = new Point(5, 10);
                Name = dxLabel;
                BorderColour = Color.FromArgb(70, 58, 35);
                Border = true;
            }

            protected internal override void UpdateBorderInformation()
            {
                BorderInformation = (Vector2[])null;
                int num1;
                if (Border)
                {
                    Rectangle displayArea = DisplayArea;
                    if (displayArea.Width != 0)
                    {
                        displayArea = DisplayArea;
                        num1 = displayArea.Height == 0 ? 1 : 0;
                        goto label_4;
                    }
                }
                num1 = 1;
            label_4:
                if (num1 != 0)
                    return;
                Vector2[] vector2Array = new Vector2[5];
                vector2Array[0] = new Vector2((float)(Name.Size.Width + Name.Location.X), 20f);
                int index1 = 1;
                Size size = Size;
                Vector2 vector2_1 = new Vector2((float)(size.Width - 5), 20f);
                vector2Array[index1] = vector2_1;
                int index2 = 2;
                size = Size;
                double num2 = (double)(size.Width - 5);
                size = Size;
                double num3 = (double)(size.Height - 5);
                Vector2 vector2_2 = new Vector2((float)num2, (float)num3);
                vector2Array[index2] = vector2_2;
                int index3 = 3;
                double num4 = 5.0;
                size = Size;
                double num5 = (double)(size.Height - 5);
                Vector2 vector2_3 = new Vector2((float)num4, (float)num5);
                vector2Array[index3] = vector2_3;
                vector2Array[4] = new Vector2(5f, 20f);
                BorderInformation = vector2Array;
            }
        }

        public class DXStaticView : DXControl
        {
            public int Vspac = 1;
            public int _First;
            public int _Last;
            public DXControl view;
            public List<string> contents;
            public DXVScrollBar VScrollBar;

            public int ItemCount
            {
                get
                {
                    return view.Controls.Count;
                }
            }

            public DXStaticView()
            {
                _First = 0;
                _Last = 0;
                contents = new List<string>();
                view = new DXControl()
                {
                    Parent = this
                };
            }

            public void UpdateItems()
            {
                int y = 0;
                int num1 = VScrollBar.Value;
                int num2 = -num1;
                if (ItemCount > 0)
                    _First = num1 / VScrollBar.Change;
                for (int index = 0; index < _First; ++index)
                    view.Controls[index].Visible = false;
                for (int first = _First; y < Size.Height && first < ItemCount; ++first)
                {
                    DXControl control = view.Controls[first];
                    control.Location = new Point(0, y);
                    DXControl dxControl = control;
                    Size size1 = view.Size;
                    int width = size1.Width;
                    size1 = control.Size;
                    int height = size1.Height;
                    Size size2 = new Size(width, height);
                    dxControl.Size = size2;
                    y += control.Size.Height + Vspac;
                    control.Visible = true;
                    _Last = first;
                }
                for (int index = _Last + 1; index < ItemCount; ++index)
                    view.Controls[index].Visible = false;
                VScrollBar.MaxValue = ItemCount * VScrollBar.Change;
            }

            public void UpdateScrollBar()
            {
                if (ItemCount == 0)
                {
                    VScrollBar.Visible = false;
                }
                else
                {
                    DXVScrollBar vscrollBar1 = VScrollBar;
                    int x = view.Location.X;
                    Size size1 = view.Size;
                    int width1 = size1.Width;
                    Point point = new Point(x + width1, view.Location.Y + 1);
                    vscrollBar1.Location = point;
                    DXVScrollBar vscrollBar2 = VScrollBar;
                    size1 = view.Size;
                    int height1 = size1.Height;
                    vscrollBar2.VisibleSize = height1;
                    DXVScrollBar vscrollBar3 = VScrollBar;
                    size1 = VScrollBar.Size;
                    int width2 = size1.Width;
                    size1 = view.Size;
                    int height2 = size1.Height;
                    size1 = view.Size;
                    int height3 = size1.Height;
                    int height4 = height2 + height3 + 3;
                    Size size2 = new Size(width2, height4);
                    vscrollBar3.Size = size2;
                    VScrollBar.Visible = true;
                    VScrollBar.Change = DXControl.DefaultHeight + Vspac;
                    int num = VScrollBar.VisibleSize % VScrollBar.Change;
                    if (num <= 0)
                        return;
                    VScrollBar.VisibleSize -= num;
                }
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                UpdateViewRect();
            }

            public void UpdateViewRect()
            {
                this.view.Location = new Point(5, 5);
                DXControl view = this.view;
                Size size1 = Size;
                int width1 = size1.Width;
                size1 = VScrollBar.Size;
                int width2 = size1.Width;
                int width3 = width1 - width2 - 10;
                size1 = Size;
                int height = size1.Height - 10;
                Size size2 = new Size(width3, height);
                view.Size = size2;
                UpdateScrollBar();
                UpdateItems();
            }

            public void Insert(string str, int pos = -1)
            {
                if (pos >= contents.Count)
                    contents.Add(str);
                else
                    contents.Insert(pos, str);
                UpdateItems();
            }
        }

        public class DXTextView : DXTextBox
        {
            public DXTextView()
            {
                TextBox.Visible = false;
                Border = true;
                Editable = true;
                TextBox.AcceptsReturn = true;
                TextBox.Multiline = true;
                TextBox.WordWrap = false;
                TextBox.ForeColor = Color.DarkOrange;
                TextBox.ScrollBars = ScrollBars.Vertical;
            }
        }

        public class DXCommonlyTab : DXTab
        {
            public BigPatchDialog.DXGroupBox GroupNormal;
            public BigPatchDialog.DXGroupBox GroupWar;
            public DXCheckBox ChkItemObjShining;
            public DXCheckBox ShowItemNames;
            public DXCheckBox ChkAutoPick;
            public DXCheckBox ChkTabPick;
            public DXCheckBox ChkAutoBook;
            public DXCheckBox ChkPickGrade1;
            public DXCheckBox ChkPickGrade2;
            public DXCheckBox ChkPickGrade3;
        public DXCheckBox ChkNoPickFragment;   // 3.0.0.63：不捡任何碎片（与三档正交）

            public BigPatchDialog.DXGroupBox GroupItem;
            public BigPatchDialog.DXGroupBox GroupWeather;
            public DXComboBox CombWeather;
            
            // 特殊命令控件（从辅助Tab移动过来）
            public DXLabel LabCommand;
            public DXComboBox CombCmdBox;
            public DXButton BtSubmit;
            //public BigPatchDialog.DXGroupBox GroupAutoAttack;
            public DXCheckBox ChkAutoFire;
            public DXComboBox CombAutoFire;
            public DXLabel LabAutoFire;
            public DXNumberBox NumberAutoFireInterval;
            public BigPatchDialog.DXGroupBox GroupMouseMiddle;
            public DXCheckBox ChkCallMounts;
            public DXCheckBox ChkCastingMagic;
            public DXComboBox CombMiddleMouse;
            public DXButton RefreshBag;
            public DXButton ReloadConfig;

            public DXCommonlyTab()
            {
                Border = true;
                int x1 = 15;
                int num1 = 30;
                int num2 = 25;
                BigPatchDialog.DXGroupBox dxGroupBox1 = new BigPatchDialog.DXGroupBox();
                dxGroupBox1.Parent = this;
                dxGroupBox1.Size = new Size(120, 405);
                dxGroupBox1.Location = new Point(10, 0);
                dxGroupBox1.Name.Text = "常用";
                GroupNormal = dxGroupBox1;
                BigPatchDialog.DXGroupBox dxGroupBox2 = new BigPatchDialog.DXGroupBox();
                dxGroupBox2.Parent = this;
                dxGroupBox2.Size = new Size(120, 405);
                dxGroupBox2.Location = new Point(10, 0);
                dxGroupBox2.Name.Text = "战斗";
                GroupWar = dxGroupBox2;
                BigPatchDialog.DXGroupBox dxGroupBox3 = new BigPatchDialog.DXGroupBox();
                dxGroupBox3.Parent = this;
                dxGroupBox3.Size = new Size(120, 405);
                dxGroupBox3.Location = new Point(10, 0);
                dxGroupBox3.Name.Text = "物品";
                GroupItem = dxGroupBox3;
                BigPatchDialog.DXGroupBox dxGroupBox4 = new BigPatchDialog.DXGroupBox();
                dxGroupBox4.Parent = this;
                dxGroupBox4.Size = new Size(120, 32);
                dxGroupBox4.Location = new Point(10, 0);
                dxGroupBox4.Name.Text = "天气";
                dxGroupBox4.Visible = false;

                GroupWeather = dxGroupBox4;
                //BigPatchDialog.DXGroupBox dxGroupBox5 = new BigPatchDialog.DXGroupBox();
                //dxGroupBox5.Parent = this;
                //dxGroupBox5.Size = new Size(120, 60);
                //dxGroupBox5.Location = new Point(10, 0);
                //dxGroupBox5.Name.Text = "自动练技能";
                //GroupAutoAttack = dxGroupBox5;
                BigPatchDialog.DXGroupBox dxGroupBox6 = new BigPatchDialog.DXGroupBox();
                dxGroupBox6.Parent = this;
                dxGroupBox6.Size = new Size(120, 132);
                dxGroupBox6.Location = new Point(10, 0);
                dxGroupBox6.Name.Text = "鼠标中键";
                GroupMouseMiddle = dxGroupBox6;

                CHK_ITEM_SET[] chkItemSetArray1 = new CHK_ITEM_SET[10];
                int index1 = 0;
                CHK_ITEM_SET chkItemSet1 = new CHK_ITEM_SET();
                //chkItemSet1.name = "数字显血";
                ////chkItemSet1.
                //chkItemSet1.state = Config.数字显血;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.数字显血 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET chkItemSet2 = chkItemSet1;
                //chkItemSetArray1[index1] = chkItemSet2;

                //CHK_ITEM_SET Mianzhupao = new CHK_ITEM_SET();
                //Mianzhupao.name = "免助跑";
                //Mianzhupao.state = true;
                //Mianzhupao.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.免助跑 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //chkItemSetArray1[1] = Mianzhupao;

                CHK_ITEM_SET Mianlazhu = new CHK_ITEM_SET();
                Mianlazhu.name = "免蜡烛";
                Mianlazhu.state = Config.免蜡烛;
                Mianlazhu.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.免蜡烛 = dxCheckBox != null && dxCheckBox.Checked;
                    GameScene.Game?.MapControl?.UpdateLights();
                });
                chkItemSetArray1[index1] = Mianlazhu;
                index1++;

                CHK_ITEM_SET Mingzixianshi = new CHK_ITEM_SET();
                Mingzixianshi.name = "名字显示";
                Mingzixianshi.state = Config.ShowPlayerNames;
                Mingzixianshi.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.ShowPlayerNames = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Mingzixianshi;
                index1++;

                CHK_ITEM_SET Qinglishiti = new CHK_ITEM_SET();
                Qinglishiti.name = "清理尸体";
                Qinglishiti.state = Config.清理尸体;
                Qinglishiti.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.清理尸体 = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Qinglishiti;
                index1++;

                CHK_ITEM_SET Zaianquanchuyouxiao = new CHK_ITEM_SET();
                Zaianquanchuyouxiao.name = "在安全处有效";
                Zaianquanchuyouxiao.state = Config.在安全处有效;
                Zaianquanchuyouxiao.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.在安全处有效 = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Zaianquanchuyouxiao;
                index1++;

                //CHK_ITEM_SET Zuduishuzuxianxue = new CHK_ITEM_SET();
                //Zuduishuzuxianxue.name = "组队数字显血";
                //Zuduishuzuxianxue.state = Config.组队数字显血;
                //Zuduishuzuxianxue.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.组队数字显血 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //chkItemSetArray1[index1] = Zuduishuzuxianxue;
                //index1++;

                CHK_ITEM_SET Bosstishi = new CHK_ITEM_SET();
                Bosstishi.name = "Boss提示";
                Bosstishi.state = Config.Boss提示;
                Bosstishi.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.Boss提示 = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Bosstishi;
                index1++;

                CHK_ITEM_SET Zidongtexiu = new CHK_ITEM_SET();
                Zidongtexiu.name = "自动特修物品";
                Zidongtexiu.state = Config.SpecialRepair;
                Zidongtexiu.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.SpecialRepair = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Zidongtexiu;
                index1++;

                CHK_ITEM_SET Paobuting = new CHK_ITEM_SET();
                Paobuting.name = "跑不停";
                Paobuting.state = Config.跑不停;
                Paobuting.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.跑不停 = dxCheckBox != null && dxCheckBox.Checked;

                    GameScene.Game.AutoRun = Config.跑不停 == false ? false : true;
                });
                chkItemSetArray1[index1] = Paobuting;
                index1++;

                CHK_ITEM_SET Guaiwuxinxi = new CHK_ITEM_SET();
                Guaiwuxinxi.name = "怪物信息";
                Guaiwuxinxi.state = Config.MonsterBoxVisible;
                Guaiwuxinxi.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.MonsterBoxVisible = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Guaiwuxinxi;
                index1++;

                CHK_ITEM_SET Zidongguanzu = new CHK_ITEM_SET();
                Zidongguanzu.name = "自动关组";
                Zidongguanzu.state = Config.自动关组;
                Zidongguanzu.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.自动关组 = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Zidongguanzu;
                index1++;

                CHK_ITEM_SET Guaimingzixianshi = new CHK_ITEM_SET();
                Guaimingzixianshi.name = "怪物名字显示";
                Guaimingzixianshi.state = Config.ShowMonsterNames;
                Guaimingzixianshi.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.ShowMonsterNames = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray1[index1] = Guaimingzixianshi;
                index1++;


                CHK_ITEM_SET[] chkItemSetArray2 = chkItemSetArray1;
                for (int index2 = 0; index2 < chkItemSetArray2.Length; ++index2)
                {
                    BigPatchDialog.CreateCheckBox(GroupNormal, chkItemSetArray2[index2].name, x1, num1, chkItemSetArray2[index2].method, chkItemSetArray2[index2].state);
                    num1 += 24;
                }
                BigPatchDialog.DXGroupBox groupNormal = GroupNormal;
                Size size1 = GroupNormal.Size;
                Size size2 = new Size(size1.Width, num1);
                groupNormal.Size = size2;
                BigPatchDialog.DXCommonlyTab.CHK_ITEM_SET[] chkItemSetArray3 = new CHK_ITEM_SET[4];  // 从 3 改为 4，新增1个宠物快捷键


                index1 = 0;
                chkItemSet1 = new CHK_ITEM_SET();
                chkItemSet1.name = "免SHIFT";
                chkItemSet1.state = Config.免SHIFT;
                chkItemSet1.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.免SHIFT = dxCheckBox != null && dxCheckBox.Checked;
                });
                CHK_ITEM_SET chkItemSet3 = chkItemSet1;
                chkItemSetArray3[index1] = chkItemSet3;
                index1++;

                //chkItemSet1 = new BigPatchDialog.DXCommonlyTab.CHK_ITEM_SET();
                //chkItemSet1.name = "攻击锁定★";
                //chkItemSet1.state = Config.攻击锁定目标;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.攻击锁定目标 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET chkItemSet4 = chkItemSet1;
                //chkItemSetArray3[index1] = chkItemSet4;
                //index1++;

                chkItemSet1 = new CHK_ITEM_SET();
                chkItemSet1.name = "数字飘血";
                chkItemSet1.state = Config.ShowDamageNumbers;
                chkItemSet1.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.ShowDamageNumbers = dxCheckBox != null && dxCheckBox.Checked;
                });
                CHK_ITEM_SET shuzipiaoxue = chkItemSet1;
                chkItemSetArray3[index1] = shuzipiaoxue;
                index1++;

                chkItemSet1 = new CHK_ITEM_SET();
                chkItemSet1.name = "关闭经验提示";
                chkItemSet1.state = Config.关闭经验提示;
                chkItemSet1.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.关闭经验提示 = dxCheckBox != null && dxCheckBox.Checked;
                });
                CHK_ITEM_SET jingyantishi = chkItemSet1;
                chkItemSetArray3[index1] = jingyantishi;
                index1++;

                // 宠物模式快捷键 - Ctrl+1 到 Ctrl+5
                chkItemSet1 = new CHK_ITEM_SET();
                chkItemSet1.name = "Ctrl + 1-5 控制随从";
                chkItemSet1.state = Config.启用Ctrl数字控制宠物;
                chkItemSet1.method = ((o, e) =>
                {
                    DXCheckBox dxCheckBox = o as DXCheckBox;
                    Config.启用Ctrl数字控制宠物 = dxCheckBox != null && dxCheckBox.Checked;
                });
                chkItemSetArray3[index1] = chkItemSet1;
                index1++;

                //chkItemSet1 = new CHK_ITEM_SET();
                //chkItemSet1.name = "锁怪效果★";
                //chkItemSet1.state = Config.锁怪效果;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.锁怪效果 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET suoguaixiaoguo = chkItemSet1;
                //chkItemSetArray3[index1] = suoguaixiaoguo;
                //index1++;

                //chkItemSet1 = new CHK_ITEM_SET();
                //chkItemSet1.name = "稳如泰山★";
                //chkItemSet1.state = Config.稳如泰山;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.稳如泰山 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET wenrutaishan = chkItemSet1;
                //chkItemSetArray3[index1] = wenrutaishan;
                //index1++;

                //chkItemSet1 = new CHK_ITEM_SET();
                //chkItemSet1.name = "转生残影★";
                //chkItemSet1.state = Config.转生残影;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.转生残影 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET zhuanshencanying = chkItemSet1;
                //chkItemSetArray3[index1] = zhuanshencanying;
                //index1++;

                //chkItemSet1 = new CHK_ITEM_SET();
                //chkItemSet1.name = "死亡红屏★";
                //chkItemSet1.state = Config.死亡红屏;
                //chkItemSet1.method = ((o, e) =>
                //{
                //    DXCheckBox dxCheckBox = o as DXCheckBox;
                //    Config.死亡红屏 = dxCheckBox != null && dxCheckBox.Checked;
                //});
                //CHK_ITEM_SET siwanghongping = chkItemSet1;
                //chkItemSetArray3[index1] = siwanghongping;
                //index1++;

                CHK_ITEM_SET[] chkItemSetArray4 = chkItemSetArray3;
                int num3 = 30;
                for (int index2 = 0; index2 < chkItemSetArray4.Length; ++index2)
                {
                    CreateCheckBox(GroupWar, chkItemSetArray4[index2].name, x1, num3, chkItemSetArray4[index2].method, chkItemSetArray4[index2].state);
                    num3 += num2;
                }
                DXGroupBox groupWar = GroupWar;
                size1 = GroupWar.Size;
                Size size3 = new Size(size1.Width, num3);
                groupWar.Size = size3;
                int y1 = 30;
                ShowItemNames = CreateCheckBox(GroupItem, "物品名称显示", x1, y1, ((o, e) => Config.ShowItemNames = ShowItemNames.Checked), Config.ShowItemNames);
                int y2 = y1 + num2;
                ChkAutoPick = CreateCheckBox(GroupItem, "快速自动捡取", x1, y2, ((o, e) => Config.快速自动拾取 = ChkAutoPick.Checked), Config.快速自动拾取);
                ChkAutoPick.CheckedChanged += ((o, e) =>
                {
                    ChkAutoPick_CheckedChanged();
                });

                int y4 = y2 + num2;
                ChkTabPick = BigPatchDialog.CreateCheckBox(GroupItem, "Tab捡取", x1, y4, ((o, e) => Config.Tab捡取 = ChkTabPick.Checked), Config.Tab捡取);
                ChkTabPick.CheckedChanged += ((o, e) =>
                {
                    ChkTabPick_CheckedChanged();
                });

                int y5 = y4 + num2;
                ChkAutoBook = BigPatchDialog.CreateCheckBox(GroupItem, "自动学习技能书", x1, y5, ((o, e) => Config.自动学习技能书 = ChkAutoBook.Checked), Config.自动学习技能书);
                // 3.0.0.71：这里原来误挂 ChkTabPick_CheckedChanged——勾「自动学习技能书」会去动 Tab 捡取，
                // 加上互斥逻辑后更会误关「快速自动捡取」，已去掉（自动学习技能书只由上面的 Config 赋值管）。

                BigPatchDialog.DXGroupBox groupItem = GroupItem;
                size1 = GroupItem.Size;
                int y6 = y5 + num2;
                // C165：三个选项互不干涉，可任意同时勾选；勾任意一个即自动打上「快速自动捡取」
                ChkPickGrade1 = BigPatchDialog.CreateCheckBox(GroupItem, "只捡极品", x1, y6, ((o, e) =>
                {
                    OnPickGradeChanged(PickBitJipin);
                }), (_pickGrade & PickBitJipin) != 0);
                if (ChkPickGrade1 != null)
                    ChkPickGrade1.Hint = "极品：带随机附加属性的装备/首饰（不分品阶），技能书不适用";
                int yGrade2 = y6 + num2;
                ChkPickGrade2 = BigPatchDialog.CreateCheckBox(GroupItem, "捡高级物品(Superior)", x1, yGrade2, ((o, e) =>
                {
                    OnPickGradeChanged(PickBitSuperior);
                }), (_pickGrade & PickBitSuperior) != 0);
                if (ChkPickGrade2 != null)
                    ChkPickGrade2.Hint = "高级：捡全部白板高级物品（技能书同理，捡高级书）";
                int yGrade3 = yGrade2 + num2;
                ChkPickGrade3 = BigPatchDialog.CreateCheckBox(GroupItem, "捡稀世物品(Elite)", x1, yGrade3, ((o, e) =>
                {
                    OnPickGradeChanged(PickBitElite);
                }), (_pickGrade & PickBitElite) != 0);
                if (ChkPickGrade3 != null)
                    ChkPickGrade3.Hint = "稀世：捡全部白板稀世物品（技能书同理，捡稀世书），不含白板高级";

                int yNoFrag = yGrade3 + num2;
                ChkNoPickFragment = BigPatchDialog.CreateCheckBox(GroupItem, "不捡任何碎片", x1, yNoFrag, ((o, e) =>
                {
                    OnNoPickFragmentChanged();
                }), _noPickFragment);

                // 构造时档位可能是从角色 ini 带进来的，这里也补一次联动
                ApplyPremiumPickLinkage();
                Size size4 = new Size(size1.Width, yNoFrag + num2);
                groupItem.Size = size4;
                GroupWeather.Location = new Point(GroupWar.Location.X, yNoFrag + num2 + 12);
                int num4 = 30;
                DXComboBox dxComboBox1 = new DXComboBox();
                dxComboBox1.Parent = GroupWeather;
                CombWeather = dxComboBox1;
                CombWeather.Location = new Point(35, 45);
                int num5 = num4;
                size1 = CombWeather.Size;
                int num6 = size1.Height + num2;
                int num7 = num5 + num6;
                //DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                //dxListBoxItem1.Parent = CombWeather.ListBox;
                //dxListBoxItem1.Label.Text = "未选择";
                //dxListBoxItem1.Item = (object)WeatherSetting.None;
                //DXListBoxItem dxListBoxItem2 = new DXListBoxItem();
                //dxListBoxItem2.Parent = CombWeather.ListBox;
                //dxListBoxItem2.Label.Text = "晴";
                //dxListBoxItem2.Item = (object)WeatherSetting.Default;
                //DXListBoxItem dxListBoxItem3 = new DXListBoxItem();
                //dxListBoxItem3.Parent = CombWeather.ListBox;
                //dxListBoxItem3.Label.Text = "雾";
                //dxListBoxItem3.Item = (object)WeatherSetting.Fog;
                //DXListBoxItem dxListBoxItem4 = new DXListBoxItem();
                //dxListBoxItem4.Parent = CombWeather.ListBox;
                //dxListBoxItem4.Label.Text = "燃烧的雾";
                //dxListBoxItem4.Item = (object)WeatherSetting.BurningFog;
                //DXListBoxItem dxListBoxItem5 = new DXListBoxItem();
                //dxListBoxItem5.Parent = CombWeather.ListBox;
                //dxListBoxItem5.Label.Text = "雪";
                //dxListBoxItem5.Item = (object)WeatherSetting.Snow;
                //DXListBoxItem dxListBoxItem6 = new DXListBoxItem();
                //dxListBoxItem6.Parent = CombWeather.ListBox;
                //dxListBoxItem6.Label.Text = "花瓣雨";
                //dxListBoxItem6.Item = (object)WeatherSetting.Everfall;
                //DXListBoxItem dxListBoxItem7 = new DXListBoxItem();
                //dxListBoxItem7.Parent = CombWeather.ListBox;
                //dxListBoxItem7.Label.Text = "雨";
                //dxListBoxItem7.Item = (object)WeatherSetting.Rain;
                //CombWeather.ListBox.SelectItem((object)Config.天气效果);
                //CombWeather.SelectedItemChanged += ((o, e) =>
                //{
                //    Config.天气效果 = (int)(WeatherSetting)(o as DXComboBox).ListBox.SelectedItem.Item;
                //    GameScene.Game.MapControl.UpdateWeather();
                //});
                //CombWeather.Size = new Size(100, 18);
                BigPatchDialog.DXGroupBox groupWeather = GroupWeather;
                size1 = GroupWar.Size;
                Size size5 = new Size(size1.Width, num7 + num2);
                groupWeather.Size = size5;
                //BigPatchDialog.DXGroupBox groupAutoAttack1 = GroupAutoAttack;
                //int x2 = GroupItem.Location.X;
                //int y40 = GroupItem.Location.Y;
                //size1 = GroupItem.Size;
                //int height1 = size1.Height;
                //int y5 = y40 + height1 + 10;
                //Point point1 = new Point(x2, y5);
                //groupAutoAttack1.Location = point1;
                //int y6 = 30;
                //ChkAutoFire = CreateCheckBox(GroupAutoAttack, "自动练技能", x1, y6, ((o, e) => Config.是否开启自动练技能 = ChkAutoFire.Checked), Config.是否开启自动练技能);
                //DXComboBox dxComboBox2 = new DXComboBox();
                //dxComboBox2.Parent = GroupAutoAttack;
                //CombAutoFire = dxComboBox2;
                //DXListBoxItem dxListBoxItem8 = new DXListBoxItem();
                //dxListBoxItem8.Parent = CombAutoFire.ListBox;
                //dxListBoxItem8.Label.Text = "空";
                //dxListBoxItem8.Item = (object)0;
                int num8;
                for (int index2 = 0; index2 <= 11; ++index2)
                {
                    //DXListBoxItem dxListBoxItem9 = new DXListBoxItem();
                    //dxListBoxItem9.Parent = CombAutoFire.ListBox;
                    //DXLabel label = dxListBoxItem9.Label;
                    string str1 = "F";
                    num8 = index2 + 1;
                    string str2 = num8.ToString();
                    string str3 = str1 + str2;
                    //label.Text = str3;
                    //dxListBoxItem9.Item = (object)(index2 + 1);
                }
                //CombAutoFire.SelectedItemChanged += ((o, e) => Config.自动练F几技能 = (int)CombAutoFire.ListBox.SelectedItem.Item);
                //CombAutoFire.ListBox.SelectItem((object)Config.自动练F几技能);
                //CombAutoFire.Size = new Size(50, 18);
                //DXComboBox combAutoFire = CombAutoFire;
                //int x3 = ChkAutoFire.Location.X;
                //size1 = ChkAutoFire.Size;
                //int width1 = size1.Width;
                //Point point2 = new Point(x3 + width1 + 5, ChkAutoFire.Location.Y);
                //combAutoFire.Location = point2;
                //int y7 = y6 + num2;
                //DXLabel dxLabel = new DXLabel();
                //dxLabel.Parent = GroupAutoAttack;
                //dxLabel.Text = "间隔:";
                //dxLabel.Location = new Point(x1, y7);
                //LabAutoFire = dxLabel;
                //DXNumberBox dxNumberBox = new DXNumberBox();
                //dxNumberBox.Parent = GroupAutoAttack;
                //int num9 = x1;
                //size1 = LabAutoFire.Size;
                //int width2 = size1.Width;
                //dxNumberBox.Location = new Point(num9 + width2, y7);
                //dxNumberBox.Size = new Size(80, 20);
                //dxNumberBox.ValueTextBox.Size = new Size(40, 18);
                //dxNumberBox.MaxValue = 100L;
                //dxNumberBox.MinValue = 1L;
                //dxNumberBox.Value = Config.隔多少秒自动练技能;
                //dxNumberBox.UpButton.Location = new Point(63, 1);
                //NumberAutoFireInterval = dxNumberBox;
                //NumberAutoFireInterval.ValueTextBox.ValueChanged += ((o, e) => Config.隔多少秒自动练技能 = NumberAutoFireInterval.Value);
                //int num10 = y7 + num2;
                //BigPatchDialog.DXGroupBox groupAutoAttack2 = GroupAutoAttack;
                //size1 = GroupItem.Size;
                //Size size6 = new Size(size1.Width, num10 + 10);
                //groupAutoAttack2.Size = size6;
                int y8 = 30;
                ChkCallMounts = CreateCheckBox(GroupMouseMiddle, "骑马", x1, y8, ((o, e) =>
                {
                    if (ChkCallMounts.Checked)
                        ChkCastingMagic.Checked = !ChkCallMounts.Checked;
                    Config.是否开启鼠标中间按钮自动使用坐骑 = ChkCallMounts.Checked;
                }), Config.是否开启鼠标中间按钮自动使用坐骑);

                int y9 = y8 + num2;
                ChkCastingMagic = BigPatchDialog.CreateCheckBox(GroupMouseMiddle, "魔法", x1, y9, ((o, e) =>
                {
                    if (ChkCastingMagic.Checked)
                        ChkCallMounts.Checked = !ChkCastingMagic.Checked;
                    Config.是否开启鼠标中间按钮自动使用技能 = ChkCastingMagic.Checked;
                }), Config.是否开启鼠标中间按钮自动使用技能);
                DXComboBox dxComboBox3 = new DXComboBox();
                dxComboBox3.Parent = GroupMouseMiddle;
                CombMiddleMouse = dxComboBox3;
                DXListBoxItem dxListBoxItem10 = new DXListBoxItem();
                dxListBoxItem10.Parent = CombMiddleMouse.ListBox;
                dxListBoxItem10.Label.Text = "空";
                dxListBoxItem10.Item = (object)0;
                for (int index2 = 0; index2 <= 11; ++index2)
                {
                    DXListBoxItem dxListBoxItem9 = new DXListBoxItem();
                    dxListBoxItem9.Parent = CombMiddleMouse.ListBox;
                    DXLabel label = dxListBoxItem9.Label;
                    string str1 = "F";
                    num8 = index2 + 1;
                    string str2 = num8.ToString();
                    string str3 = str1 + str2;
                    label.Text = str3;
                    dxListBoxItem9.Item = (object)(index2 + 1);
                }
                CombMiddleMouse.SelectedItemChanged += ((o, e) => Config.鼠标中间按钮使用F几的技能 = (int)CombMiddleMouse.ListBox.SelectedItem.Item);
                CombMiddleMouse.ListBox.SelectItem((object)Config.鼠标中间按钮使用F几的技能);
                CombMiddleMouse.Size = new Size(50, 18);
                CombMiddleMouse.Location = new Point(x1 + ChkCastingMagic.DisplayArea.Right, y9);
                int num11 = y9 + num2;
                BigPatchDialog.DXGroupBox groupMouseMiddle1 = GroupMouseMiddle;
                Point location = GroupItem.Location;
                int x4 = location.X;
                location = groupWar.Location;
                int y11 = location.Y;
                size1 = GroupItem.Size;
                int height2 = size1.Height;
                int y12 = y11 + height2 + 10;
                Point point3 = new Point(x4, y12);
                groupMouseMiddle1.Location = point3;
                BigPatchDialog.DXGroupBox groupMouseMiddle2 = GroupMouseMiddle;
                size1 = GroupItem.Size;
                Size size7 = new Size(size1.Width, num11 + 10);
                groupMouseMiddle2.Size = size7;
                int x5 = GroupMouseMiddle.Location.X;
                int y13 = num11 + 5;
                DXButton dxButton1 = new DXButton();
                dxButton1.Parent = this;
                dxButton1.Size = new Size(70, 18);
                dxButton1.Location = new Point(x5, y13);
                dxButton1.ButtonType = ButtonType.SmallButton;
                dxButton1.Label.Text = "刷新包裹";
                RefreshBag = dxButton1;
                RefreshBag.MouseClick += (EventHandler<MouseEventArgs>)((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue((Packet)new SortBagItem());
                });
                int y14 = y13 + num2;
                DXButton dxButton2 = new DXButton();
                dxButton2.Parent = this;
                dxButton2.Size = new Size(70, 18);
                dxButton2.Location = new Point(x5, y14);
                dxButton2.ButtonType = ButtonType.SmallButton;
                dxButton2.Label.Text = "重置设置";
                ReloadConfig = dxButton2;
                ReloadConfig.MouseClick += (EventHandler<MouseEventArgs>)((o, e) => { });

                // 特殊命令从辅助Tab移动过来
                int cmdLabelX = x5;
                int cmdLabelY = y14 + num2 + 20;  // 距离上面远一点

                DXLabel dxLabel5 = new DXLabel();
                dxLabel5.Parent = this;
                dxLabel5.Text = "特殊命令";
                dxLabel5.Location = new Point(cmdLabelX, cmdLabelY);
                LabCommand = dxLabel5;
                
                // 下拉框与按钮在下面一行，在标签下方
                int cmdComboY = cmdLabelY + dxLabel5.Size.Height + 5;
                
                DXComboBox dxComboBox4 = new DXComboBox();
                dxComboBox4.Parent = this;
                dxComboBox4.Size = new Size(100, 18);
                dxComboBox4.Location = new Point(cmdLabelX, cmdComboY);
                CombCmdBox = dxComboBox4;
                
                DXListBoxItem cmdItem0 = new DXListBoxItem();
                cmdItem0.Parent = CombCmdBox.ListBox;
                cmdItem0.Label.Text = "空";
                cmdItem0.Item = (object)null;
                
                string[] cmdArray = new string[]
                {
                   "@允许召唤",
                   "@队伍召唤",
                   "@宠物技能3",
                   "@宠物技能5",
                   "@宠物技能7",
                   "@宠物技能10",
                   "@宠物技能11",
                   "@宠物技能13",
                   "@宠物技能15",
                   "@允许交易",
                   "@允许加入行会",
                   "@退出行会",
                   "@属性提取",
                   "@摇骰子",
                };
                
                int cmdIndex = 0;
                foreach (string cmd in cmdArray)
                {
                    DXListBoxItem cmdItem = new DXListBoxItem();
                    cmdItem.Parent = CombCmdBox.ListBox;
                    cmdItem.Label.Text = cmd;
                    cmdItem.Item = (object)cmdIndex++;
                }
                CombCmdBox.ListBox.SelectItem((object)null);
                
                int cmdButtonX = cmdLabelX + dxComboBox4.Size.Width + 5;
                DXButton dxButton3 = new DXButton();
                dxButton3.Parent = this;
                dxButton3.Size = new Size(50, 16);  
                dxButton3.Location = new Point(cmdButtonX, cmdComboY);
                dxButton3.ButtonType = ButtonType.SmallButton;
                dxButton3.Label.Text = "执行";
                BtSubmit = dxButton3;
                BtSubmit.MouseClick += (EventHandler<MouseEventArgs>)((o, e) => 
                { 
                    if (GameScene.Game.Observer) return;
                    string text = CombCmdBox?.SelectedLabel?.Text;
                    if (!string.IsNullOrEmpty(text) && text != "空")
                        CEnvir.Enqueue(new Chat { Text = text });
                });
            }
            private void ChkAutoPick_CheckedChanged()
            {
                if (ChkAutoPick.Checked)
                {
                    // 3.0.0.71：勾「快速自动捡取」→ 自动取消「Tab捡取」，两者互斥。
                    _suppressTabPickEvent = true;
                    try
                    {
                        Config.Tab捡取 = false;
                        if (ChkTabPick != null && ChkTabPick.Checked) ChkTabPick.Checked = false;
                    }
                    finally
                    {
                        _suppressTabPickEvent = false;
                    }
                    return;
                }

                // 3.0.0.56：关掉「快速自动捡取」不再清空三档捡取。
                // 原实现会连带清零并落盘；而切到「Tab捡取」标签内部会关闭快速自动捡取，
                // 于是玩家一配置捡取列表，档位就被悄悄清掉——表现为「开了跟没开一样，全都捡」。
                // 现在档位保留，重新开启快速自动捡取即恢复生效。
            }

            /// <summary>
            /// 三档捡取任意一档开启时，同步打开「快速自动捡取」：不打开的话 UpdateAutoAssist 里
            /// 根本不会调用 PickupItems()，过滤条件等于没生效。
            /// 反向同样联动：关掉「快速自动捡取」时三档一起取消（见 ChkAutoPick_CheckedChanged）。
            /// </summary>
            public void ApplyPremiumPickLinkage()
            {
                if (_pickGrade <= 0) return;

                // 3.0.0.71：三档捡取依赖自动捡取，与 Tab 手动捡取互斥，这里同步关掉 Tab捡取。
                Config.Tab捡取 = false;
                if (ChkTabPick != null && ChkTabPick.Checked)
                {
                    _suppressTabPickEvent = true;
                    try
                    {
                        ChkTabPick.Checked = false;
                    }
                    finally
                    {
                        _suppressTabPickEvent = false;
                    }
                }

                Config.快速自动拾取 = true;
                if (ChkAutoPick != null && !ChkAutoPick.Checked)
                    ChkAutoPick.Checked = true;
            }

            /// <summary>C165：三个选项互不干涉——勾上就加上这一位，取消就清掉这一位；
            /// 任意一位为真时自动打开「快速自动捡取」。</summary>
            private void OnPickGradeChanged(int bit)
            {
                if (_suppressPickGradeEvent) return;
                _suppressPickGradeEvent = true;
                try
                {
                    bool nowChecked = (bit == PickBitJipin ? (ChkPickGrade1 != null && ChkPickGrade1.Checked)
                                     : bit == PickBitSuperior ? (ChkPickGrade2 != null && ChkPickGrade2.Checked)
                                     : (ChkPickGrade3 != null && ChkPickGrade3.Checked));

                    if (nowChecked) _pickGrade |= bit;
                    else _pickGrade &= ~bit;

                    if (ChkPickGrade1 != null) ChkPickGrade1.Checked = (_pickGrade & PickBitJipin) != 0;
                    if (ChkPickGrade2 != null) ChkPickGrade2.Checked = (_pickGrade & PickBitSuperior) != 0;
                    if (ChkPickGrade3 != null) ChkPickGrade3.Checked = (_pickGrade & PickBitElite) != 0;

                    SaveRolePremium(_pickGrade);
                    ApplyPremiumPickLinkage();

                    // C165：伙伴跟随人物档位时，人物一改就同步下发，避免服务端还按旧档位过滤
                    if (_companionPickGrade < 0)
                        CEnvir.Enqueue(new C.CompanionPickGrade { Grade = _pickGrade, NoPart = _companionNoPart });
                }
                finally
                {
                    _suppressPickGradeEvent = false;
                }
            }

            /// <summary>3.0.0.63：不捡碎片开关。与三档正交，单独存盘。</summary>
            private void OnNoPickFragmentChanged()
            {
                if (_suppressPickGradeEvent) return;
                _suppressPickGradeEvent = true;
                try
                {
                    _noPickFragment = (ChkNoPickFragment != null && ChkNoPickFragment.Checked);
                    SaveRolePremium(_pickGrade);
                    ApplyPremiumPickLinkage();
                }
                finally
                {
                    _suppressPickGradeEvent = false;
                }
            }

            /// <summary>把内存里的档位同步到三个复选框（读角色 ini 后调用）。</summary>
            public void SyncPickGradeChecks()
            {
                _suppressPickGradeEvent = true;
                try
                {
                    if (ChkPickGrade1 != null) ChkPickGrade1.Checked = (_pickGrade & PickBitJipin) != 0;
                    if (ChkPickGrade2 != null) ChkPickGrade2.Checked = (_pickGrade & PickBitSuperior) != 0;
                    if (ChkPickGrade3 != null) ChkPickGrade3.Checked = (_pickGrade & PickBitElite) != 0;
                    if (ChkNoPickFragment != null) ChkNoPickFragment.Checked = _noPickFragment;
                }
                finally
                {
                    _suppressPickGradeEvent = false;
                }
            }

            private void ChkTabPick_CheckedChanged()
            {
                if (_suppressTabPickEvent) return;
                if (ChkTabPick == null) return;

                Config.Tab捡取 = ChkTabPick.Checked;
                if (!ChkTabPick.Checked) return;

                // 3.0.0.71：勾「Tab捡取」→ 自动取消「快速自动捡取」，两者互斥。
                // 原来两个开关可以同时勾，自动捡取先把地上东西抢光，玩家按 Tab 什么都捡不到，
                // 表现就是「勾了 Tab捡取不起作用」。
                _suppressTabPickEvent = true;
                try
                {
                    Config.快速自动拾取 = false;
                    if (ChkAutoPick != null && ChkAutoPick.Checked) ChkAutoPick.Checked = false;

                    // 三档捡取（只捡极品/高级/稀世）本身依赖自动捡取，且构造与 ApplyPremiumPickLinkage
                    // 里会把自动捡取强行拉回 true，与 Tab 手动捡取冲突，这里一并关掉。
                    if (_pickGrade > 0)
                    {
                        _suppressPickGradeEvent = true;
                        try
                        {
                            _pickGrade = 0;
                            if (ChkPickGrade1 != null) ChkPickGrade1.Checked = false;
                            if (ChkPickGrade2 != null) ChkPickGrade2.Checked = false;
                            if (ChkPickGrade3 != null) ChkPickGrade3.Checked = false;
                            SaveRolePremium(0);
                        }
                        finally
                        {
                            _suppressPickGradeEvent = false;
                        }
                        if (GameScene.Game != null)
                            GameScene.Game.ReceiveChat("已切换为 Tab 手动捡取，快速自动捡取与三档捡取已关闭", MessageType.System);
                    }
                }
                finally
                {
                    _suppressTabPickEvent = false;
                }
            }
            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                Size size1;
                if (GroupNormal != null)
                {
                    GroupNormal.Location = new Point(10, 0);
                    BigPatchDialog.DXGroupBox groupNormal = GroupNormal;
                    size1 = Size;
                    int width = (size1.Width - 40) / 3;
                    size1 = GroupNormal.Size;
                    int height = size1.Height;
                    Size size2 = new Size(width, height);
                    groupNormal.Size = size2;
                }
                if (GroupWar != null)
                {
                    BigPatchDialog.DXGroupBox groupWar1 = GroupWar;
                    size1 = Size;
                    int width1 = (size1.Width - 40) / 3;
                    size1 = GroupWar.Size;
                    int height = size1.Height;
                    Size size2 = new Size(width1, height);
                    groupWar1.Size = size2;
                    BigPatchDialog.DXGroupBox groupWar2 = GroupWar;
                    int x = GroupNormal.Location.X;
                    size1 = GroupNormal.Size;
                    int width2 = size1.Width;
                    Point point = new Point(x + width2 + 10, 0);
                    groupWar2.Location = point;
                }
                if (GroupItem != null)
                {
                    BigPatchDialog.DXGroupBox groupItem1 = GroupItem;
                    int x = GroupWar.Location.X;
                    size1 = GroupWar.Size;
                    int width1 = size1.Width;
                    Point point = new Point(x + width1 + 10, 0);
                    groupItem1.Location = point;
                    BigPatchDialog.DXGroupBox groupItem2 = GroupItem;
                    size1 = Size;
                    int width2 = (size1.Width - 40) / 3;
                    size1 = GroupItem.Size;
                    int height = size1.Height;
                    Size size2 = new Size(width2, height);
                    groupItem2.Size = size2;
                }
                Point location;
                if (GroupWeather != null)
                {
                    BigPatchDialog.DXGroupBox groupWeather1 = GroupWeather;
                    int x = GroupWar.Location.X;
                    location = GroupWar.Location;
                    int y1 = location.Y;
                    size1 = GroupWar.Size;
                    int height1 = size1.Height;
                    int y2 = y1 + height1;
                    Point point = new Point(x, y2);
                    groupWeather1.Location = point;
                    BigPatchDialog.DXGroupBox groupWeather2 = GroupWeather;
                    size1 = GroupWar.Size;
                    int width = size1.Width;
                    size1 = GroupWeather.Size;
                    int height2 = size1.Height;
                    Size size2 = new Size(width, height2);
                    groupWeather2.Size = size2;
                }
                //if (GroupAutoAttack != null)
                //{
                //    BigPatchDialog.DXGroupBox groupAutoAttack1 = GroupAutoAttack;
                //    location = GroupItem.Location;
                //    int x = location.X;
                //    location = GroupItem.Location;
                //    int y1 = location.Y;
                //    size1 = GroupItem.Size;
                //    int height1 = size1.Height;
                //    int y2 = y1 + height1 + 10;
                //    Point point = new Point(x, y2);
                //    groupAutoAttack1.Location = point;
                //    BigPatchDialog.DXGroupBox groupAutoAttack2 = GroupAutoAttack;
                //    size1 = GroupItem.Size;
                //    int width = size1.Width;
                //    size1 = GroupAutoAttack.Size;
                //    int height2 = size1.Height;
                //    Size size2 = new Size(width, height2);
                //    groupAutoAttack2.Size = size2;
                //}
                if (GroupMouseMiddle != null)
                {
                    BigPatchDialog.DXGroupBox groupMouseMiddle1 = GroupMouseMiddle;
                    location = GroupItem.Location;
                    int x = location.X;
                    location = GroupItem.Location;
                    int y1 = location.Y;
                    size1 = GroupItem.Size;
                    int height1 = size1.Height;
                    int y2 = y1 + height1 + 10;
                    Point point = new Point(x, y2);
                    groupMouseMiddle1.Location = point;
                    BigPatchDialog.DXGroupBox groupMouseMiddle2 = GroupMouseMiddle;
                    size1 = GroupItem.Size;
                    int width = size1.Width;
                    size1 = GroupMouseMiddle.Size;
                    int height2 = size1.Height;
                    Size size2 = new Size(width, height2);
                    groupMouseMiddle2.Size = size2;
                }
                if (RefreshBag != null)
                {
                    location = GroupMouseMiddle.Location;
                    int x = location.X;
                    location = GroupMouseMiddle.Location;
                    int y1 = location.Y;
                    size1 = GroupMouseMiddle.Size;
                    int height = size1.Height;
                    int y2 = y1 + height + 10;
                    RefreshBag.Location = new Point(x + 5, y2);
                }
                if (ReloadConfig == null)
                    return;
                location = RefreshBag.Location;
                int x1 = location.X;
                size1 = RefreshBag.Size;
                int width3 = size1.Width;
                int x2 = x1 + width3 + 20;
                location = RefreshBag.Location;
                int y = location.Y;
                ReloadConfig.Location = new Point(x2, y);
                
                // 调整特殊命令控件位置：挪到中间「战斗」列下方（原在右列最底部，超出框体）
                if (LabCommand != null && CombCmdBox != null && BtSubmit != null)
                {
                    int cmdX = GroupWar.Location.X + 8;
                    int cmdLabelY = GroupWar.Location.Y + GroupWar.Size.Height + 8;

                    LabCommand.Location = new Point(cmdX, cmdLabelY);

                    int cmdComboY = cmdLabelY + LabCommand.Size.Height + 4;

                    CombCmdBox.Size = new Size(90, 18);
                    CombCmdBox.Location = new Point(cmdX, cmdComboY);

                    int cmdButtonX = cmdX + CombCmdBox.Size.Width + 4;
                    BtSubmit.Location = new Point(cmdButtonX, cmdComboY);
                }
            }

            public struct CHK_ITEM_SET
            {
                public string name;
                public bool state;
                public EventHandler<EventArgs> method;
            }
        }

        public class DXPlayerHelperTab : DXTab
        {
            public BigPatchDialog.DXGroupBox Warrior;
            public DXCheckBox AutoFlamingSword;
            public DXCheckBox AutoDragobRise;
            public DXCheckBox AutoBladeStorm;
            public DXCheckBox AutoSwiftBlade;
            public DXCheckBox AutoThunderStrike;
            public DXCheckBox AutoDefiance;
            public DXCheckBox AutoMight;
            public DXCheckBox AutoReflectDamage;
            public DXCheckBox AutoEndurance;
            public DXCheckBox AutoHalfMoon;
            public DXCheckBox AutoDestructiveSurge;


            public DXCheckBox AutoThreeAct;
            public DXComboBox ThreeAct;
            public DXCheckBox AutoFourAct;
            public DXComboBox FourAct;
            public DXCheckBox AutoFiveAct;
            public DXComboBox FiveAct;
            public BigPatchDialog.DXGroupBox Wizard;
            public DXCheckBox AutoMagicShield;
            public DXComboBox ComboAutoShield;
            public DXCheckBox AutoRenounce;
            public DXCheckBox AutoThunder;
            //public DXCheckBox AutoSuperiorMagicShield;
            public DXCheckBox AutoWizardSkill;
            public BigPatchDialog.DXGroupBox Taoist;
            public DXCheckBox AutoPoisonDust;
            public DXCheckBox AutoAmulet;
            public DXCheckBox AutoCelestial;
            public DXCheckBox AutoTaoistSkill;
            public DXCheckBox AutoStrengthOfFaith;
            public DXCheckBox AutoLifeSteal;
            public DXCheckBox AutoMagicResistance;
            public DXCheckBox AutoResilience;
            public DXCheckBox AutoElementalSuperiority;
            public DXCheckBox AutoBloodLust;
            public DXCheckBox AutoKeepLife;


            public BigPatchDialog.DXGroupBox Assassin;
            public DXCheckBox AutoFourFlowers;
            public DXCheckBox AutoEvasion;
            public DXCheckBox AutoRagingWind;
            public BigPatchDialog.DXGroupBox AutoSkill;
            public DXComboBox CombSkill1 { get; set; }
            public DXNumberBox NumbSkill1;
            public DXCheckBox AutoSkill_1;
            public DXComboBox CombSkill2;
            public DXNumberBox NumbSkill2;
            public DXCheckBox AutoSkill_2;
            public DXCheckBox ChkBufTimer;
            public DXCheckBox ChkAutoAddEnemy;
            public DXCheckBox ChkPkMode;
            public DXCheckBox ChkPkDrink;
            
            // 新增：暂停辅助功能checkbox
            public DXCheckBox ChkPauseAutoSkills;
            
            public BigPatchDialog.DXGroupBox Android;
            public DXLabel TimeLable;
            public DXCheckBox AndroidPlayer;
            // C163：禁挂机地图上的提示文字（复选框置灰不可点，文字保留）
            public DXLabel GuajiDisabledLabel;
            public DXCheckBox AndroidPickUp;
            public DXCheckBox AndroidPoisonDust;
            public DXCheckBox AndroidEluded;
            public DXCheckBox AndroidBackCastle;
            public DXComboBox AndroidSkills;
            public DXCheckBox AndroidLongRange;
            public DXButton AndroidMode1, AndroidMode2, AndroidMode3;
            public DXNumberBox AndroidBackCastleMinPHValue;
            public DXCheckBox AndroidMinPHBackCastle;
            public DXNumberBox AndroidRandomMinPHValue;
            public DXCheckBox AndroidMinPHRandom;
            public DXNumberBox TimeBoxRandom;
            public DXCheckBox ChkAutoRandom;
            public DXNumberBox ExpTimeBoxRandom;
            public DXCheckBox ExpAutoRandom;
            public DXLabel SummerLabelEx, SummerLabelKill, SummerLabelGold, SummerLabelHuntGold, SummerLabelExfen, SummerLabelKillfen, SummerLabelGoldfen, SummerLabelHuntGoldfen, Guajishijian;
            public int skilledCount, LastGainExp;
            public decimal totalExperience, totalGold, totalHuntGold, totalExperiencefen, totalGoldfen, totalHuntGoldfen;
            private static DateTime LastTimes = DateTime.Now;
            private static DateTime LastGainEx = DateTime.Now;
            public DateTime _ProtectTime;


            /// <summary>3.0.0.106-C23：刷新三个挂机范围模式按钮的高亮状态。</summary>
            public void RefreshHangModeButtons()
            {
                int mode = Config.挂机范围模式;
                SetHangModeButtonState(AndroidMode1, mode == 1);
                SetHangModeButtonState(AndroidMode2, mode == 2);
                SetHangModeButtonState(AndroidMode3, mode == 3);
            }

            private static void SetHangModeButtonState(DXButton button, bool active)
            {
                if (button == null) return;
                button.Label.ForeColour = active ? Color.FromArgb(255, 216, 112) : Color.FromArgb(220, 220, 220);
            }

            public DXPlayerHelperTab()
            {
                DXGroupBox dxGroupBox1 = new DXGroupBox();
                dxGroupBox1.Parent = this;
                dxGroupBox1.Size = new Size(120, 32);
                dxGroupBox1.Location = new Point(10, 0);
                dxGroupBox1.Name.Text = "战士";
                dxGroupBox1.Visible = false;
                Warrior = dxGroupBox1;
                DXGroupBox dxGroupBox2 = new DXGroupBox();
                dxGroupBox2.Parent = this;
                dxGroupBox2.Size = new Size(120, 32);
                dxGroupBox2.Location = new Point(10, 0);
                dxGroupBox2.Name.Text = "法师";
                dxGroupBox2.Visible = false;
                Wizard = dxGroupBox2;
                DXGroupBox dxGroupBox3 = new DXGroupBox();
                dxGroupBox3.Parent = this;
                dxGroupBox3.Size = new Size(120, 32);
                dxGroupBox3.Location = new Point(10, 0);
                dxGroupBox3.Name.Text = "道士";
                dxGroupBox3.Visible = false;
                Taoist = dxGroupBox3;
                DXGroupBox dxGroupBox4 = new DXGroupBox();
                dxGroupBox4.Parent = this;
                dxGroupBox4.Size = new Size(120, 32);
                dxGroupBox4.Location = new Point(10, 0);
                dxGroupBox4.Name.Text = "刺客";
                dxGroupBox4.Visible = false;
                Assassin = dxGroupBox4;
                DXGroupBox dxGroupBox5 = new DXGroupBox();
                dxGroupBox5.Parent = this;
                dxGroupBox5.Size = new Size(120, 32);
                dxGroupBox5.Location = new Point(10, 0);
                dxGroupBox5.Name.Text = "自动技能";
                AutoSkill = dxGroupBox5;
                DXGroupBox dxGroupBox6 = new DXGroupBox();
                dxGroupBox6.Parent = this;
                dxGroupBox6.Size = new Size(120, 32);
                dxGroupBox6.Location = new Point(130, 0);
                dxGroupBox6.Name.Text = "挂机";
                dxGroupBox6.Visible = true;

                Android = dxGroupBox6;
   
                int x1 = 15;
                int num1 = 5;
                int y1; 
                AutoFlamingSword = CreateCheckBox(Warrior, "自动烈火", x1, y1 = num1 + 25, ((o, e) => Config.自动烈火 = AutoFlamingSword.Checked), Config.自动烈火);
                AutoFlamingSword.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue(new AutoFightConfChanged()
                    {
                        Enabled = AutoFlamingSword.Checked,
                        Slot = AutoSetConf.SetFlamingSwordBox
                    });
                });
                AutoDragobRise = CreateCheckBox(Warrior, "自动翔空", x1 + 120, y1, ((o, e) => Config.自动翔空 = AutoDragobRise.Checked), Config.自动翔空);
                AutoDragobRise.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue(new AutoFightConfChanged()
                    {
                        Enabled = AutoDragobRise.Checked,
                        Slot = AutoSetConf.SetDragobRiseBox
                    });
                });
                int y2;
                AutoBladeStorm = CreateCheckBox(Warrior, "自动莲月", x1, y2 = y1 + 25, ((o, e) => Config.自动莲月 = AutoBladeStorm.Checked), Config.自动莲月);
                AutoBladeStorm.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue(new AutoFightConfChanged()
                    {
                        Enabled = AutoBladeStorm.Checked,
                        Slot = AutoSetConf.SetBladeStormBox
                    });
                });

                int num2;
                AutoMight = CreateCheckBox(Warrior, "自动破血", x1, num2 = y2 + 35, ((o, e) => {
                    
                    Config.自动破血 = AutoMight.Checked;
                }), Config.自动破血);
                AutoDefiance = CreateCheckBox(Warrior, "自动铁布衫", x1 + 120, num2, ((o, e) => {
                    Config.自动铁布衫 = AutoDefiance.Checked;

                }), Config.自动铁布衫);
                AutoEndurance = CreateCheckBox(Warrior, "自动金刚之躯", x1, num2 = num2 + 25, ((o, e) => {

                    Config.自动金刚之躯 = AutoEndurance.Checked;
                }), Config.自动金刚之躯);
                AutoReflectDamage = CreateCheckBox(Warrior, "自动移花接木", x1 + 120, num2, ((o, e) => {

                    Config.自动移花接木 = AutoReflectDamage.Checked;
                }), Config.自动移花接木);


                AutoDestructiveSurge = CreateCheckBox(Warrior, "智能十方斩", x1, num2 = num2 + 35, ((o, e) => {

                    Config.自动十方斩 = AutoDestructiveSurge.Checked;
                }), Config.自动十方斩);
                AutoHalfMoon = CreateCheckBox(Warrior, "智能半月弯刀", x1 + 120, num2, ((o, e) => {

                    Config.自动半月弯刀 = AutoHalfMoon.Checked;
                }), Config.自动半月弯刀);


                AutoSwiftBlade = CreateCheckBox(Warrior, "自动快刀斩马", x1, num2 = num2 + 25, ((o, e) => Config.自动快刀斩马 = AutoSwiftBlade.Checked), Config.自动快刀斩马);
                AutoSwiftBlade.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue(new AutoFightConfChanged()
                    {
                        Enabled = AutoSwiftBlade.Checked,
                        Slot = AutoSetConf.SetSwiftBladeBox
                    });
                });

                AutoThunderStrike = CreateCheckBox(Warrior, "自动天雷锤", x1 + 120, num2, ((o, e) => Config.自动天雷锤 = AutoThunderStrike.Checked), Config.自动天雷锤);
                AutoThunderStrike.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;
                    CEnvir.Enqueue(new AutoFightConfChanged()
                    {
                        Enabled = AutoThunderStrike.Checked,
                        Slot = AutoSetConf.SetThunderStrikeBox
                    });
                });

                int num3 = 5;
                int num4;
                // 2026-12-09：战士高阶技能自动化（多项同时到时间时，屠龙斩 > 魔魂天咒 > 旋风斩）
                CreateCheckBox(Warrior, "自动明王降世", x1, num2 = num2 + 35, ((o, e) => Config.自动明王降世 = ((DXCheckBox)o).Checked), Config.自动明王降世);
                CreateCheckBox(Warrior, "智能君临步", x1 + 120, num2, ((o, e) => Config.自动君临步 = ((DXCheckBox)o).Checked), Config.自动君临步);
                CreateCheckBox(Warrior, "自动屠龙斩", x1, num2 = num2 + 25, ((o, e) => Config.自动屠龙斩 = ((DXCheckBox)o).Checked), Config.自动屠龙斩);
                CreateCheckBox(Warrior, "自动魔魂天咒", x1 + 120, num2, ((o, e) => Config.自动魔魂天咒 = ((DXCheckBox)o).Checked), Config.自动魔魂天咒);
                CreateCheckBox(Warrior, "自动旋风斩", x1, num2 = num2 + 25, ((o, e) => Config.自动旋风斩 = ((DXCheckBox)o).Checked), Config.自动旋风斩);
                CreateCheckBox(Warrior, "自动天魔附体", x1 + 120, num2, ((o, e) => Config.自动天魔附体 = ((DXCheckBox)o).Checked), Config.自动天魔附体);
                CreateCheckBox(Warrior, "自动神力爆发", x1, num2 = num2 + 25, ((o, e) => Config.自动神力爆发战士 = ((DXCheckBox)o).Checked), Config.自动神力爆发战士);
                AutoMagicShield = CreateCheckBox(Wizard, "自动盾", x1, num4 = num3 + 25, ((o, e) => Config.自动魔法盾 = AutoMagicShield.Checked), Config.自动魔法盾);

                // 三选一：魔法盾 / 魔光盾 / 护身法盾，只能选一个（默认取当前可用的最高级盾）
                ComboAutoShield = new DXComboBox
                {
                    Parent = Wizard,
                    Location = new Point(x1 + 90, num4 + 2),
                    Size = new Size(130, DXComboBox.DefaultNormalHeight),
                };

                DXListBoxItem shieldItem0 = new DXListBoxItem();
                shieldItem0.Parent = ComboAutoShield.ListBox;
                shieldItem0.Label.Text = "魔法盾";
                shieldItem0.Item = 0;

                DXListBoxItem shieldItem1 = new DXListBoxItem();
                shieldItem1.Parent = ComboAutoShield.ListBox;
                shieldItem1.Label.Text = "魔光盾";
                shieldItem1.Item = 1;

                DXListBoxItem shieldItem2 = new DXListBoxItem();
                shieldItem2.Parent = ComboAutoShield.ListBox;
                shieldItem2.Label.Text = "护身法盾";
                shieldItem2.Item = 2;

                ComboAutoShield.SelectedItemChanged += ((o, e) =>
                {
                    if (ComboAutoShield.SelectedItem != null)
                        Config.自动盾选择 = (int)ComboAutoShield.SelectedItem;
                });
                ComboAutoShield.ListBox.SelectItem(Config.自动盾选择);

                //AutoMagicShield.CheckedChanged += ((o, e) =>
                //{
                //    AutoMagicShield_CheckedChanged();
                //});
                int num5;
                AutoRenounce = CreateCheckBox(Wizard, "自动凝血", x1, num5 = num4 + 25, ((o, e) => Config.自动凝血 = AutoRenounce.Checked), Config.自动凝血);
                AutoThunder = CreateCheckBox(Wizard, "自动天打雷劈", x1, num2 = num5 + 25, ((o, e) => Config.自动天打雷劈 = AutoThunder.Checked), Config.自动天打雷劈);
                //AutoSuperiorMagicShield = BigPatchDialog.CreateCheckBox(Wizard, "自动魔光盾", x1, num2 = num2 + 25, ((o, e) => Config.自动魔光盾 = AutoSuperiorMagicShield.Checked), Config.自动魔光盾);
                //AutoSuperiorMagicShield.CheckedChanged += ((o, e) =>
                //{
                //    AutoSuperiorMagicShield_CheckedChanged();
                //});

                AutoWizardSkill = CreateCheckBox(Wizard, "自动连续技能", x1, num2 = num2 + 25, ((o, e) => Config.自动法师连续技能 = AutoWizardSkill.Checked), Config.自动法师连续技能);

                // 焚魂魔功(234)：自动以血换法术伤害（嗜血 buff）
                CreateCheckBox(Wizard, "自动焚魂魔功", x1, num2 = num2 + 25, ((o, e) => Config.自动焚魂魔功 = ((DXCheckBox)o).Checked), Config.自动焚魂魔功);

                // 神力爆发(128)：法师终极爆发 buff，自动保持
                CreateCheckBox(Wizard, "自动神力爆发", x1, num2 = num2 + 25, ((o, e) => Config.自动神力爆发法师 = ((DXCheckBox)o).Checked), Config.自动神力爆发法师);


                int num6 = 5 + 25;
                //int num7;
                AutoPoisonDust = CreateCheckBox(Taoist, "自动换毒", x1, num6, ((o, e) => Config.自动换毒 = AutoPoisonDust.Checked), Config.自动换毒);
                AutoAmulet = CreateCheckBox(Taoist, "自动换符", x1 + 120, num6, ((o, e) => Config.自动换符 = AutoAmulet.Checked), Config.自动换符);
                AutoCelestial = CreateCheckBox(Taoist, "自动阴阳盾", x1, num6 += 25, ((o, e) => Config.自动阴阳盾 = AutoCelestial.Checked), Config.自动阴阳盾);
                AutoTaoistSkill = CreateCheckBox(Taoist, "自动连续技能", x1 + 120, num6, ((o, e) => Config.自动道士连续技能 = AutoTaoistSkill.Checked), Config.自动道士连续技能);
                AutoLifeSteal = CreateCheckBox(Taoist, "自动吸星大法", x1, num6 += 25, ((o, e) => Config.自动吸星大法 = AutoLifeSteal.Checked), Config.自动吸星大法);
                AutoMagicResistance = CreateCheckBox(Taoist, "自动施放幽灵盾", x1 + 120, num6, ((o, e) => Config.自动施放幽灵盾 = AutoMagicResistance.Checked), Config.自动施放幽灵盾);

                AutoStrengthOfFaith = CreateCheckBox(Taoist, "有宠物时自动移花接玉", x1, num6 += 25, ((o, e) => Config.有宠物时自动移花接玉 = AutoStrengthOfFaith.Checked), Config.有宠物时自动移花接玉);
                AutoResilience = CreateCheckBox(Taoist, "自动施放神圣战甲", x1, num6 += 25, ((o, e) => Config.自动施放神圣战甲术 = AutoResilience.Checked), Config.自动施放神圣战甲术);
                AutoBloodLust = CreateCheckBox(Taoist, "自动给宠物施放猛虎强势", x1, num6 += 25, ((o, e) => Config.自动给宠物施放猛虎强势 = AutoBloodLust.Checked), Config.自动给宠物施放猛虎强势);
                AutoElementalSuperiority = CreateCheckBox(Taoist, "自动施放强魔震法", x1, num6 += 25, ((o, e) => Config.自动强魔震法 = AutoElementalSuperiority.Checked), Config.自动强魔震法);
                AutoKeepLife = CreateCheckBox(Taoist, "生命低于一半时自动施展秒影并恢复血量", x1, num6 += 25, ((o, e) => Config.自动施展秒影恢复血量 = AutoKeepLife.Checked), Config.自动施展秒影恢复血量);
                CreateCheckBox(Taoist, "自动召唤宝宝（高→低各一只）", x1, num6 += 25, ((o, e) => Config.自动召唤宝宝 = ((DXCheckBox)o).Checked), Config.自动召唤宝宝);
                CreateCheckBox(Taoist, "自动神灵守护", x1 + 120, num6, ((o, e) => Config.自动神灵守护 = ((DXCheckBox)o).Checked), Config.自动神灵守护);
                CreateCheckBox(Taoist, "自动苍龙护体", x1, num6 += 25, ((o, e) => Config.自动苍龙护体 = ((DXCheckBox)o).Checked), Config.自动苍龙护体);
                CreateCheckBox(Taoist, "自动道力魔盾", x1 + 120, num6, ((o, e) => Config.自动道力魔盾 = ((DXCheckBox)o).Checked), Config.自动道力魔盾);
                CreateCheckBox(Taoist, "自动神力爆发", x1, num6 += 25, ((o, e) => Config.自动神力爆发道士 = ((DXCheckBox)o).Checked), Config.自动神力爆发道士);


                int num9 = 5;
                int num10;
                AutoFourFlowers = CreateCheckBox(Assassin, "自动四花", x1, num10 = num9 + 25, ((o, e) => Config.自动四花 = AutoFourFlowers.Checked), Config.自动四花);
                int num11;
                AutoEvasion = CreateCheckBox(Assassin, "自动风之闪避", x1, num11 = num10 + 25, ((o, e) => Config.自动风之闪避 = AutoEvasion.Checked), Config.自动风之闪避);
                AutoRagingWind = CreateCheckBox(Assassin, "自动风之守护", x1, num2 = num11 + 25, ((o, e) => Config.自动风之守护 = AutoRagingWind.Checked), Config.自动风之守护);
                CreateCheckBox(Assassin, "自动激励", x1, num2 += 25, ((o, e) => Config.自动激励 = ((DXCheckBox)o).Checked), Config.自动激励);
                CreateCheckBox(Assassin, "自动神力爆发", x1, num2 += 25, ((o, e) => Config.自动神力爆发刺客 = ((DXCheckBox)o).Checked), Config.自动神力爆发刺客);
                CreateCheckBox(Assassin, "自动一闪", x1, num2 += 25, ((o, e) => Config.自动一闪 = ((DXCheckBox)o).Checked), Config.自动一闪);
                CreateCheckBox(Assassin, "自动心机一转", x1, num2 += 25, ((o, e) => Config.自动心机一转 = ((DXCheckBox)o).Checked), Config.自动心机一转);
                int y3 = 35;
                DXLabel dxLabel1 = new DXLabel();
                dxLabel1.AutoSize = true;
                dxLabel1.Parent = AutoSkill;
                dxLabel1.Text = "技能Ⅰ";
                dxLabel1.Hint = "根据定义的时间间隔(秒单位)自动释放技能";
                DXLabel dxLabel2 = dxLabel1;
                dxLabel2.Location = new Point(x1, y3);
                DXComboBox dxComboBox1 = new DXComboBox();
                dxComboBox1.Parent = AutoSkill;
                dxComboBox1.Size = new Size(90, 18);
                CombSkill1 = dxComboBox1;
                CombSkill1.Location = new Point(dxLabel2.Location.X + dxLabel2.Size.Width + 5, y3);
                CombSkill1.SelectedItemChanged += ((o, e) =>
                {
                    MagicType selectedItem = (MagicType)CombSkill1.SelectedItem;
                    foreach (MagicInfo magicInfo in (IEnumerable<MagicInfo>)Globals.MagicInfoList.Binding)
                    {
                        if (magicInfo.Magic == selectedItem)
                        {
                            Config.自动技能1 = selectedItem;
                            if (NumbSkill1.Value >= (long)(magicInfo.Delay / 1000))
                                break;
                            NumbSkill1.Value = (long)(magicInfo.Delay / 1000);
                            break;
                        }
                    }
                });
                DXNumberBox dxNumberBox1 = new DXNumberBox();
                dxNumberBox1.Parent = AutoSkill;
                dxNumberBox1.Size = new Size(80, 20);
                dxNumberBox1.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox1.MaxValue = 50000L;
                dxNumberBox1.MinValue = 0L;
                dxNumberBox1.Value = Config.自动技能1多长时间使用一次;
                dxNumberBox1.UpButton.Location = new Point(63, 1);
                NumbSkill1 = dxNumberBox1;
                NumbSkill1.ValueTextBox.ValueChanged += ((o, e) => Config.自动技能1多长时间使用一次 = NumbSkill1.Value);
                DXNumberBox numbSkill1 = NumbSkill1;
                Point location1 = CombSkill1.Location;
                int x2 = location1.X + CombSkill1.Size.Width + 5;
                location1 = CombSkill1.Location;
                int y4 = location1.Y;
                Point point1 = new Point(x2, y4);
                numbSkill1.Location = point1;
                DXCheckBox dxCheckBox1 = new DXCheckBox();
                dxCheckBox1.AutoSize = true;
                dxCheckBox1.Parent = AutoSkill;
                dxCheckBox1.Checked = Config.是否开启自动技能1;
                dxCheckBox1.Hint = "自动技能\x2460";
                Point location2 = NumbSkill1.Location;
                int x3 = location2.X + NumbSkill1.Size.Width + 5;
                location2 = NumbSkill1.Location;
                int y5 = location2.Y + 2;
                dxCheckBox1.Location = new Point(x3, y5);
                AutoSkill_1 = dxCheckBox1;
                AutoSkill_1.CheckedChanged += ((o, e) => Config.是否开启自动技能1 = AutoSkill_1.Checked);
                int y6 = y3 + 25;
                DXLabel dxLabel3 = new DXLabel();
                dxLabel3.Parent = AutoSkill;
                dxLabel3.Text = "技能Ⅱ";
                dxLabel3.Hint = "根据定义的时间间隔(秒单位)自动释放技能";
                DXLabel dxLabel4 = dxLabel3;
                dxLabel4.Location = new Point(x1, y6);
                DXComboBox dxComboBox2 = new DXComboBox();
                dxComboBox2.Parent = AutoSkill;
                dxComboBox2.Size = new Size(90, 18);
                CombSkill2 = dxComboBox2;
                DXComboBox combSkill2 = CombSkill2;
                Point location3 = dxLabel4.Location;
                int x4 = location3.X + dxLabel4.Size.Width + 5;
                location3 = dxLabel4.Location;
                int y7 = location3.Y;
                Point point2 = new Point(x4, y7);
                combSkill2.Location = point2;
                CombSkill2.SelectedItemChanged += ((o, e) =>
                {
                    MagicType selectedItem = (MagicType)CombSkill2.SelectedItem;
                    foreach (MagicInfo magicInfo in (IEnumerable<MagicInfo>)Globals.MagicInfoList.Binding)
                    {
                        if (magicInfo.Magic == selectedItem)
                        {
                            Config.自动技能2 = selectedItem;
                            if (NumbSkill2.Value >= (long)(magicInfo.Delay / 1000))
                                break;
                            NumbSkill2.Value = (long)(magicInfo.Delay / 1000);
                            break;
                        }
                    }
                });
                DXNumberBox dxNumberBox2 = new DXNumberBox();
                dxNumberBox2.Parent = AutoSkill;
                dxNumberBox2.Size = new Size(80, 20);
                dxNumberBox2.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox2.MaxValue = 50000L;
                dxNumberBox2.MinValue = 0L;
                dxNumberBox2.Value = Config.自动技能2多长时间使用一次;
                dxNumberBox2.UpButton.Location = new Point(63, 1);
                NumbSkill2 = dxNumberBox2;
                NumbSkill2.ValueTextBox.ValueChanged += ((o, e) => Config.自动技能2多长时间使用一次 = NumbSkill2.Value);
                DXNumberBox numbSkill2 = NumbSkill2;
                Point location4 = CombSkill2.Location;
                int x5 = location4.X + CombSkill2.Size.Width + 5;
                location4 = CombSkill2.Location;
                int y8 = location4.Y;
                Point point3 = new Point(x5, y8);
                numbSkill2.Location = point3;
                DXCheckBox dxCheckBox2 = new DXCheckBox();
                dxCheckBox2.AutoSize = true;
                dxCheckBox2.Parent = AutoSkill;
                dxCheckBox2.Checked = Config.是否开启自动技能2;
                dxCheckBox2.Hint = "自动技能\x2461";
                Point location5 = NumbSkill2.Location;
                int x6 = location5.X + NumbSkill2.Size.Width + 5;
                location5 = NumbSkill2.Location;
                int y9 = location5.Y + 2;
                dxCheckBox2.Location = new Point(x6, y9);
                AutoSkill_2 = dxCheckBox2;
                AutoSkill_2.CheckedChanged += ((o, e) => Config.是否开启自动技能2 = AutoSkill_2.Checked);
                AutoSkill.Size = new Size(125, y6 + 25 + 5);
                
                // 新增：暂停以上辅助功能checkbox（替代原来的特殊命令）
                ChkPauseAutoSkills = CreateCheckBox(this, "暂停以上全部辅助、定时施法", 15, 30, 
                    ((o, e) => Config.暂停辅助功能 = ChkPauseAutoSkills.Checked), 
                    Config.暂停辅助功能);
                ChkPauseAutoSkills.Hint = "勾选后将暂停所有职业技能辅助功能和自动施法，但保留设置";
                
                int x7 = 15;
                // C163：原来「开始挂机」勾选框放在剩余时间同一行的 x7+170 处，
                // 而剩余时间文案是动态长串（例：332 小时 45 分钟 53 秒），
                // 直接把勾选框盖住，玩家看不到也点不到 —— 这就是“挂机的勾选按钮不见了”。
                // 现在把它单独占一行放在最上面，剩余时间整体下移一行。
                int y10 = 48;
                DXLabel dxLabel6 = new DXLabel();
                dxLabel6.Parent = Android;
                dxLabel6.Text = "剩时间:";
                dxLabel6.Outline = true;
                dxLabel6.Location = new Point(x7, y10);
                DXLabel dxLabel7 = dxLabel6;
                DXLabel dxLabel8 = new DXLabel();
                dxLabel8.Text = "";
                dxLabel8.Outline = true;
                dxLabel8.Parent = Android;
                dxLabel8.Border = false;
                dxLabel8.BorderColour = Color.Green;
                int x8 = dxLabel7.Location.X;
                Size size = dxLabel7.Size;
                int width1 = size.Width;
                dxLabel8.Location = new Point(x8 + width1 - 8, y10);
                dxLabel8.ForeColour = Color.Cyan;
                TimeLable = dxLabel8;
                AndroidPlayer = CreateCheckBox(Android, "开始挂机", x7, 24, ((o, e) => Config.开始挂机 = AndroidPlayer.Checked), Config.开始挂机);

                // C163：禁挂机地图不再把勾选框藏起来（玩家会以为功能不见了），
                // 改成「文字保留 + 勾选框置灰不可点 + 右侧给出提示」
                GuajiDisabledLabel = new DXLabel();
                GuajiDisabledLabel.Parent = Android;
                GuajiDisabledLabel.Text = "本图不允许挂机";
                GuajiDisabledLabel.Outline = true;
                GuajiDisabledLabel.ForeColour = Color.FromArgb(255, 150, 60);
                GuajiDisabledLabel.Location = new Point(x7 + 78, 26);
                GuajiDisabledLabel.Visible = false;
                AndroidPlayer.CheckedChanged += ((o, e) =>
                {
                    if (GameScene.Game.Observer)
                        return;

                    if (AndroidPlayer.Checked)
                    {
                        if (GameScene.Game.User.AutoTime == 0L)
                        {
                            AndroidPlayer.Checked = false;
                        }
                        // ！ 修复：不允许挂机的地图拒绝从 UI 开启挂机（与快捷键路径 GameScene.cs:1808 一致）
                        else if (GameScene.Game.MapControl?.MapInfo != null && !GameScene.Game.MapControl.MapInfo.AllowRT)
                        {
                            AndroidPlayer.Checked = false;
                            GameScene.Game.ReceiveChat("目前您在不允许使用自动打怪功能的地图，因此不能挂机", MessageType.System);
                        }
                        else
                        {
                            // 3.0.0.106-C23：手填坐标框已删除，开启挂机时用角色当前位置做挂机中心
                            if (Config.挂机范围模式 > 0)
                            {
                                if (Config.范围距离 <= 0) Config.范围距离 = 15;
                                if (GameScene.Game.User != null)
                                    Config.范围挂机坐标 = new Point(GameScene.Game.User.CurrentLocation.X, GameScene.Game.User.CurrentLocation.Y);
                            }

                            GameScene.Game.ReceiveChat("开始挂机", MessageType.System);
                            CEnvir.Enqueue(new AutoFightConfChanged()
                            {
                                Enabled = AndroidPlayer.Checked,
                                Slot = AutoSetConf.SetAutoOnHookBox
                            });
                        }
                    }
                    else
                    {
                        GameScene.Game.ReceiveChat("结束挂机", MessageType.System);
                        CEnvir.Enqueue(new AutoFightConfChanged()
                        {
                            Enabled = AndroidPlayer.Checked,
                            Slot = AutoSetConf.SetAutoOnHookBox
                        });
                    }
                });
                int y11;
                AndroidPoisonDust = CreateCheckBox(Android, "自动上毒", x7, y11 = y10 + 25, ((o, e) => Config.自动上毒 = AndroidPoisonDust.Checked), Config.自动上毒);
                AndroidEluded = CreateCheckBox(Android, "自动躲避", x7 + 85, y11, ((o, e) => Config.自动躲避 = AndroidEluded.Checked), Config.自动躲避);
                int num13;
                AndroidBackCastle = CreateCheckBox(Android, "死亡回城", x7 + 170, num13 = y11, ((o, e) => Config.死亡回城 = AndroidBackCastle.Checked), Config.死亡回城);
                int y12;


                // 是否远战挂机复选框
                AndroidLongRange = CreateCheckBox(Android, "法系挂机", x7, y12 = num13 + 25, ((o, e) => Config.是否远战挂机 = AndroidLongRange.Checked), Config.是否远战挂机);

                // 挂机技能下拉框
                DXLabel dxLabelSkill = new DXLabel();
                dxLabelSkill.Parent = Android;
                dxLabelSkill.Text = "技能";
                dxLabelSkill.Outline = true;
                dxLabelSkill.Location = new Point(x7 + 70, y12);
                
                DXComboBox dxComboBox4 = new DXComboBox();
                dxComboBox4.Parent = Android;
                dxComboBox4.Size = new Size(120, 18);
                dxComboBox4.Location = new Point(x7 + 70 + dxLabelSkill.Size.Width + 5, y12);
                AndroidSkills = dxComboBox4;
                AndroidSkills.SelectedItemChanged += ((o, e) => 
                {
                    if (AndroidSkills.ListBox.SelectedItem == null || AndroidSkills.ListBox.SelectedItem.Item == null)
                    {
                        // 选择了"不使用技能"
                        Config.远战挂机是否使用技能 = false;
                        Config.挂机自动技能 = MagicType.None;
                    }
                    else
                    {
                        // 选择了具体技能
                        Config.远战挂机是否使用技能 = true;
                        Config.挂机自动技能 = (MagicType)AndroidSkills.ListBox.SelectedItem.Item;
                    }
                });
                
                
                
                // 3.0.0.106-C23：原版这一块是「X坐标 / Y坐标 / 范围」三个手填输入框，
                // 手工指定挂机中心的用法已无意义（中心自动取角色当前位置），整块删除，
                // 重排成三档挂机范围模式：
                //   1 仅本图 —— 只在当前地图挂机，不靠近地图上下通道
                //   2 含下图 —— 当前区域 + 下一地图（放开下方通道）
                //   3 含上图 —— 当前区域 + 上一地图（放开上方通道）
                // 再点同一个按钮 = 关闭范围限制，回到全图随机。
                int y13;
                int y14;
                y13 = y12 + 22;
                y14 = y13 + 22;

                DXLabel hangModeLabel = new DXLabel();
                hangModeLabel.Parent = Android;
                hangModeLabel.Text = "挂机范围:";
                hangModeLabel.Outline = true;
                hangModeLabel.Location = new Point(x7, y13);

                const int modeBtnWidth = 76;
                const int modeBtnGap = 5;
                AndroidMode1 = CreateHangModeButton(Android, "1 仅本图", x7, y14, 1, modeBtnWidth);
                AndroidMode2 = CreateHangModeButton(Android, "2 含下图", x7 + modeBtnWidth + modeBtnGap, y14, 2, modeBtnWidth);
                AndroidMode3 = CreateHangModeButton(Android, "3 含上图", x7 + (modeBtnWidth + modeBtnGap) * 2, y14, 3, modeBtnWidth);

                RefreshHangModeButtons();

                DXLabel dxLabel15 = new DXLabel();
                dxLabel15.Parent = Android;
                dxLabel15.Text = "血量低于 % :";
                dxLabel15.Outline = true;
                dxLabel15.Hint = "　　百分比值";
                int y15;
                dxLabel15.Location = new Point(x7, y15 = y14 + 26);
                DXLabel dxLabel16 = dxLabel15;
                DXNumberBox dxNumberBox6 = new DXNumberBox();
                dxNumberBox6.Parent = Android;
                dxNumberBox6.Size = new Size(80, 20);
                dxNumberBox6.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox6.MaxValue = 100L;
                dxNumberBox6.MinValue = 1L;
                dxNumberBox6.Value = Config.血量剩下百分之多少时自动回城;
                dxNumberBox6.UpButton.Location = new Point(63, 1);
                int num17 = x7;
                size = dxLabel16.Size;
                int width6 = size.Width;
                dxNumberBox6.Location = new Point(num17 + width6, y15);
                AndroidBackCastleMinPHValue = dxNumberBox6;
                AndroidBackCastleMinPHValue.ValueTextBox.ValueChanged += ((o, e) => Config.血量剩下百分之多少时自动回城 = AndroidBackCastleMinPHValue.Value);
                AndroidMinPHBackCastle = CreateCheckBox(Android, "回城保护", x7 + 170, y15, ((o, e) => Config.是否开启回城保护 = AndroidMinPHBackCastle.Checked), Config.是否开启回城保护);
                DXLabel dxLabel17 = new DXLabel();
                dxLabel17.Parent = Android;
                dxLabel17.Text = "血量低于 % :";
                dxLabel17.Outline = true;
                dxLabel17.Hint = "　　百分比值";
                int y16;
                dxLabel17.Location = new Point(x7, y16 = y15 + 20);
                DXLabel dxLabel18 = dxLabel17;
                DXNumberBox dxNumberBox7 = new DXNumberBox();
                dxNumberBox7.Parent = Android;
                dxNumberBox7.Size = new Size(80, 20);
                dxNumberBox7.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox7.MaxValue = 100L;
                dxNumberBox7.MinValue = 1L;
                dxNumberBox7.Value = Config.血量剩下百分之多少时自动随机;
                dxNumberBox7.UpButton.Location = new Point(63, 1);
                int num18 = x7;
                size = dxLabel18.Size;
                int width7 = size.Width;
                dxNumberBox7.Location = new Point(num18 + width7, y16);
                AndroidRandomMinPHValue = dxNumberBox7;
                AndroidRandomMinPHValue.ValueTextBox.ValueChanged += ((o, e) => Config.血量剩下百分之多少时自动随机 = AndroidRandomMinPHValue.Value);
                AndroidMinPHRandom = CreateCheckBox(Android, "随机保护", x7 + 170, y16, ((o, e) => Config.是否开启随机保护 = AndroidMinPHRandom.Checked), Config.是否开启随机保护);

                DXLabel dxLabel19 = new DXLabel();
                dxLabel19.Parent = Android;
                dxLabel19.Text = "每间隔(秒) :";
                dxLabel19.Outline = true;
                int y17;
                dxLabel19.Location = new Point(x7, y17 = y16 + 20);
                DXLabel dxLabel20 = dxLabel19;
                DXNumberBox dxNumberBox8 = new DXNumberBox();
                dxNumberBox8.Parent = Android;
                dxNumberBox8.Size = new Size(80, 20);
                dxNumberBox8.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox8.MaxValue = 10000L;
                dxNumberBox8.MinValue = 5L;
                dxNumberBox8.Value = Config.隔多少秒自动随机一次;
                dxNumberBox8.UpButton.Location = new Point(63, 1);
                int num19 = x7;
                size = dxLabel20.Size;
                int width8 = size.Width;
                dxNumberBox8.Location = new Point(num19 + width8, y17);
                TimeBoxRandom = dxNumberBox8;
                TimeBoxRandom.ValueTextBox.ValueChanged += ((o, e) => Config.隔多少秒自动随机一次 = TimeBoxRandom.Value);
                ChkAutoRandom = CreateCheckBox(Android, "自动随机", x7 + 170, y17, ((o, e) => Config.是否开启每间隔自动随机 = ChkAutoRandom.Checked), Config.是否开启每间隔自动随机);
                ChkAutoRandom.CheckedChanged += ((o, e) =>
                {
                    CheckBox1_CheckedChanged();
                });

                DXLabel dxLabel21 = new DXLabel();
                dxLabel21.Parent = Android;
                dxLabel21.Text = "无经验(秒) :";
                dxLabel21.Outline = true;
                int y18;
                dxLabel21.Location = new Point(x7, y18 = y17 + 20);
                DXLabel dxLabel22 = dxLabel21;
                DXNumberBox dxNumberBox9 = new DXNumberBox();
                dxNumberBox9.Parent = Android;
                dxNumberBox9.Size = new Size(80, 20);
                dxNumberBox9.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox9.MaxValue = 10000L;
                dxNumberBox9.MinValue = 5L;
                dxNumberBox9.Value = Config.多少秒无经验或者未杀死目标自动随机;
                dxNumberBox9.UpButton.Location = new Point(63, 1);
                int num20 = x7;
                size = dxLabel22.Size;
                int width9 = size.Width;
                dxNumberBox9.Location = new Point(num20 + width9, y18);
                ExpTimeBoxRandom = dxNumberBox9;
                ExpTimeBoxRandom.ValueTextBox.ValueChanged += ((o, e) => Config.多少秒无经验或者未杀死目标自动随机 = ExpTimeBoxRandom.Value);
                ExpAutoRandom = CreateCheckBox(Android, "自动随机", x7 + 170, y18, ((o, e) => Config.是否开启指定时间无经验或者未杀死目标自动随机 = ExpAutoRandom.Checked), Config.是否开启指定时间无经验或者未杀死目标自动随机);
                ExpAutoRandom.CheckedChanged += ((o, e) =>
                {
                    CheckBox2_CheckedChanged();
                });


                SummerLabelKill = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(x7, 285),
                    Text = "杀怪数量:0",
                };
                SummerLabelEx = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(110, 285),
                    Text = "获得经验:0",
                };
                SummerLabelHuntGold = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(x7, 305),
                    Text = "获得赏金:0",
                };
                SummerLabelGold = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(110, 305),
                    Text = "获得金币:0",
                };
                SummerLabelKillfen = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(x7, 325),
                    Text = "分钟杀怪:0",
                };
                SummerLabelExfen = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(110, 325),
                    Text = "分钟经验:0",
                };
                SummerLabelHuntGoldfen = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(x7, 345),
                    Text = "分钟赏金:0",
                };
                SummerLabelGoldfen = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(110, 345),
                    Text = "分钟金币:0",
                };
                Guajishijian = new DXLabel()
                {
                    Parent = Android,
                    Location = new Point(x7, 365),
                    Text = "统计时间:0 小时 0 分钟 0 秒",
                };
                DXButton QingliButton = new DXButton
                {
                    Size = new Size(40, 18),
                    Location = new Point(210, 365),
                    Label = { Text = "重置" },
                    ButtonType = ButtonType.SmallButton,
                    Parent = Android,
                };
                QingliButton.MouseClick += (o, e) =>
                {
                    SummerLabelKill.Text = "杀怪数量:0";
                    skilledCount = 0;
                    SummerLabelEx.Text = "获得经验:0";
                    totalExperience = 0;
                    SummerLabelHuntGold.Text = "获得赏金:0";
                    totalHuntGold = 0;
                    SummerLabelGold.Text = "获得金币:0";
                    totalGold = 0;
                    SummerLabelKillfen.Text = "分钟杀怪:0";
                    SummerLabelExfen.Text = "分钟经验:0";
                    SummerLabelHuntGoldfen.Text = "分钟赏金:0";
                    SummerLabelGoldfen.Text = "分钟金币:0";
                    Guajishijian.Text = "统计时间:0 小时 0 分钟 0 秒";
                    LastTimes = DateTime.Now;

                   // GameScene.Game.AttackModeBox.SummerLabelEx.Text = "0";
                };
            }

            public void GainedExperience(decimal amount)
            {
                TimeSpan timeSpan = DateTime.Now - LastTimes;
                int alll = (timeSpan.Minutes + timeSpan.Hours * 60) + 1;
                Guajishijian.Text = "统计时间:" + (timeSpan.Hours + timeSpan.Days * 24).ToString() + " 小时 " + timeSpan.Minutes + " 分钟 " + timeSpan.Seconds + " 秒";
                totalExperience += amount;
                if (amount > 0)
                {
                    skilledCount++;
                    SummerLabelKill.Text = $"杀怪数量:{skilledCount:#,##0}";
                    SummerLabelKillfen.Text = $"分钟杀怪:{skilledCount / alll:#,##0}";

                    GainEx();

                    SummerLabelEx.Text = $"获得经验:{totalExperience:#,##0}";
                    SummerLabelExfen.Text = $"分钟经验:{totalExperience / alll:#,##0}";

                    //GameScene.Game.AttackModeBox.SummerLabelEx.Text = $"{totalExperience:#,##0}【{MapObject.User.Stats[Stat.ExperienceRate]}%】";
                }
            }
            public void GainedHuntGold(decimal amount)
            {
                TimeSpan timeSpan = DateTime.Now - LastTimes;
                int alll = (timeSpan.Minutes + timeSpan.Hours * 60) + 1;

                totalHuntGold += amount;
                SummerLabelHuntGold.Text = $"获得赏金:{totalHuntGold:#,##0}";
                SummerLabelHuntGoldfen.Text = $"分钟赏金:{totalHuntGold / alll:#,##0}";

            }
            public void GainedGold(decimal amount)
            {
                TimeSpan timeSpan = DateTime.Now - LastTimes;
                int alll = (timeSpan.Minutes + timeSpan.Hours * 60) + 1;

                totalGold += amount;
                SummerLabelGold.Text = $"获得金币:{totalGold:#,##0}";
                SummerLabelGoldfen.Text = $"分钟金币:{totalGold / alll:#,##0}";

            }
            public static void GainEx()
            {
                LastGainEx = DateTime.Now;
            }
            public void ExpAutoRandoms()
            {
                if ((DateTime.Now - LastGainEx).TotalSeconds > (double)Config.多少秒无经验或者未杀死目标自动随机)
                {
                    LastGainEx = DateTime.Now.AddSeconds(1);
                    if (skilledCount++ - LastGainExp != 0)
                    {
                        DXItemCell dxItemCell = FindInventoryCellByName("随机传送卷");
                        if (dxItemCell != null && dxItemCell.UseItem())
                            _ProtectTime = CEnvir.Now.AddSeconds(5.0);

                        LastGainExp = skilledCount++;
                        LastGainEx = DateTime.Now;
                    }
                }
            }
            private void CheckBox1_CheckedChanged()
            {
                if (ChkAutoRandom.Checked)
                {
                    ExpAutoRandom.Checked = false;
                }
            }
            private void CheckBox2_CheckedChanged()
            {
                if (ExpAutoRandom.Checked)
                {
                    ChkAutoRandom.Checked = false;
                }
            }
            //private void AutoMagicShield_CheckedChanged()
            //{
            //    if (AutoMagicShield.Checked)
            //    {
            //        AutoSuperiorMagicShield.Checked = false;
            //    }
            //}
            //private void AutoSuperiorMagicShield_CheckedChanged()
            //{
            //    if (AutoSuperiorMagicShield.Checked)
            //    {
            //        AutoMagicShield.Checked = false;
            //    }
            //}

            public void UpdateMagic()
            {
                // 为 AndroidSkills 添加"不使用技能"选项
                DXListBoxItem noSkillItem = new DXListBoxItem();
                noSkillItem.Parent = AndroidSkills.ListBox;
                noSkillItem.Label.Text = "不使用技能";
                noSkillItem.Item = null;
                
                foreach (KeyValuePair<MagicInfo, ClientUserMagic> magic in GameScene.Game.User.Magics)
                { 
                    ClientUserMagic clientUserMagic = magic.Value;
                    bool extraAutoSkill = false;
                    if (clientUserMagic.Info.School == MagicSchool.Passive || clientUserMagic.Info.School == MagicSchool.None)
                    {
                        // ！ 3.0.0.78：新增主动技能的 MagicInfo.School 是 Passive/None，会被下面整段过滤掉。
                        // 按职业白名单放行，只让它们进「技能Ⅰ/技能Ⅱ」，其余逻辑不变。
                        extraAutoSkill = MapControl.IsExtraAutoSkill(clientUserMagic.Info.Magic, GameScene.Game.User.Class);
                        if (!extraAutoSkill)
                            continue;
                    }

                    DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                    dxListBoxItem1.Parent = CombSkill1.ListBox;
                    dxListBoxItem1.Label.Text = clientUserMagic.Info.Name;
                    dxListBoxItem1.Item = (object)clientUserMagic.Info.Magic;
                    DXListBoxItem dxListBoxItem2 = new DXListBoxItem();
                    dxListBoxItem2.Parent = CombSkill2.ListBox;
                    dxListBoxItem2.Label.Text = clientUserMagic.Info.Name;
                    dxListBoxItem2.Item = (object)clientUserMagic.Info.Magic;

                    // ！ 修复：开关型/被动型技能不能作为挂机技能（只会切换状态不会产生攻击），
                    // 从挂机技能下拉框中排除，防止误选后挂机角色站桩不攻击
                    // 注：不影响自动技能1/2 下拉框（定时开关型技能是有意义的）
                    // 3.0.0.78：白名单放行的技能只加技能Ⅰ/Ⅱ，不进远战挂机技能列表
                    // ！ C48：新增高阶技能（混元掌等）属于能自动放的主动技能，也放进挂机技能下拉框
                    if ((extraAutoSkill && !MapControl.IsNewActiveSkill(clientUserMagic.Info.Magic))
                        || MapControl.NonAutoSkillMagics.Contains(clientUserMagic.Info.Magic))
                        continue;

                    DXListBoxItem dxListBoxItem3 = new DXListBoxItem();
                    dxListBoxItem3.Parent = AndroidSkills.ListBox;
                    dxListBoxItem3.Label.Text = clientUserMagic.Info.Name;
                    dxListBoxItem3.Item = (object)clientUserMagic.Info.Magic;
                }
                CombSkill1.ListBox.SelectItem((object)Config.自动技能1);
                CombSkill2.ListBox.SelectItem((object)Config.自动技能2);
                
                // 根据"远战挂机是否使用技能"配置选择合适的选项
                // ！ 修复：旧配置中保存的开关/被动型技能无法作为挂机技能，加载时重置为"不使用技能"
                if (Config.挂机自动技能 != MagicType.None && MapControl.NonAutoSkillMagics.Contains(Config.挂机自动技能))
                {
                    Config.远战挂机是否使用技能 = false;
                    Config.挂机自动技能 = MagicType.None;
                }

                if (!Config.远战挂机是否使用技能 || Config.挂机自动技能 == MagicType.None)
                {
                    AndroidSkills.ListBox.SelectItem(null); // 选择"不使用技能"
                }
                else
                {
                    AndroidSkills.ListBox.SelectItem((object)Config.挂机自动技能);
                }
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                int x1 = 5;
                int y1 = 5;
                int width = (Size.Width - 15) / 2;
                Size size = Size;
                int num = size.Height - 50;
                size = AutoSkill.Size;
                int height1 = size.Height;
                int height2 = num - height1 - 15;
                Warrior.Size = new Size(width, height2);
                Warrior.Location = new Point(x1, y1);
                Wizard.Size = new Size(width, height2);
                Wizard.Location = new Point(x1, y1);
                Taoist.Size = new Size(width, height2);
                Taoist.Location = new Point(x1, y1);
                Assassin.Size = new Size(width, height2);
                Assassin.Location = new Point(x1, y1);
                Android.Size = new Size(width, Size.Height - 10);
                Android.Location = new Point(x1 + width + 5, y1);
                AutoSkill.Size = new Size(width, AutoSkill.Size.Height);
                AutoSkill.Location = new Point(x1, y1 + height2);
                
                // 调整暂停checkbox位置（在AutoSkill下方，向右和向下各偏移5px）
                if (ChkPauseAutoSkills != null)
                    ChkPauseAutoSkills.Location = new Point(AutoSkill.Location.X + 5, AutoSkill.Location.Y + AutoSkill.Size.Height + 5);
            }
        }

        public sealed class AutoPotionRow : DXControl
        {
            private Library.SystemModels.ItemInfo _UseItem;
            private int _Index;
            public DXLabel IndexLabel;
            public DXLabel HealthLabel;
            public DXLabel ManaLabel;
            public DXItemCell ItemCell;
            public DXNumberBox HealthTargetBox;
            public DXNumberBox ManaTargetBox;
            public DXCheckBox EnabledCheckBox;
            public DXButton UpButton;
            public DXButton DownButton;

            public Library.SystemModels.ItemInfo UseItem
            {
                get
                {
                    return _UseItem;
                }
                set
                {
                    if (_UseItem == value)
                        return;
                    Library.SystemModels.ItemInfo useItem = _UseItem;
                    _UseItem = value;
                    OnUseItemChanged(useItem, value);
                }
            }

            public event EventHandler<EventArgs> UseItemChanged;

            public void OnUseItemChanged(Library.SystemModels.ItemInfo oValue, Library.SystemModels.ItemInfo nValue)
            {

                EventHandler<EventArgs> useItemChanged = UseItemChanged;
                if (useItemChanged == null)
                    return;
                useItemChanged((object)this, EventArgs.Empty);
            }

            public int Index
            {
                get
                {
                    return _Index;
                }
                set
                {
                    if (_Index == value)
                        return;
                    int index = _Index;
                    _Index = value;
                    OnIndexChanged(index, value);
                }
            }

            public event EventHandler<EventArgs> IndexChanged;

            public void OnIndexChanged(int oValue, int nValue)
            {

                EventHandler<EventArgs> indexChanged = IndexChanged;
                if (indexChanged != null)
                    indexChanged((object)this, EventArgs.Empty);
                IndexLabel.Text = (Index + 1).ToString();
                ItemCell.Slot = Index;
                UpButton.Enabled = Index > 0;
                DownButton.Enabled = Index < 7;
            }

            public AutoPotionRow()
            {
                Size = new Size(260, 46);
                Border = true;
                BorderColour = Color.FromArgb(198, 166, 99);
                DXButton dxButton1 = new DXButton();
                dxButton1.Index = 44;
                dxButton1.LibraryFile = LibraryFile.Interface;
                dxButton1.Location = new Point(5, 5);
                dxButton1.Parent = this;
                dxButton1.Enabled = false;
                UpButton = dxButton1;
                UpButton.MouseClick += (EventHandler<MouseEventArgs>)((o, e) =>
                {
                    GameScene.Game.BigPatchBox.Protect.Updating = true;
                    int num1 = (int)HealthTargetBox.Value;
                    int num2 = (int)ManaTargetBox.Value;
                    bool flag = EnabledCheckBox.Checked;
                    Library.SystemModels.ItemInfo quickInfo = ItemCell.QuickInfo;
                    ItemCell.QuickInfo = GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].ItemCell.QuickInfo;
                    HealthTargetBox.Value = GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].HealthTargetBox.Value;
                    ManaTargetBox.Value = GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].ManaTargetBox.Value;
                    EnabledCheckBox.Checked = GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].EnabledCheckBox.Checked;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].ItemCell.QuickInfo = quickInfo;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].HealthTargetBox.Value = (long)num1;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].ManaTargetBox.Value = (long)num2;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].EnabledCheckBox.Checked = flag;
                    GameScene.Game.BigPatchBox.Protect.Updating = false;
                    SendUpdate();
                    GameScene.Game.BigPatchBox.Protect.Rows[Index - 1].SendUpdate();
                });
                DXButton dxButton2 = new DXButton();
                dxButton2.Index = 46;
                dxButton2.LibraryFile = LibraryFile.Interface;
                dxButton2.Location = new Point(5, 29);
                dxButton2.Parent = this;
                DownButton = dxButton2;
                DownButton.MouseClick += (EventHandler<MouseEventArgs>)((o, e) =>
                {
                    GameScene.Game.BigPatchBox.Protect.Updating = true;
                    int num1 = (int)HealthTargetBox.Value;
                    int num2 = (int)ManaTargetBox.Value;
                    bool flag = EnabledCheckBox.Checked;
                    Library.SystemModels.ItemInfo quickInfo = ItemCell.QuickInfo;
                    ItemCell.QuickInfo = GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].ItemCell.QuickInfo;
                    HealthTargetBox.Value = GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].HealthTargetBox.Value;
                    ManaTargetBox.Value = GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].ManaTargetBox.Value;
                    EnabledCheckBox.Checked = GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].EnabledCheckBox.Checked;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].ItemCell.QuickInfo = quickInfo;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].HealthTargetBox.Value = (long)num1;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].ManaTargetBox.Value = (long)num2;
                    GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].EnabledCheckBox.Checked = flag;
                    GameScene.Game.BigPatchBox.Protect.Updating = false;
                    SendUpdate();
                    GameScene.Game.BigPatchBox.Protect.Rows[Index + 1].SendUpdate();
                });
                DXItemCell dxItemCell = new DXItemCell(38, 38);
                dxItemCell.Parent = this;
                dxItemCell.Location = new Point(20, 5);
                dxItemCell.AllowLink = true;
                dxItemCell.FixedBorder = true;
                dxItemCell.Border = true;
                dxItemCell.GridType = GridType.AutoPotion;
                ItemCell = dxItemCell;
                DXLabel dxLabel1 = new DXLabel();
                dxLabel1.Parent = ItemCell;
                dxLabel1.Text = (Index + 1).ToString();
                dxLabel1.Font = new Font("宋体", CEnvir.FontSize(8f), FontStyle.Italic);
                dxLabel1.IsControl = false;
                dxLabel1.Location = new Point(-2, -1);
                IndexLabel = dxLabel1;
                DXNumberBox dxNumberBox1 = new DXNumberBox();
                dxNumberBox1.Parent = this;
                dxNumberBox1.Location = new Point(105, 5);
                dxNumberBox1.Size = new Size(80, 20);
                dxNumberBox1.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox1.MaxValue = 100L;
                dxNumberBox1.MinValue = 0L;
                dxNumberBox1.UpButton.Location = new Point(63, 1);
                HealthTargetBox = dxNumberBox1;
                HealthTargetBox.ValueTextBox.ValueChanged += ((o, e) => SendUpdate());
                DXNumberBox dxNumberBox2 = new DXNumberBox();
                dxNumberBox2.Parent = this;
                dxNumberBox2.Location = new Point(105, 25);
                dxNumberBox2.Size = new Size(80, 20);
                dxNumberBox2.ValueTextBox.Size = new Size(40, 18);
                dxNumberBox2.MaxValue = 100L;
                dxNumberBox2.MinValue = 0L;
                dxNumberBox2.UpButton.Location = new Point(63, 1);
                ManaTargetBox = dxNumberBox2;
                ManaTargetBox.ValueTextBox.ValueChanged += ((o, e) => SendUpdate());
                DXLabel dxLabel2 = new DXLabel();
                dxLabel2.Parent = this;
                dxLabel2.IsControl = false;
                dxLabel2.Text = "血量%:";
                HealthLabel = dxLabel2;
                DXLabel healthLabel = HealthLabel;
                Point location1 = HealthTargetBox.Location;
                int x1 = location1.X - HealthLabel.Size.Width;
                location1 = HealthTargetBox.Location;
                int y1 = location1.Y;
                Size size1 = HealthTargetBox.Size;
                int height1 = size1.Height;
                size1 = HealthLabel.Size;
                int height2 = size1.Height;
                int num3 = (height1 - height2) / 2;
                int y2 = y1 + num3;
                Point point1 = new Point(x1, y2);
                healthLabel.Location = point1;
                DXLabel dxLabel3 = new DXLabel();
                dxLabel3.Parent = this;
                dxLabel3.IsControl = false;
                dxLabel3.Text = "魔法%:";
                ManaLabel = dxLabel3;
                DXLabel manaLabel = ManaLabel;
                Point location2 = ManaTargetBox.Location;
                int x2 = location2.X - ManaLabel.Size.Width;
                location2 = ManaTargetBox.Location;
                int y3 = location2.Y;
                Size size2 = ManaTargetBox.Size;
                int height3 = size2.Height;
                size2 = ManaLabel.Size;
                int height4 = size2.Height;
                int num4 = (height3 - height4) / 2;
                int y4 = y3 + num4;
                Point point2 = new Point(x2, y4);
                manaLabel.Location = point2;
                DXCheckBox dxCheckBox = new DXCheckBox();
                dxCheckBox.AutoSize = true;
                dxCheckBox.Text = "启用";
                dxCheckBox.Parent = this;
                EnabledCheckBox = dxCheckBox;
                EnabledCheckBox.CheckedChanged += ((o, e) => SendUpdate());
                DXCheckBox enabledCheckBox = EnabledCheckBox;
                int width1 = Size.Width;
                int width2 = EnabledCheckBox.Size.Width;
                Point point3 = new Point(width1 - width2 - 5, 5);
                enabledCheckBox.Location = point3;
            }

            public void SendUpdate()
            {
                if (GameScene.Game.Observer || GameScene.Game.BigPatchBox.Protect.Updating)
                    return;
                
                // Safety check: Ensure stats are valid before sending
                var stats = GameScene.Game.User?.Stats;
                if (stats == null)
                    return;
                
                int maxHP = stats[Stat.Health];
                int maxMP = stats[Stat.Mana];
                
                // Don't send if max HP/MP are invalid (0 or negative)
                if (maxHP <= 0 || maxMP <= 0)
                    return;
                
                // Convert percentage to absolute value for server
                // UI shows percentage (0-100), but server expects absolute HP/MP values
                // Calculate absolute values from percentages
                // Example: 80% with 1000 max HP = 800 absolute HP
                int absoluteHealth = (int)(maxHP * HealthTargetBox.Value / 100f);
                int absoluteMana = (int)(maxMP * ManaTargetBox.Value / 100f);
                
                // Validate absolute values are reasonable
                if (absoluteHealth < 0 || absoluteHealth > maxHP || 
                    absoluteMana < 0 || absoluteMana > maxMP)
                    return;
                
                AutoPotionLinkChanged potionLinkChanged = new AutoPotionLinkChanged();
                potionLinkChanged.Slot = Index;
                ClientUserItem clientUserItem = ItemCell.Item;
                potionLinkChanged.LinkIndex = clientUserItem != null ? clientUserItem.Info.Index : -1;
                potionLinkChanged.Enabled = EnabledCheckBox.Checked;
                potionLinkChanged.Health = absoluteHealth; // Send absolute value
                potionLinkChanged.Mana = absoluteMana;     // Send absolute value
                CEnvir.Enqueue((Packet)potionLinkChanged);
                
                // Save percentage settings to local file after sending to server
                GameScene.Game?.BigPatchBox?.Protect?.SaveLocalSettings();
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (!disposing)
                    return;
                _UseItem = (Library.SystemModels.ItemInfo)null;

                UseItemChanged = null;
                _Index = 0;

                IndexChanged = null;
                if (IndexLabel != null)
                {
                    if (!IndexLabel.IsDisposed)
                        IndexLabel.Dispose();
                    IndexLabel = (DXLabel)null;
                }
                if (HealthLabel != null)
                {
                    if (!HealthLabel.IsDisposed)
                        HealthLabel.Dispose();
                    HealthLabel = (DXLabel)null;
                }
                if (ManaLabel != null)
                {
                    if (!ManaLabel.IsDisposed)
                        ManaLabel.Dispose();
                    ManaLabel = (DXLabel)null;
                }
                if (ItemCell != null)
                {
                    if (!ItemCell.IsDisposed)
                        ItemCell.Dispose();
                    ItemCell = (DXItemCell)null;
                }
                if (HealthTargetBox != null)
                {
                    if (!HealthTargetBox.IsDisposed)
                        HealthTargetBox.Dispose();
                    HealthTargetBox = (DXNumberBox)null;
                }
                if (ManaTargetBox != null)
                {
                    if (!ManaTargetBox.IsDisposed)
                        ManaTargetBox.Dispose();
                    ManaTargetBox = (DXNumberBox)null;
                }
                if (EnabledCheckBox != null)
                {
                    if (!EnabledCheckBox.IsDisposed)
                        EnabledCheckBox.Dispose();
                    EnabledCheckBox = (DXCheckBox)null;
                }
                if (UpButton != null)
                {
                    if (!UpButton.IsDisposed)
                        UpButton.Dispose();
                    UpButton = (DXButton)null;
                }
                if (DownButton != null)
                {
                    if (!DownButton.IsDisposed)
                        DownButton.Dispose();
                    DownButton = (DXButton)null;
                }
            }
        }

        public class DXProtectionTab : DXTab
        {
            public ClientAutoPotionLink[] Links;
            public BigPatchDialog.AutoPotionRow[] Rows;
            public new bool Updating;
            public bool AutoBestPotion;
            public DXCheckBox AutoBestPotionCheckBox;

            public DXProtectionTab()
            {
                Links = new ClientAutoPotionLink[8];
                Rows = new BigPatchDialog.AutoPotionRow[8];
                for (int index1 = 0; index1 < Links.Length; ++index1)
                {
                    BigPatchDialog.AutoPotionRow[] rows = Rows;
                    int index2 = index1;
                    BigPatchDialog.AutoPotionRow autoPotionRow = new BigPatchDialog.AutoPotionRow();
                    autoPotionRow.Parent = this;
                    autoPotionRow.Location = new Point(5, 5 + 50 * index1);
                    autoPotionRow.Index = index1;
                    rows[index2] = autoPotionRow;
                }

                DXCheckBox bestPotionCheckBox = new DXCheckBox();
                bestPotionCheckBox.AutoSize = true;
                bestPotionCheckBox.Text = "智能自动吃药";
                bestPotionCheckBox.Parent = this;
                bestPotionCheckBox.Location = new Point(272, 8);
                bestPotionCheckBox.CheckedChanged += ((o, e) =>
                {
                    if (Updating) return;

                    AutoBestPotion = bestPotionCheckBox.Checked;
                    CEnvir.Enqueue(new C.AutoBestPotion { Enabled = bestPotionCheckBox.Checked });
                });
                AutoBestPotionCheckBox = bestPotionCheckBox;
            }

            public void UpdateLinks()
            {
                Updating = true;

                if (AutoBestPotionCheckBox != null && AutoBestPotionCheckBox.Checked != AutoBestPotion)
                    AutoBestPotionCheckBox.Checked = AutoBestPotion;
                
                // First, load local percentage settings if they exist
                LoadLocalSettings();
                
                foreach (ClientAutoPotionLink link1 in Links)
                {
                    ClientAutoPotionLink link = link1;
                    if (link != null && link.Slot >= 0 && link.Slot < Rows.Length)
                    {
                        Rows[link.Slot].ItemCell.QuickInfo = Globals.ItemInfoList.Binding.FirstOrDefault<Library.SystemModels.ItemInfo>((Func<Library.SystemModels.ItemInfo, bool>)(x => x.Index == link.LinkInfoIndex));
                        
                        // Only update percentage from server if no local setting exists
                        // This happens on first login or if local file is missing
                        if (Rows[link.Slot].HealthTargetBox.Value == 0 && Rows[link.Slot].ManaTargetBox.Value == 0)
                        {
                            // Convert absolute values from server to percentages for UI display
                            int maxHP = GameScene.Game?.User?.Stats[Stat.Health] ?? 1;
                            int maxMP = GameScene.Game?.User?.Stats[Stat.Mana] ?? 1;
                            
                            if (maxHP <= 0) maxHP = 1;
                            if (maxMP <= 0) maxMP = 1;
                            
                            long healthPercent = (long)(link.Health * 100f / maxHP);
                            long manaPercent = (long)(link.Mana * 100f / maxMP);
                            
                            healthPercent = Math.Max(0, Math.Min(100, healthPercent));
                            manaPercent = Math.Max(0, Math.Min(100, manaPercent));
                            
                            Rows[link.Slot].HealthTargetBox.Value = healthPercent;
                            Rows[link.Slot].ManaTargetBox.Value = manaPercent;
                        }
                        
                        Rows[link.Slot].EnabledCheckBox.Checked = link.Enabled;
                    }
                }
                Updating = false;
            }

            public void ResendAllAutoPotionLinks()
            {
                // Resend all enabled auto-potion configurations to server
                // This is called when max HP/MP changes to update absolute thresholds
                if (Rows == null || GameScene.Game?.User == null)
                    return;

                // Safety check: Don't send if stats are invalid
                var stats = GameScene.Game.User.Stats;
                if (stats == null || stats[Stat.Health] <= 0 || stats[Stat.Mana] <= 0)
                    return;

                foreach (var row in Rows)
                {
                    if (row != null && row.EnabledCheckBox.Checked)
                    {
                        row.SendUpdate();
                    }
                }
            }

            // Save percentage settings to local file
            public void SaveLocalSettings()
            {
                try
                {
                    string filename = $"./{CEnvir.LogonCharacterDesc}-AutoPotion.ini";
                    using (System.IO.StreamWriter writer = new System.IO.StreamWriter(filename))
                    {
                        for (int i = 0; i < Rows.Length; i++)
                        {
                            if (Rows[i] != null)
                            {
                                writer.WriteLine($"[Slot{i}]");
                                writer.WriteLine($"HealthPercent={Rows[i].HealthTargetBox.Value}");
                                writer.WriteLine($"ManaPercent={Rows[i].ManaTargetBox.Value}");
                            }
                        }
                    }
                }
                catch { }
            }

            // Load percentage settings from local file
            public void LoadLocalSettings()
            {
                try
                {
                    string filename = $"./{CEnvir.LogonCharacterDesc}-AutoPotion.ini";
                    if (!System.IO.File.Exists(filename))
                        return;

                    int currentSlot = -1;
                    foreach (string line in System.IO.File.ReadAllLines(filename))
                    {
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith("[Slot") && trimmed.EndsWith("]"))
                        {
                            string slotStr = trimmed.Substring(5, trimmed.Length - 6);
                            int.TryParse(slotStr, out currentSlot);
                        }
                        else if (currentSlot >= 0 && currentSlot < Rows.Length && Rows[currentSlot] != null)
                        {
                            if (trimmed.StartsWith("HealthPercent="))
                            {
                                if (long.TryParse(trimmed.Substring(14), out long value))
                                    Rows[currentSlot].HealthTargetBox.Value = value;
                            }
                            else if (trimmed.StartsWith("ManaPercent="))
                            {
                                if (long.TryParse(trimmed.Substring(12), out long value))
                                    Rows[currentSlot].ManaTargetBox.Value = value;
                            }
                        }
                    }
                }
                catch { }
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
            }
        }

        public class DXAnsweringTab : DXTab
        {
            public BigPatchDialog.DXTextView InputBox;
            public DXCheckBox ChkMsgNotify;
            public DXCheckBox ChkAutoReplay;
            public DXComboBox CombAutoReplayText;
            public DXCheckBox ChkAutoSayWords;
            public DXNumberBox AutoSayInterval;
            public System.Timers.Timer SayWordTimer;
            public DXLabel IntervalLeft;
            public DXLabel IntervalRight;
            public DXCheckBox ChkSaveSayRecord;
            public DXCheckBox ChkShieldNpcWords;
            public DXCheckBox ChkShieldMonsterWords;

            public DXAnsweringTab()
            {
                DXCheckBox dxCheckBox1 = new DXCheckBox();
                dxCheckBox1.AutoSize = true;
                dxCheckBox1.bAlignRight = false;
                dxCheckBox1.Parent = this;
                dxCheckBox1.Text = "自动回复";
                dxCheckBox1.Location = new Point(10, 10);
                dxCheckBox1.Checked = Config.自动回复;
                ChkAutoReplay = dxCheckBox1;
                ChkAutoReplay.CheckedChanged += ((o, e) => Config.自动回复 = ChkAutoReplay.Checked);
                DXComboBox dxComboBox = new DXComboBox();
                dxComboBox.Parent = this;
                dxComboBox.Location = new Point(10, 10);
                dxComboBox.Size = new Size(32, 18);
                CombAutoReplayText = dxComboBox;
                CombAutoReplayText.SelectedItemChanged += ((o, e) => Config.自动回复时用第几行句子 = (int)CombAutoReplayText.SelectedItem);
                DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                dxListBoxItem1.Parent = CombAutoReplayText.ListBox;
                dxListBoxItem1.Label.Text = "您好，我有事不在";
                dxListBoxItem1.Item = (object)0;
                DXListBoxItem dxListBoxItem2 = new DXListBoxItem();
                dxListBoxItem2.Parent = CombAutoReplayText.ListBox;
                dxListBoxItem2.Label.Text = "我去吃饭了....";
                dxListBoxItem2.Item = (object)1;
                DXListBoxItem dxListBoxItem3 = new DXListBoxItem();
                dxListBoxItem3.Parent = CombAutoReplayText.ListBox;
                dxListBoxItem3.Label.Text = "挂机中.....";
                dxListBoxItem3.Item = (object)2;
                DXListBoxItem dxListBoxItem4 = new DXListBoxItem();
                dxListBoxItem4.Parent = CombAutoReplayText.ListBox;
                dxListBoxItem4.Label.Text = "挂机练功 请勿打扰";
                dxListBoxItem4.Item = (object)3;
                CombAutoReplayText.ListBox.SelectItem((object)Config.自动回复时用第几行句子);
                DXCheckBox dxCheckBox2 = new DXCheckBox();
                dxCheckBox2.Parent = this;
                dxCheckBox2.Label.Text = "来消息声音提示";
                //dxCheckBox2.bAlignRight = false;
                dxCheckBox2.Location = new Point(10, 10);
                ChkMsgNotify = dxCheckBox2;
                DXCheckBox dxCheckBox3 = new DXCheckBox();
                dxCheckBox3.Parent = this;
                dxCheckBox3.Label.Text = "自动喊话";
                //dxCheckBox3.bAlignRight = false;
                dxCheckBox3.Location = new Point(10, 10);
                dxCheckBox3.Checked = false;
                ChkAutoSayWords = dxCheckBox3;
                DXLabel dxLabel1 = new DXLabel();
                dxLabel1.Parent = this;
                dxLabel1.Text = "间隔:";
                IntervalLeft = dxLabel1;
                DXNumberBox dxNumberBox = new DXNumberBox();
                dxNumberBox.Parent = this;
                dxNumberBox.ValueTextBox.Size = new Size(50, 16);
                dxNumberBox.MaxValue = (long)ushort.MaxValue;
                dxNumberBox.Value = Config.多少秒一次自动喊话;
                dxNumberBox.MinValue = 5000L;
                AutoSayInterval = dxNumberBox;
                DXLabel dxLabel2 = new DXLabel();
                dxLabel2.Parent = this;
                dxLabel2.Text = "毫秒";
                IntervalRight = dxLabel2;
                SayWordTimer = new System.Timers.Timer()
                {
                    Interval = 10000.0,
                    Enabled = false,
                    AutoReset = true
                };
                SayWordTimer.Elapsed += new ElapsedEventHandler(BigPatchDialog.DXAnsweringTab.OnSayWordsTimer);
                AutoSayInterval.ValueTextBox.ValueChanged += ((o, e) =>
                {
                    Config.多少秒一次自动喊话 = AutoSayInterval.Value;
                    SayWordTimer.Interval = (double)Config.多少秒一次自动喊话;
                });
                ChkAutoSayWords.CheckedChanged += ((o, e) =>
                {
                    SayWordTimer.Enabled = ChkAutoSayWords.Checked;
                    SayWordTimer.Interval = (double)AutoSayInterval.Value;
                    if (SayWordTimer.Enabled)
                        SayWordTimer.Start();
                    else
                        SayWordTimer.Stop();
                });
                DXCheckBox dxCheckBox4 = new DXCheckBox();
                dxCheckBox4.Parent = this;
                dxCheckBox4.Label.Text = "保存喊话内容";
                //dxCheckBox4.bAlignRight = false;
                dxCheckBox4.Location = new Point(10, 10);
                dxCheckBox4.Checked = false;
                ChkSaveSayRecord = dxCheckBox4;
                ChkSaveSayRecord.CheckedChanged += ((o, e) =>
                {
                    if (!ChkSaveSayRecord.Checked)
                        return;
                    SaveSaywords();
                });
                DXCheckBox dxCheckBox5 = new DXCheckBox();
                dxCheckBox5.Parent = this;
                dxCheckBox5.Label.Text = "屏蔽NPC白字";
                //dxCheckBox5.bAlignRight = false;
                dxCheckBox5.Location = new Point(10, 10);
                dxCheckBox5.Checked = Config.是否关闭NPC话;
                ChkShieldNpcWords = dxCheckBox5;
                ChkShieldNpcWords.CheckedChanged += ((o, e) => Config.是否关闭NPC话 = ChkShieldNpcWords.Checked);
                DXCheckBox dxCheckBox6 = new DXCheckBox();
                dxCheckBox6.Parent = this;
                dxCheckBox6.Label.Text = "屏蔽怪物白字";
                //dxCheckBox6.bAlignRight = false;
                dxCheckBox6.Location = new Point(10, 10);
                dxCheckBox6.Checked = Config.是否关闭怪物话;
                ChkShieldMonsterWords = dxCheckBox6;
                ChkShieldMonsterWords.CheckedChanged += ((o, e) => Config.是否关闭怪物话 = ChkShieldMonsterWords.Checked);
                BigPatchDialog.DXTextView dxTextView = new BigPatchDialog.DXTextView();
                dxTextView.Parent = this;
                dxTextView.ReadOnly = false;
                dxTextView.Visible = false;
                InputBox = dxTextView;
                for (int index = 0; index < Config.自动喊话内内容.Count; ++index)
                {
                    DXTextBox.MirTextBox textBox = InputBox.TextBox;
                    textBox.Text = textBox.Text + Config.自动喊话内内容[index] + "\r\n";
                }
                InputBox.TextBox.ScrollBars = ScrollBars.None;
                InputBox.TextBox.MaxLength = 115;
                InputBox.TextBox.Disposed += (EventHandler)((o, e) => { });
            }

            public static void OnSayWordsTimer(object o, ElapsedEventArgs e)
            {
                string text = GameScene.Game?.BigPatchBox?.Answering?.InputBox?.TextBox?.Text;
                if (text == null || text.Length == 0)
                    return;
                CEnvir.Enqueue((Packet)new Chat()
                {
                    Text = text
                });
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                if (InputBox == null)
                    return;
                ChkAutoReplay.Location = new Point(10, 15);
                DXComboBox combAutoReplayText1 = CombAutoReplayText;
                Size size1 = Size;
                int num1 = size1.Width - 20;
                size1 = ChkAutoReplay.Size;
                int width1 = size1.Width;
                int num2 = num1 - width1;
                size1 = ChkMsgNotify.Size;
                int width2 = size1.Width;
                int width3 = num2 - width2 - 40;
                size1 = CombAutoReplayText.Size;
                int height1 = size1.Height;
                Size size2 = new Size(width3, height1);
                combAutoReplayText1.Size = size2;
                DXComboBox combAutoReplayText2 = CombAutoReplayText;
                int x1 = ChkAutoReplay.Location.X;
                size1 = ChkAutoReplay.Size;
                int width4 = size1.Width;
                Point point1 = new Point(x1 + width4 + 20, 15);
                combAutoReplayText2.Location = point1;
                DXCheckBox chkMsgNotify = ChkMsgNotify;
                size1 = Size;
                int num3 = size1.Width - 10;
                size1 = ChkMsgNotify.Size;
                int width5 = size1.Width;
                Point point2 = new Point(num3 - width5, 15);
                chkMsgNotify.Location = point2;
                int x2 = ChkAutoReplay.Location.X;
                int y1 = ChkAutoReplay.Location.Y;
                size1 = ChkAutoReplay.Size;
                int height2 = size1.Height;
                int y2 = y1 + height2 + 10;
                ChkAutoSayWords.Location = new Point(x2, y2);
                int num4 = x2;
                size1 = ChkAutoSayWords.Size;
                int num5 = size1.Width + 5;
                int x3 = num4 + num5;
                IntervalLeft.Location = new Point(x3, y2);
                int num6 = x3;
                size1 = IntervalLeft.Size;
                int width6 = size1.Width;
                int x4 = num6 + width6;
                AutoSayInterval.Location = new Point(x4, y2);
                int num7 = x4;
                size1 = AutoSayInterval.Size;
                int width7 = size1.Width;
                int x5 = num7 + width7;
                IntervalRight.Location = new Point(x5, y2);
                int num8 = x5;
                size1 = IntervalRight.Size;
                int num9 = size1.Width + 5;
                int x6 = num8 + num9;
                ChkSaveSayRecord.Location = new Point(x6, y2);
                int num10 = x6;
                size1 = ChkSaveSayRecord.Size;
                int num11 = size1.Width + 5;
                int x7 = num10 + num11;
                ChkShieldNpcWords.Location = new Point(x7, y2);
                int num12 = x7;
                size1 = ChkShieldNpcWords.Size;
                int num13 = size1.Width + 5;
                ChkShieldMonsterWords.Location = new Point(num12 + num13, y2);
                int x8 = ChkAutoReplay.Location.X;
                int num14 = y2;
                size1 = ChkShieldNpcWords.Size;
                int num15 = size1.Height + 10;
                int num16 = num14 + num15;
                size1 = ChkShieldMonsterWords.Size;
                int num17 = size1.Height + 10;
                int y3 = num16 + num17;
                BigPatchDialog.DXTextView inputBox = InputBox;
                size1 = Size;
                int width8 = size1.Width - 20;
                size1 = Size;
                int height3 = size1.Height - y3 - 10;
                Size size3 = new Size(width8, height3);
                inputBox.Size = size3;
                InputBox.Location = new Point(10, y3);
                InputBox.Visible = true;
            }

            public void SaveSaywords()
            {
                Config.自动喊话内内容.Clear();
                string text = InputBox?.TextBox?.Text;
                if (text == null)
                    return;
                string[] separator = new string[1] { "\r\n" };
                foreach (string str in text.Split(separator, StringSplitOptions.RemoveEmptyEntries))
                    Config.自动喊话内内容.Add(str);
            }
        }

        public class DXUserNoteBookTab : DXTab
        {
            public BigPatchDialog.DXTextView NoteView;

            public DXUserNoteBookTab()
            {
                BigPatchDialog.DXTextView dxTextView = new BigPatchDialog.DXTextView();
                dxTextView.Parent = this;
                dxTextView.ReadOnly = false;
                dxTextView.Visible = false;
                NoteView = dxTextView;
                NoteView.TextBox.ScrollBars = ScrollBars.None;
                NoteView.TextBox.MaxLength = 1024;
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                if (NoteView == null)
                    return;
                BigPatchDialog.DXTextView noteView = NoteView;
                Size size1 = Size;
                int width = size1.Width - 20;
                size1 = Size;
                int height = size1.Height - 20;
                Size size2 = new Size(width, height);
                noteView.Size = size2;
                NoteView.Location = new Point(10, 10);
                NoteView.Visible = true;
            }
        }

        public class DXSystemMsgRecordTab : DXTab
        {
            public DXListBox LogList;

            [DllImport("kernel32.dll")]
            public static extern int WinExec(string programPath, int operType);

            public DXSystemMsgRecordTab()
            {
                DXListBox dxListBox = new DXListBox();
                dxListBox.Parent = this;
                dxListBox.Size = new Size(120, DXControl.DefaultHeight);
                dxListBox.Location = new Point(5, 5);
                LogList = dxListBox;
                DirectoryInfo directoryInfo = new DirectoryInfo(".\\SysLogs\\");
                if (!directoryInfo.Exists)
                    return;
                foreach (FileInfo file in directoryInfo.GetFiles())
                {
                    DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                    dxListBoxItem1.Parent = LogList;
                    dxListBoxItem1.Label.Text = file.Name;
                    dxListBoxItem1.Hint = "双击 打开记录文件";
                    dxListBoxItem1.Tag = (object)file.FullName;
                    dxListBoxItem1.MouseDoubleClick += (EventHandler<MouseEventArgs>)((o, e) =>
                    {
                        DXListBoxItem dxListBoxItem = o as DXListBoxItem;
                        if (dxListBoxItem == null)
                            return;
                        BigPatchDialog.DXSystemMsgRecordTab.WinExec("notepad.exe " + (dxListBoxItem.Tag as string), 5);
                    });
                }
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                DXListBox logList = LogList;
                Size size1 = Size;
                int width = size1.Width - 10;
                size1 = Size;
                int height = size1.Height - 10;
                Size size2 = new Size(width, height);
                logList.Size = size2;
            }
        }

        public class CItemFilterSet
        {
            public int idx { get; set; }
            public string name {  get; set; }
            public ItemType type { get; set; }
            public bool hint;
            public bool pick;
            public bool picks { get; set; }
            public bool show
            {
                get => _show;
                set
                {
                    if (value == _show) return;
                    _show = value;
                    ShowChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            private bool _show = true;

            public bool sell;
            public bool buy;

            public bool OldPicks { get; set; }

            public event EventHandler<EventArgs> ShowChanged;

            public void SetValue(int idx, bool value)
            {
                switch (idx)
                {
                    case 0:
                        hint = value;
                        break;
                    case 1:
                        pick = value;
                        break;
                    case 2:
                        picks = value;
                        break;
                    case 3:
                        show = value;
                        break;
                    case 4:
                        sell = value;
                        break;
                    case 5:
                        buy = value;
                        break;
                }
            }
        }

        public class CItemFilter
        {
            public bool Inited = false;
            public string FileName;

            public List<CItemFilterSet> Items { get; private set; }
            public Dictionary<int, CItemFilterSet> dictItems { get; private set; }

            public CItemFilter()
            {
                Items = new List<CItemFilterSet>();
                dictItems = new Dictionary<int, CItemFilterSet>();
                foreach (ItemInfo itemInfo in Globals.ItemInfoList.Binding)
                {
                    if (itemInfo.BlockMonsterDrop) continue;

                    CItemFilterSet tmp = new CItemFilterSet()
                    {
                        name = itemInfo.ItemName,
                        idx = itemInfo.Index,
                        type = itemInfo.ItemType,
                    };

                    Items.Add(tmp);

                    if (dictItems.ContainsKey(itemInfo.Index))
                    {
                        CEnvir.SaveError($"道具有重复的索引号: NAME={itemInfo.ItemName} INDEX={itemInfo.Index}");
                        continue;
                    }

                    dictItems.Add(itemInfo.Index, tmp);
                }
            }

            public void Initialize(string file = "./PickupFilter.ini")
            {
                FileName = file;
                if (!File.Exists(FileName))
                    File.Create(FileName)?.Close();

                foreach (string readAllLine in File.ReadAllLines(FileName))
                {
                    if (!string.IsNullOrEmpty(readAllLine) && readAllLine[0] != ';')
                    {
                        string[] strArray = readAllLine.Split(',');
                        if (strArray.Length >= 6)
                        {
                            int result1 = 0;

                            if (int.TryParse(strArray[0].Trim(), out result1))
                            {
                                if (!dictItems.TryGetValue(result1, out CItemFilterSet citemFilterSet)) continue;

                                bool result2 = false;
                                if (bool.TryParse(strArray[2].Trim(), out result2))
                                    citemFilterSet.hint = result2;
                                bool result3 = false;
                                if (bool.TryParse(strArray[3].Trim(), out result3))
                                    citemFilterSet.pick = result3;
                                bool result4 = false;
                                if (bool.TryParse(strArray[4].Trim(), out result4))
                                    citemFilterSet.picks = result4;
                                bool result5 = false;
                                if (bool.TryParse(strArray[5].Trim(), out result5))
                                    citemFilterSet.show = result5;
                            }
                        }
                    }
                }
                Inited = true;
            }

            public void Uninitalize()
            {
                if (!File.Exists(FileName))
                    File.Create(FileName);
                string[] contents = new string[Items.Count];
                for (int index = 0; index < Items.Count; ++index)
                {
                    CItemFilterSet citemFilterSet = Items[index];

                        contents[index] = string.Format("{0}, {1}, {2}, {3}, {4}, {5}"
                            , Items[index].idx,
                            Items[index].name,
                            Items[index].hint,
                            Items[index].pick,
                            Items[index].picks,
                            Items[index].show
                        );

                }
                File.WriteAllLines(FileName, contents);
            }
        }


        public class DXAutoPickItemTab : DXTab
        {
            public DXButton Search;
            public DXComboBox CombTypeBox;
            public DXTextBox sTextBox;
            public DXButton AddButton;
            public DXButton DelButton;
            public CItemFilter ItemFilter { get; set; }
            public DXListView ItemView { get; set; }

            public bool NeedSycFilters { get; set; } = true;

            public DXAutoPickItemTab()
            {
                DXComboBox dxComboBox = new DXComboBox();
                dxComboBox.Parent = this;
                dxComboBox.Size = new Size(100, 18);
                dxComboBox.Location = new Point(10, 5);
                dxComboBox.DropDownHeight = 198;
                CombTypeBox = dxComboBox;

                CombTypeBox.SelectedItemChanged += ((o, e) => {
                    RefreshItems(CombTypeBox.SelectedItem as ItemType?);
                });

                DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                dxListBoxItem1.Parent = CombTypeBox.ListBox;
                dxListBoxItem1.Text = $"全部";
                dxListBoxItem1.Item = null;
                Type type = typeof(ItemType);
                // 3.0.0.106-C24：原来只铺到 Fabao，法宝之后的宝石/翅膀/座莲 7 个类别在拾取清单里选不到，补齐到最后一个
                for (ItemType itemType = ItemType.Nothing; itemType <= ItemType.Zuolian; ++itemType)
                {
                    DescriptionAttribute customAttribute = type.GetMember(itemType.ToString())[0].GetCustomAttribute<DescriptionAttribute>();
                    DXListBoxItem dxListBoxItem2 = new DXListBoxItem();
                    dxListBoxItem2.Parent = CombTypeBox.ListBox;
                    dxListBoxItem2.Label.Text = customAttribute?.Description ?? itemType.ToString();
                    dxListBoxItem2.Item = (object)itemType;
                }
                CombTypeBox.ListBox.SelectItem(null);
                DXTextBox dxTextBox = new DXTextBox();
                dxTextBox.Parent = this;
                dxTextBox.Size = new Size(120, 20);
                int x1 = CombTypeBox.Location.X + CombTypeBox.Size.Width + 5;
                Point location = CombTypeBox.Location;
                int y1 = location.Y;
                dxTextBox.Location = new Point(x1, y1);
                dxTextBox.TextBox.KeyPress += (o, e)=>{
                    if (e.KeyChar == (char)Keys.Enter)
                    {
                        SearchItem();
                        e.Handled = true;
                    }
                    else
                        e.Handled = false;
                };
                sTextBox = dxTextBox;
                DXButton dxButton1 = new DXButton();
                dxButton1.Parent = this;
                dxButton1.Size = new Size(64, 18);
                dxButton1.Label.Text = "搜索";
                dxButton1.ButtonType = ButtonType.SmallButton;
                location = sTextBox.Location;
                int x2 = location.X + sTextBox.Size.Width + 5;
                location = sTextBox.Location;
                int y2 = location.Y;
                dxButton1.Location = new Point(x2, y2);
                Search = dxButton1;
                Search.MouseClick += (EventHandler<MouseEventArgs>)((o, e) =>
                {
                    SearchItem();
                });
                DXButton dxButton2 = new DXButton();
                dxButton2.Parent = this;
                dxButton2.Size = new Size(64, 18);
                dxButton2.Label.Text = "重置";
                dxButton2.ButtonType = ButtonType.SmallButton;
                location = Search.Location;
                int x3 = location.X + Search.Size.Width + 5;
                location = Search.Location;
                int y3 = location.Y;
                dxButton2.Location = new Point(x3, y3);
                AddButton = dxButton2;
                AddButton.MouseClick += (EventHandler<MouseEventArgs>)((o, e) =>
                {
                    if (ItemView.ItemCount == 0U)
                        return;

                    foreach (ItemInfo itemInfo in Globals.ItemInfoList.Binding)
                    {
                        ItemFilter.Items.Add(new CItemFilterSet()
                        {
                            name = itemInfo.ItemName,
                            type = itemInfo.ItemType,
                        });
                    }
                    ItemFilter.Inited = true;
                    Initialize();
                });

                DXButton dxButton3 = new DXButton();
                dxButton3.Parent = this;
                dxButton3.Size = new Size(64, 18);
                dxButton3.Label.Text = "清空";
                dxButton3.ButtonType = ButtonType.SmallButton;
                location = AddButton.Location;
                int x4 = location.X + AddButton.Size.Width + 5;
                location = AddButton.Location;
                int y4 = location.Y;
                dxButton3.Location = new Point(x4, y4);
                DelButton = dxButton3;
                DelButton.MouseClick += (EventHandler<MouseEventArgs>)((o, e) => ItemView.RemoveAll());
                DXListView dxListView = new DXListView();
                dxListView.Parent = this;
                dxListView.Size = new Size(410, 405);
                int x5 = 5;
                location = Search.Location;
                int y5 = location.Y + Search.Size.Height + 5;
                dxListView.Location = new Point(x5, y5);
                dxListView.ItemBorder = false;
                ItemView = dxListView;
                int num1 = (int)ItemView.InsertColumn(0U, "物品名称", 158, 24, "  物品的名字");


                var ckb = new DXCheckBox()
                {
                    Size = new Size(80, 24),
                    //AutoSize = true,
                    Checked = false,
                    Text = "提示",
                    BackColour = Color.Green,
                };

                ckb.CheckedChanged += (o, e) =>
                {
                    if (o is DXCheckBox box)
                        foreach (DXControl row in ItemView.Controls[1].Controls)
                        {
                            if (row.Controls[1] is DXCheckBox tmp)
                                tmp.Checked = box.Checked;
                        }
                };

                int num2 = (int)ItemView.InsertColumn(1U, ckb);


                ckb = new DXCheckBox()
                {
                    Size = new Size(80, 24),
                    //AutoSize = true,
                    Checked = false,
                    Text = "角色拾取",
                    BackColour = Color.Empty,
                };

                ckb.CheckedChanged += (o, e) =>
                {
                    if (o is DXCheckBox box)
                        foreach (DXControl row in ItemView.Controls[1].Controls)
                        {
                            if (row.Controls[2] is DXCheckBox tmp)
                                tmp.Checked = box.Checked;
                        }
                };

                int num3 = (int)ItemView.InsertColumn(2U, ckb);

                ckb = new DXCheckBox()
                {
                    Size = new Size(80, 24),
                    //AutoSize = true,
                    Checked = false,
                    Text = "宠物拾取",
                    BackColour = Color.Empty,
                };
                ckb.CheckedChanged += (o, e) =>
                {
                    if (o is DXCheckBox box)
                        foreach (DXControl row in ItemView.Controls[1].Controls)
                        {
                            if (row.Controls[3] is DXCheckBox tmp)
                                tmp.Checked = box.Checked;
                        }
                };

                int num4 = (int)ItemView.InsertColumn(3U, ckb);


                ckb = new DXCheckBox()
                {
                    Size = new Size(80, 24),
                    //AutoSize = true,
                    Checked = false,
                    Text = "显示",
                    BackColour = Color.Empty,
                };
                ckb.CheckedChanged += (o, e) =>
                {
                    if (o is DXCheckBox box)
                        foreach (DXControl row in ItemView.Controls[1].Controls)
                        {
                            if (row.Controls[4] is DXCheckBox tmp)
                                tmp.Checked = box.Checked;
                        }
                };

                int num5 = (int)ItemView.InsertColumn(4U, ckb);

                ItemFilter = new CItemFilter();

                string old_name = "./PickupFilter.ini";
                string new_name = $"./{CEnvir.LogonCharacterDesc}-PickupFilter.ini";

                if (File.Exists(old_name) && !File.Exists(new_name))
                {
                    try { File.Move(old_name, new_name); }
                    catch { }
                }

                ItemFilter.Initialize(new_name);
                Initialize();

                NeedSycFilters = true;
                SycFilters(true);
            }
            private void SearchItem()
            {
                string text = sTextBox.TextBox.Text;
                if (text == null || text.Length <= 0)
                    return;
                ItemView.SortByName(text);
            }
            public void SycFilters(bool first_syc)
            {
                if (!NeedSycFilters) return;

                List<string> filters = new List<string>();
                foreach (var pair in ItemFilter.dictItems)
                {
                    if (first_syc)
                    {
                        pair.Value.OldPicks = pair.Value.picks;
                        if (pair.Value.picks)
                            filters.Add($"{pair.Key},1");
                    }
                    else if (pair.Value.picks != pair.Value.OldPicks)
                    {
                        pair.Value.OldPicks = pair.Value.picks;
                        filters.Add($"{pair.Key},{(pair.Value.picks ? 1 : 0)}");
                    }
                }

                CEnvir.Enqueue(new PktFilterItem()
                {
                    FilterStr = filters,
                });
                NeedSycFilters = false;
            }

            private void RefreshItems(ItemType? type = null)
            {
                ItemView.RemoveAll();

                for (int index = 0; index < ItemFilter.Items.Count; ++index)
                {
                    CItemFilterSet citemFilterSet = ItemFilter.Items[index];
                    if (type != null && citemFilterSet.type != type) continue;
                    
                    if (citemFilterSet.name != null && citemFilterSet.name.Length != 0)
                    {
                        uint nItem = ItemView.InsertItem(uint.MaxValue, citemFilterSet.name);
                        DXCheckBox dxCheckBox1 = new DXCheckBox();
                        dxCheckBox1.AutoSize = false;
                        dxCheckBox1.Checked = citemFilterSet.hint;
                        dxCheckBox1.Tag = (object)index;
                        DXCheckBox dxCheckBox2 = dxCheckBox1;
                        dxCheckBox2.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(0, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 1U, dxCheckBox2);
                        DXCheckBox dxCheckBox4 = new DXCheckBox();
                        dxCheckBox4.AutoSize = false;
                        dxCheckBox4.Checked = citemFilterSet.pick;
                        dxCheckBox4.Tag = (object)index;
                        DXCheckBox dxCheckBox5 = dxCheckBox4;
                        dxCheckBox5.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(1, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 2U, dxCheckBox5);


                        DXCheckBox DXCheckBox16 = new DXCheckBox();
                        DXCheckBox16.AutoSize = false;
                        DXCheckBox16.Checked = citemFilterSet.picks;
                        DXCheckBox16.Tag = (object)index;
                        DXCheckBox DXCheckBox17 = DXCheckBox16;
                        DXCheckBox17.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(2, dxCheckBox.Checked);
                            NeedSycFilters = true;
                        };
                        ItemView.SetItem(nItem, 3U, DXCheckBox17);

                        DXCheckBox dxCheckBox6 = new DXCheckBox();
                        dxCheckBox6.AutoSize = false;
                        dxCheckBox6.Checked = citemFilterSet.show;
                        dxCheckBox6.Tag = (object)index;
                        DXCheckBox dxCheckBox7 = dxCheckBox6;
                        dxCheckBox7.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(3, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 4U, dxCheckBox7);

                        DXCheckBox dxCheckBox8 = new DXCheckBox();
                        dxCheckBox8.AutoSize = false;
                        dxCheckBox8.Checked = citemFilterSet.sell;
                        dxCheckBox8.Tag = (object)index;
                        DXCheckBox dxCheckBox9 = dxCheckBox8;
                        dxCheckBox9.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(4, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 5U, dxCheckBox9);
                        DXCheckBox dxCheckBox10 = new DXCheckBox();
                        dxCheckBox10.AutoSize = false;
                        dxCheckBox10.Checked = citemFilterSet.buy;
                        dxCheckBox10.Tag = (object)index;
                        DXCheckBox dxCheckBox11 = dxCheckBox10;
                        dxCheckBox11.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(5, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 6U, dxCheckBox11);
                        DXCheckBox dxCheckBox12 = new DXCheckBox();
                        dxCheckBox12.AutoSize = false;
                        dxCheckBox12.Checked = citemFilterSet.buy;
                        dxCheckBox12.Enabled = false;
                        dxCheckBox12.Tag = (object)index;
                        DXCheckBox dxCheckBox13 = dxCheckBox12;
                        dxCheckBox13.CheckedChanged += (o, e) =>
                        {
                            DXCheckBox dxCheckBox = o as DXCheckBox;
                            ItemFilter.Items[(int)dxCheckBox.Tag]?.SetValue(6, dxCheckBox.Checked);
                        };
                        ItemView.SetItem(nItem, 7U, dxCheckBox13);
                    }
                }

                ItemView.UpdateItems();
            }
            public void Initialize()
            {
                RefreshItems();
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                if (!ItemView.Visible)
                    return;
                DXListView itemView1 = ItemView;
                int x = 5;
                int y1 = Search.Location.Y;
                Size size1 = Search.Size;
                int height1 = size1.Height;
                int y2 = y1 + height1;
                Point point = new Point(x, y2);
                itemView1.Location = point;
                DXListView itemView2 = ItemView;
                size1 = Size;
                int width = size1.Width - 10;
                size1 = Size;
                int height2 = size1.Height - ItemView.Location.Y;
                Size size2 = new Size(width, height2);
                itemView2.Size = size2;
            }
        }

        public class DXViewRangeObjectTab : DXTab
        {
            public List<MapObject> Objects;

            public DXViewRangeObjectTab()
            {
                Objects = new List<MapObject>();
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
            }
        }

        public class DXMagicHelperTab : DXTab
        {
            private static List<ItemInfo> Amulets = null;
            private static List<ItemInfo> Poisons = null;
            private static void FillAmulets()
            {
                if (Amulets != null) return;

                Amulets = new List<ItemInfo>();
                foreach (var item in Globals.ItemInfoList.Binding)
                {
                    if (item.ItemType != ItemType.Amulet || item.BlockMonsterDrop) continue;
                    Amulets.Add(item);
                }
            }
            private static void FillPoison()
            {
                if (Poisons != null) return;

                Poisons = new List<ItemInfo>();
                foreach (var item in Globals.ItemInfoList.Binding)
                {
                    if (item.ItemType != ItemType.Poison || item.BlockMonsterDrop) continue;
                    Poisons.Add(item);
                }
            }

            public DXListView MagicView;
            private DXCheckBox chkLockAllPlayer;
            private DXCheckBox chkLockAllMonster;
            private bool _lockAllSyncing;

            public DXMagicHelperTab()
            {
                DXListView dxListView = new DXListView();
                dxListView.Parent = this;
                dxListView.Size = new Size(410, 405);
                dxListView.Location = new Point(140, 0);
                MagicView = dxListView;
                int num1 = (int)MagicView.InsertColumn(0U, "魔法名称", 110, 24, "只显示已学过的技能");
                int num2 = (int)MagicView.InsertColumn(1U, "等级", 40, 24, "技能等级");
                int num3 = (int)MagicView.InsertColumn(2U, "快捷键", 70, 24, "选中技能，按下F1-F12注册一个快捷键");
                int num5 = (int)MagicView.InsertColumn(3U, "锁人", 50, 24, "设置自动锁定人");
                int num6 = (int)MagicView.InsertColumn(4U, "锁怪", 50, 24, "设置自动锁定怪");
                int num7 = (int)MagicView.InsertColumn(5U, "毒符设定", 90, 24, "道士的自动换符设置");

                // 锁人 / 锁怪 全选：小方框直接嵌在「锁人」「锁怪」两个列头里、紧贴列名右侧，
                // 不再浮在列表左上角（旧版浮框会压住「魔法名称」表头上下边，很难看）。
                DXControl colLockPlayer = MagicView.Headers.Controls[3];
                DXControl colLockMonster = MagicView.Headers.Controls[4];
                chkLockAllPlayer = BigPatchDialog.CreateCheckBox(colLockPlayer, "", Math.Max(0, colLockPlayer.Size.Width - 16), 1, ((o, e) =>
                {
                    if (_lockAllSyncing) return;
                    bool on = ((DXCheckBox)o).Checked;
                    foreach (var m in Config.magics) m.LockPlayer = on;
                    UpdateMagic();
                }), false);
                chkLockAllMonster = BigPatchDialog.CreateCheckBox(colLockMonster, "", Math.Max(0, colLockMonster.Size.Width - 16), 1, ((o, e) =>
                {
                    if (_lockAllSyncing) return;
                    bool on = ((DXCheckBox)o).Checked;
                    foreach (var m in Config.magics) m.LockMonster = on;
                    UpdateMagic();
                }), false);
            }

            public override void OnSizeChanged(Size oValue, Size nValue)
            {
                base.OnSizeChanged(oValue, nValue);
                DXListView magicView = MagicView;
                Size size1 = Size;
                int width = size1.Width - 20;
                size1 = Size;
                int height = size1.Height - 20;
                Size size2 = new Size(width, height);
                magicView.Size = size2;
                MagicView.Location = new Point(10, 10);
            }

            public void SetShortcutKey(ClientUserMagic magic, Keys KeyCode)
            {
                SpellKey spellKey = SpellKey.None;
                foreach (KeyBindAction keyBindAction in CEnvir.GetKeyAction(KeyCode))
                {
                    switch (keyBindAction)
                    {
                        case KeyBindAction.SpellUse01:
                            spellKey = SpellKey.Spell01;
                            break;
                        case KeyBindAction.SpellUse02:
                            spellKey = SpellKey.Spell02;
                            break;
                        case KeyBindAction.SpellUse03:
                            spellKey = SpellKey.Spell03;
                            break;
                        case KeyBindAction.SpellUse04:
                            spellKey = SpellKey.Spell04;
                            break;
                        case KeyBindAction.SpellUse05:
                            spellKey = SpellKey.Spell05;
                            break;
                        case KeyBindAction.SpellUse06:
                            spellKey = SpellKey.Spell06;
                            break;
                        case KeyBindAction.SpellUse07:
                            spellKey = SpellKey.Spell07;
                            break;
                        case KeyBindAction.SpellUse08:
                            spellKey = SpellKey.Spell08;
                            break;
                        case KeyBindAction.SpellUse09:
                            spellKey = SpellKey.Spell09;
                            break;
                        case KeyBindAction.SpellUse10:
                            spellKey = SpellKey.Spell10;
                            break;
                        case KeyBindAction.SpellUse11:
                            spellKey = SpellKey.Spell11;
                            break;
                        case KeyBindAction.SpellUse12:
                            spellKey = SpellKey.Spell12;
                            break;
                        case KeyBindAction.SpellUse13:
                            spellKey = SpellKey.Spell13;
                            break;
                        case KeyBindAction.SpellUse14:
                            spellKey = SpellKey.Spell14;
                            break;
                        case KeyBindAction.SpellUse15:
                            spellKey = SpellKey.Spell15;
                            break;
                        case KeyBindAction.SpellUse16:
                            spellKey = SpellKey.Spell16;
                            break;
                        case KeyBindAction.SpellUse17:
                            spellKey = SpellKey.Spell17;
                            break;
                        case KeyBindAction.SpellUse18:
                            spellKey = SpellKey.Spell18;
                            break;
                        case KeyBindAction.SpellUse19:
                            spellKey = SpellKey.Spell19;
                            break;
                        case KeyBindAction.SpellUse20:
                            spellKey = SpellKey.Spell20;
                            break;
                        case KeyBindAction.SpellUse21:
                            spellKey = SpellKey.Spell21;
                            break;
                        case KeyBindAction.SpellUse22:
                            spellKey = SpellKey.Spell22;
                            break;
                        case KeyBindAction.SpellUse23:
                            spellKey = SpellKey.Spell23;
                            break;
                        case KeyBindAction.SpellUse24:
                            spellKey = SpellKey.Spell24;
                            break;
                        default:
                            continue;
                    }
                }
                if (spellKey == SpellKey.None)
                    return;
                switch (GameScene.Game.MagicBarBox.SpellSet)
                {
                    case 1:
                        magic.Set1Key = spellKey;
                        break;
                    case 2:
                        magic.Set2Key = spellKey;
                        break;
                    case 3:
                        magic.Set3Key = spellKey;
                        break;
                    case 4:
                        magic.Set4Key = spellKey;
                        break;
                }
                foreach (KeyValuePair<MagicInfo, ClientUserMagic> magic1 in GameScene.Game.User.Magics)
                {
                    if (magic1.Key == magic.Info)
                        GameScene.Game.MagicBox.Magics[magic1.Key].Refresh();
                    else if (magic1.Value.Set1Key == magic.Set1Key && (uint)magic.Set1Key > 0U)
                    {
                        magic1.Value.Set1Key = SpellKey.None;
                        GameScene.Game.MagicBox.Magics[magic1.Key].Refresh();
                    }
                    else if (magic1.Value.Set2Key == magic.Set2Key && (uint)magic.Set2Key > 0U)
                    {
                        magic1.Value.Set2Key = SpellKey.None;
                        GameScene.Game.MagicBox.Magics[magic1.Key].Refresh();
                    }
                    else if (magic1.Value.Set3Key == magic.Set3Key && (uint)magic.Set3Key > 0U)
                    {
                        magic1.Value.Set3Key = SpellKey.None;
                        GameScene.Game.MagicBox.Magics[magic1.Key].Refresh();
                    }
                    else if (magic1.Value.Set4Key == magic.Set4Key && (uint)magic.Set4Key > 0U)
                    {
                        magic1.Value.Set4Key = SpellKey.None;
                        GameScene.Game.MagicBox.Magics[magic1.Key].Refresh();
                    }
                }
                CEnvir.Enqueue((Packet)new MagicKey()
                {
                    Magic = magic.Info.Magic,
                    Set1Key = magic.Set1Key,
                    Set2Key = magic.Set2Key,
                    Set3Key = magic.Set3Key,
                    Set4Key = magic.Set4Key
                });
                GameScene.Game.MagicBarBox.UpdateIcons();
            }

            public void UpdateMagic()
            {
                if (GameScene.Game.User == null) return;

                FillAmulets();
                FillPoison();

                uint nItem = 0;
                MagicView.RemoveAll();
                Type type = typeof(SpellKey);
                foreach (KeyValuePair<MagicInfo, ClientUserMagic> magic in GameScene.Game.User.Magics)
                {
                    // ！ C48：新增高阶技能的 School 是 Passive/None，原来在这里被整段滤掉，
                    // 导致「魔法」标签里看不到、设不了快捷键、也勾不了锁怪。新技能一律放行。
                    if (magic.Value.Info.Magic == MagicType.None) continue;
                    if ((magic.Value.Info.School == MagicSchool.Passive || magic.Value.Info.School == MagicSchool.None)
                        && !MapControl.IsNewActiveSkill(magic.Value.Info.Magic)) continue;

                    ClientUserMagic clientUserMagic = magic.Value;

                    MagicHelper magicHelper = null;
                    for (int index = 0; index < Config.magics.Count; ++index)
                    {
                        if (Config.magics[index].TypeID == clientUserMagic.Info.Magic)
                        {
                            magicHelper = Config.magics[index];
                            break;
                        }
                    }
                    if (magicHelper == null)
                    {
                        magicHelper = new MagicHelper()
                        {
                            TypeID = clientUserMagic.Info.Magic,
                            Name = clientUserMagic.Info.Name,
                            Key = clientUserMagic.Set1Key,
                            LockPlayer = false,
                            LockMonster = false,
                            Amulet = -1
                        };
                        Config.magics.Add(magicHelper);
                    }

                    magicHelper.obj = (object)clientUserMagic;
                    magicHelper.Name = clientUserMagic.Info.Name;
                    nItem = MagicView.InsertItem(nItem, clientUserMagic.Info.Name);
                    DXControl control = MagicView.Items.Controls[(int)nItem];
                    control.Tag = (object)magicHelper;
                    MagicView.SetItem(nItem, 1U, clientUserMagic.Level.ToString() ?? "");

                    string text1 = "";
                    if ((uint)clientUserMagic.Set1Key > 0U)
                        text1 = Functions.GetEnumDesc(clientUserMagic.Set1Key);// type.GetMember(clientUserMagic.Set1Key.ToString())[0].GetCustomAttribute<DescriptionAttribute>().Description;

                    text1 = text1.Replace('\n', ' ');

                    (MagicView.SetItem(nItem, 2U, text1) as DXLabel).KeyUp += (EventHandler<KeyEventArgs>)((o, e) =>
                    {
                        DXControl dxControl = o as DXControl;
                        if (dxControl == null)
                            return;
                        MagicHelper tag = dxControl.Parent.Tag as MagicHelper;
                        if (tag == null)
                            return;
                        DescriptionAttribute customAttribute = typeof(SpellKey).GetMember(tag.Key.ToString())[0].GetCustomAttribute<DescriptionAttribute>();
                        dxControl.Text = customAttribute?.Description ?? "";
                        SetShortcutKey(tag.obj as ClientUserMagic, e.KeyCode);
                        e.Handled = true;
                    });
                    MagicView.SetItem(nItem, 3U, BigPatchDialog.CreateCheckBox(control, "", 0, 0, ((o, e) =>
                    {
                        DXCheckBox dxCheckBox = o as DXCheckBox;
                        if (dxCheckBox == null)
                            return;
                        MagicHelper tag = dxCheckBox.Parent.Tag as MagicHelper;
                        if (tag == null)
                            return;
                        tag.LockPlayer = dxCheckBox.Checked;
                    }), magicHelper.LockPlayer));
                    MagicView.SetItem(nItem, 4U, BigPatchDialog.CreateCheckBox(control, "", 0, 0, ((o, e) =>
                    {
                        DXCheckBox dxCheckBox = o as DXCheckBox;
                        if (dxCheckBox == null)
                            return;
                        MagicHelper tag = dxCheckBox.Parent.Tag as MagicHelper;
                        if (tag == null)
                            return;
                        tag.LockMonster = dxCheckBox.Checked;
                    }), magicHelper.LockMonster));
                    DXComboBox dxComboBox1 = new DXComboBox();
                    MagicView.SetItem(nItem, 5U, dxComboBox1);
                    DXListBoxItem dxListBoxItem1 = new DXListBoxItem();
                    dxListBoxItem1.Parent = dxComboBox1.ListBox;
                    dxListBoxItem1.Label.Text = "未选择";
                    dxListBoxItem1.Item = (object)-1;
                    dxComboBox1.SelectedItemChanged += ((o, e) =>
                    {
                        if (GameScene.Game.Observer)
                            return;
                        DXComboBox dxComboBox = o as DXComboBox;
                        if (dxComboBox == null)
                            return;
                        DXControl parent = dxComboBox.Parent;
                        if (parent == null)
                            return;
                        MagicHelper tag = parent.Tag as MagicHelper;
                        if (tag == null)
                            return;
                        tag.Amulet = (int)dxComboBox.SelectedItem;
                    });
                    if (clientUserMagic.Info.Magic == MagicType.PoisonDust)
                    {
                        DXListBoxItem listItem = new DXListBoxItem();
                        listItem.Parent = dxComboBox1.ListBox;
                        listItem.Label.Text = "红绿毒交替";
                        listItem.Item = 0;                        foreach (var item in Poisons)
                        {
                            listItem = new DXListBoxItem();
                            listItem.Parent = dxComboBox1.ListBox;
                            listItem.Label.Text = item.ItemName;
                            listItem.Item = item.Index;
                        }
                    }
                    else if (clientUserMagic.Info.Class == MirClass.Taoist)
                    { 
                        if (CEnvir.NeedAmulet(clientUserMagic.Info))
                        {
                            foreach (var amulet in Amulets)
                            {
                                DXListBoxItem dxListBoxItem2 = new DXListBoxItem();
                                dxListBoxItem2.Parent = dxComboBox1.ListBox;
                                dxListBoxItem2.Label.Text = amulet.ItemName;
                                dxListBoxItem2.Item = amulet.Index;
                            }
                        }
                        else
                        {
                            dxListBoxItem1.Label.Text = "";
                            dxListBoxItem1.Enabled = false;
                            dxComboBox1.Enabled = false;
                        }
                    }

                    dxComboBox1.ListBox.SelectItem((object)magicHelper.Amulet);
                }
                MagicView.UpdateItems();

                // 列头全选框跟随实际勾选状态（防止个别行手动取消后表头还显示全选）
                if (chkLockAllPlayer != null || chkLockAllMonster != null)
                {
                    _lockAllSyncing = true;
                    try
                    {
                        if (chkLockAllPlayer != null)
                            chkLockAllPlayer.Checked = Config.magics.Count > 0 && Config.magics.All(m => m.LockPlayer);
                        if (chkLockAllMonster != null)
                            chkLockAllMonster.Checked = Config.magics.Count > 0 && Config.magics.All(m => m.LockMonster);
                    }
                    finally { _lockAllSyncing = false; }
                }
            }
        }
    }
}

