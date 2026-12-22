using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using SlimDX;
using D3D9 = SlimDX.Direct3D9;
using static System.Net.Mime.MediaTypeNames;
using C = Library.Network.ClientPackets;
using System.Data;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class CharacterDialog : DXWindow
    {
        #region Properties
        private DXTabControl TabControl;
        private DXTab CharacterTab, StatsTab, HermitTab;
    private DXTab AllStatsTab;
    private DXListView AllStatsList;
    // 「全数值」页不参与标签直更，靠这两份索引在原行上改数字，避免每次刷新重建导致滚动条跳回顶部
    private readonly List<(DXLabel Label, Stat Stat)> _allStatsCells = new List<(DXLabel, Stat)>();
    private bool _allStatsBuilt;
        public DXLabel CharacterNameLabel, GuildNameLabel, GuildRankLabel;
        public DXLabel ShengWangLabel;

        // C294 师徒：人物面板名字后面追加「尊」（师傅）/「[师傅名]」（徒弟）
        // C295：「尊」加一层器魄那种加算光晕；徒弟标记改半角方括号 + 淡青色
        private DXControl _NamePanel;
        private DXLabel _MasterHonorLabel;
        private DXLabel _MasterOfLabel;
        private SoulGlowFx _MasterHonorGlow;
        // C299：光晕拆成三层——外层大光晕（铺开）+ 中层主光晕 + 压在字面上的柔光，单层加算在深底上几乎看不出来
        private SoulGlowFx _MasterHonorHalo;
        private SoulGlowFx _MasterHonorBloom;
        // C297：「尊」改成小篆位图（字库烘焙的 PNG，随 exe 内嵌），不再依赖系统字体
        private MasterSealBadge _MasterSeal;

        public DXImageControl MarriageIcon;

        public DXItemCell[] Grid { get; set; }

        public DXCheckBox ShowHelmetBox;

        public DXLabel WearWeightLabel, HandWeightLabel;
        public Dictionary<Stat, DXLabel> DisplayStats = new Dictionary<Stat, DXLabel>();
        public Dictionary<Stat, DXLabel> AttackStats = new Dictionary<Stat, DXLabel>();
        public Dictionary<Stat, DXLabel> AdvantageStats = new Dictionary<Stat, DXLabel>();
        public Dictionary<Stat, DXLabel> DisadvantageStats = new Dictionary<Stat, DXLabel>();

        public Dictionary<Stat, DXLabel> HermitDisplayStats = new Dictionary<Stat, DXLabel>();
        public Dictionary<Stat, DXLabel> HermitAttackStats = new Dictionary<Stat, DXLabel>();
        public DXLabel RemainingLabel;

        // 3.0.0.138-C198 器魄五槽（法宝格上方一排）
        // 3.0.0.237-C199：器魄只做一个「套装槽位」，单颗器魄的数值在器魄物品自身悬停时看，
        // 这里只负责显示套装是否激活、哪一阶、以及套装属性。
        private readonly DXControl SoulCell;
        private readonly DXLabel SoulChar;
        private readonly SoulGlowFx SoulGlowBack;    // 槽位后面的大范围光斑，可以溢出到框外
        private readonly SoulGlowFx SoulGlowFront;   // 盖在槽位上面的一层薄光，让光看起来在字/框前面

        public override WindowType Type => WindowType.CharacterBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisiblity => true;

        #endregion

        /// <summary>
        /// C294 师徒：按当前角色的师徒状态刷新人物面板名字后面的「尊」/「（师傅名）」。
        /// 名字在面板里是水平居中的，所以先量出名字实际宽度，再把两个标签接在名字右边缘。
        /// </summary>
        public void RefreshMasterMarks()
        {
            if (_MasterHonorLabel == null || _MasterOfLabel == null || _NamePanel == null || _MasterHonorGlow == null) return;
            if (_MasterHonorHalo == null || _MasterHonorBloom == null) return;
            if (CharacterNameLabel == null) return;

            PlayerObject self = GameScene.Game != null ? GameScene.Game.User : null;

            bool isMaster = self != null && self.IsMaster;
            string masterName = self == null ? string.Empty : (self.MasterName ?? string.Empty);

            // C297：小篆位图能正常加载就画位图（自己带笔画和描边，任何机器都一样），
            // 加载失败才退回原来的文字「尊」，避免光晕控件空转。
            bool sealReady = _MasterSeal != null && MasterSealBadge.EnsureTexture();

            _MasterHonorLabel.Visible = isMaster && !sealReady;
            if (_MasterSeal != null) _MasterSeal.Visible = isMaster && sealReady;
            _MasterOfLabel.Text = string.IsNullOrEmpty(masterName) ? string.Empty : $"[{masterName}]";
            _MasterOfLabel.Visible = !string.IsNullOrEmpty(masterName);
            _MasterHonorGlow.Visible = isMaster;
            _MasterHonorHalo.Visible = isMaster;
            _MasterHonorBloom.Visible = isMaster;

            if (!isMaster && !_MasterOfLabel.Visible) return;

            string name = CharacterNameLabel.Text ?? string.Empty;
            int nameWidth;

            try
            {
                nameWidth = TextRenderer.MeasureText(name, CharacterNameLabel.Font).Width;
            }
            catch
            {
                nameWidth = name.Length * 12;
            }

            int x = Math.Max(0, (_NamePanel.Size.Width - nameWidth) / 2) + nameWidth;

            if (isMaster)
            {
                int markWidth, markTop, markHeight;

                if (sealReady && _MasterSeal != null)
                {
                    // 小篆竖长体：固定 36 高，从名字行往下压 2 像素，视线自然落到印章上
                    markWidth = _MasterSeal.Size.Width;
                    markHeight = _MasterSeal.Size.Height;
                    markTop = 2;
                    _MasterSeal.Location = new Point(x + 2, markTop);
                }
                else
                {
                    _MasterHonorLabel.Location = new Point(x + 1, 0);
                    markWidth = _MasterHonorLabel.Size.Width;
                    markHeight = _MasterHonorLabel.Size.Height;
                    markTop = _MasterHonorLabel.Location.Y;
                }

                // 三层光都对齐到印记中心：外层雾光铺开、中层主光、上层柔光压在字面上
                int markCentreX = x + (sealReady ? 2 : 1) + markWidth / 2;
                int markCentreY = markTop + markHeight / 2;

                _MasterHonorHalo.Location = new Point(
                    markCentreX - _MasterHonorHalo.Size.Width / 2,
                    markCentreY - _MasterHonorHalo.Size.Height / 2);

                _MasterHonorGlow.Location = new Point(
                    markCentreX - _MasterHonorGlow.Size.Width / 2,
                    markCentreY - _MasterHonorGlow.Size.Height / 2);

                _MasterHonorBloom.Location = new Point(
                    markCentreX - _MasterHonorBloom.Size.Width / 2,
                    markCentreY - _MasterHonorBloom.Size.Height / 2);

                x += markWidth + 2;
            }

            if (_MasterOfLabel.Visible)
                _MasterOfLabel.Location = new Point(x + 2, 4);
        }

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);

            // C294：每次打开人物面板都按最新师徒状态重算一次
            if (nValue) RefreshMasterMarks();
        }

        public CharacterDialog()
        { 
            HasTitle = false;
            // enlarged width and height
            SetClientSize(new Size(266 + 12, 371 + 24));


            TabControl = new DXTabControl
            {
                Parent = this,
                Location = ClientArea.Location,
                Size = ClientArea.Size,
            };
            CharacterTab = new DXTab
            {
                Parent = TabControl,
                Border = true,
                TabButton = { Label = { Text = "角色" } },
            };
            CharacterTab.BeforeChildrenDraw += CharacterTab_BeforeChildrenDraw;
            StatsTab = new DXTab
            {
                Parent = TabControl,
                Border = true,
                TabButton = { Label = { Text = "属性" } },
            };
            AllStatsTab = new DXTab
            {
                Parent = TabControl,
                Border = true,
                TabButton = { Label = { Text = "全数值" } },
            };
            HermitTab = new DXTab
            {
                Parent = TabControl,
                Border = true,
                TabButton = { Label = { Text = "修炼" } },
            };
            DXControl namePanel = _NamePanel = new DXControl
            {
                Parent = CharacterTab,
                Size = new Size(150, 62),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                Location = new Point((CharacterTab.Size.Width - 150) / 2, 10),
            };
            CharacterNameLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(150, 20),
                ForeColour = Color.White,
                Outline = true,
                OutlineWeight = 2,
                Parent = namePanel,
                Font = new Font("宋体", CEnvir.FontSize(9F), FontStyle.Bold),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            GuildNameLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(150, 15),
                ForeColour = Color.FromArgb(255, 255, 181),
                Outline = false,
                Parent = namePanel,
                Location = new Point(0, CharacterNameLabel.Size.Height - 2),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            GuildRankLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(150, 15),
                ForeColour = Color.FromArgb(255, 206, 148),
                Outline = false,
                Parent = namePanel,
                Location = new Point(0, CharacterNameLabel.Size.Height+ GuildNameLabel.Size.Height - 4),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };

            ShengWangLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(150, 15),
                ForeColour = Color.FromArgb(236, 214, 150),
                Outline = true,
                OutlineWeight = 1,
                Parent = namePanel,
                Location = new Point(0, 44),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                Text = "声望  0",
            };

            // C294 师徒：师傅名字后面一个白色泛光的毛笔「尊」，徒弟名字后面「（师傅名）」小篆风格浅棕字。
            // C295：先建光晕（子控件按创建顺序绘制，光晕必须排在「尊」之前才会出现在字的下层）。
            // C299：单层加算在深底上几乎看不出来，改成三层叠加：
            //   外层 halo（铺开的暖雾）→ 中层 glow（主光）→ 印章 → 上层 bloom（压在字面上的辉光）
            // C301：整套光缩回到只包住印章的大小——之前 92×150 直接把名字行和声望行糊掉了。
            //       光团按篆体比例做竖椭圆，三层各带呼吸（周期/相位错开）。
            _MasterHonorHalo = new SoulGlowFx
            {
                Parent = namePanel,
                TextureWidth = 58,
                TextureHeight = 86,
                Rate = 0.72F,
                PulseAmplitude = 0.8F,
                PulsePeriod = 2.2F,
                PulsePhase = 0F,
                Size = new Size(58, 86),
                Location = new Point(0, 0),
                IsControl = false,
                Visible = false,
            };

            _MasterHonorGlow = new SoulGlowFx
            {
                Parent = namePanel,
                TextureWidth = 40,
                TextureHeight = 62,
                Rate = 0.88F,
                PulseAmplitude = 0.65F,
                PulsePeriod = 1.7F,
                PulsePhase = 0.45F,
                Size = new Size(40, 62),
                Location = new Point(0, 0),
                IsControl = false,
                Visible = false,
            };

            // C298/C300：小篆「尊」位图，20×40 按 1:1 贴（PNG 就是按这个尺寸烘焙的）
            // 篆体字形是竖长条，缩到名字行高（20px）笔画必糊，所以固定 36 高、从名字行往下压一点，
            // 不越出面板上边框。贴图是按像素 1:1 画的，这个 Size 只决定摆放位置，不改缩放。
            _MasterSeal = new MasterSealBadge
            {
                Parent = namePanel,
                Size = new Size(20, 40),
                Location = new Point(0, 2),
                IsControl = false,
                Visible = false,
            };

            // C299：压在印章上的一层柔光，让字自己也在发光（器魄那种观感）
            // C301：跟着篆体比例做竖椭圆，只贴住印章轮廓，不再向外铺开。
            _MasterHonorBloom = new SoulGlowFx
            {
                Parent = namePanel,
                TextureWidth = 22,
                TextureHeight = 40,
                Rate = 0.45F,
                PulseAmplitude = 0.5F,
                PulsePeriod = 1.25F,
                PulsePhase = 0.9F,
                Size = new Size(22, 40),
                Location = new Point(0, 0),
                IsControl = false,
                Visible = false,
            };

            _MasterHonorLabel = new DXLabel
            {
                Parent = namePanel,
                Text = "尊",
                Font = new Font("华文行楷", CEnvir.FontSize(13F), FontStyle.Bold),
                ForeColour = Color.FromArgb(255, 252, 235),
                Outline = true,
                OutlineWeight = 2,
                // C295：描边改深色。原来用浅蓝白描边 + 光晕，字被糊成一团白斑，看不出笔画。
                OutlineColour = Color.FromArgb(220, 0, 0, 0),
                IsControl = false,
                Visible = false,
            };

            _MasterOfLabel = new DXLabel
            {
                Parent = namePanel,
                Text = string.Empty,
                Font = new Font("隶书", CEnvir.FontSize(9F)),
                ForeColour = Color.FromArgb(178, 238, 238),
                Outline = true,
                OutlineWeight = 1,
                OutlineColour = Color.FromArgb(190, 0, 0, 0),
                IsControl = false,
                Visible = false,
            };

            TabControl.SelectedTab = CharacterTab;
            TabControl.SelectedTabChanged += (o, e) =>
            {
                if (TabControl.SelectedTab == AllStatsTab)
                    UpdateAllStatsList();
            };

            // AllStats list setup
            AllStatsList = new DXListView
            {
                Parent = AllStatsTab,
                Location = new Point(0, 0),
                Size = new Size(Math.Max(0, AllStatsTab.Size.Width), Math.Max(0, AllStatsTab.Size.Height)),
                ItemBorder = false,
                ItemHeight = 18,
                Hspac = 3,
                Vspac = 2,
            };
            int col0 = 75;
            int col2 = 100;
            int col1 = Math.Max(50, AllStatsList.Size.Width - col0 - col2 - 10);
            AllStatsList.InsertColumn(0, "Attribute", col0, AllStatsList.ItemHeight);
            AllStatsList.InsertColumn(1, "属性", col1, AllStatsList.ItemHeight);
            AllStatsList.InsertColumn(2, "数值", col2, AllStatsList.ItemHeight);
            AllStatsList.VScrollBar.Value = 0;
            AllStatsList.UpdateViewRect();
            AllStatsTab.SizeChanged += (o, e) =>
            {
                if (AllStatsList == null || AllStatsList.IsDisposed) return;
                AllStatsList.Location = new Point(0, 0);
                AllStatsList.Size = new Size(Math.Max(0, AllStatsTab.Size.Width), Math.Max(0, AllStatsTab.Size.Height));
                // Recalculate column widths
                if (AllStatsList.Headers.Controls.Count >= 3)
                {
                    int c0 = 75;
                    int c2 = 100;
                    int c1 = Math.Max(50, AllStatsList.Size.Width - col0 - col2 - 10);
                    AllStatsList.Headers.Controls[0].Size = new Size(c0, AllStatsList.Headers.Size.Height);
                    AllStatsList.Headers.Controls[1].Size = new Size(c1, AllStatsList.Headers.Size.Height);
                    AllStatsList.Headers.Controls[2].Size = new Size(c2, AllStatsList.Headers.Size.Height);
                }
                AllStatsList.UpdateViewRect();
            };

            MarriageIcon = new DXImageControl
            {
                Parent = namePanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1298,
                Location = new Point(5, namePanel.Size.Height - 16),
                Visible = false,
            };

            Grid = new DXItemCell[Globals.EquipmentSize];

            DXItemCell cell;
            Grid[(int)EquipmentSlot.Weapon] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36 - 80, CharacterTab.Size.Height - 15 - 36 - 250),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Weapon,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 35);

            Grid[(int)EquipmentSlot.Shield] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36 - 40, CharacterTab.Size.Height - 15 - 36 - 250),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Shield,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 105);

            Grid[(int)EquipmentSlot.Armour] = cell = new DXItemCell
            {
                Location = new Point(15 + 80, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Armour,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 34);

            Grid[(int)EquipmentSlot.Shoes] = cell = new DXItemCell
            {
                Location = new Point(15, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Shoes,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 36);

            Grid[(int)EquipmentSlot.Torch] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 170),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Torch,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 38);

            Grid[(int)EquipmentSlot.Emblem] = cell = new DXItemCell
            {
                Location = new Point(15 + 40, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Emblem,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 104);

            Grid[(int)EquipmentSlot.Helmet] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 250),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Helmet,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 37);

            Grid[(int)EquipmentSlot.Necklace] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 120),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Necklace,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 33);

            Grid[(int)EquipmentSlot.BraceletL] = cell = new DXItemCell
            {
                Location = new Point(15, CharacterTab.Size.Height - 15 - 36 - 80),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.BraceletL,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 32);

            Grid[(int)EquipmentSlot.BraceletR] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 80),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.BraceletR,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 32);

            Grid[(int)EquipmentSlot.RingL] = cell = new DXItemCell
            {
                Location = new Point(15, CharacterTab.Size.Height - 15 - 36 - 40),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.RingL,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 31);

            Grid[(int)EquipmentSlot.RingR] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 40),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.RingR,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 31);


            Grid[(int)EquipmentSlot.Poison] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36 - 80, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Poison,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 40);

            Grid[(int)EquipmentSlot.Amulet] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36 - 40, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Amulet,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 39);


            Grid[(int)EquipmentSlot.HorseArmour] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36 - 210),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.HorseArmour,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 82);

            Grid[(int)EquipmentSlot.Flower] = cell = new DXItemCell
            {
                Location = new Point(CharacterTab.Size.Width - 15 - 36, CharacterTab.Size.Height - 15 - 36),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Flower,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 81);

            // 3.0 翅膀槽：左列第 4 行空位，空格底图用物品库现成的天使之翼图标（帧 2034）
            Grid[(int)EquipmentSlot.Wing] = cell = new DXItemCell
            {
                Location = new Point(15, CharacterTab.Size.Height - 15 - 36 - 120),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Wing,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => DrawWingSlot((DXItemCell)o);

            // 3.0.0.24 法宝槽：画在翅膀格正上方一格，只放法宝（ItemType.Fabao），火炬位仍归金身等火炬类
            Grid[(int)EquipmentSlot.Fabao] = cell = new DXItemCell
            {
                Location = new Point(15, CharacterTab.Size.Height - 15 - 36 - 120 - 40),
                Parent = CharacterTab,
                FixedBorder = true,
                Border = true,
                ItemGrid = GameScene.Game.Equipment,
                Slot = (int)EquipmentSlot.Fabao,
                GridType = GridType.Equipment,
            };
            cell.BeforeDraw += (o, e) => DrawFabaoSlot((DXItemCell)o);

            // 3.0.0.237-C199 器魄套装槽：法宝格正上方一个小格，只在五槽同阶、套装激活时显示阶位字
            //（初/贰/叁…），悬停看该阶套装属性；未激活时格子空着，悬停给出提示。
            // 3.0.0.239-C201：光改用「加算混合的径向光斑贴图」画，不受槽位 36×36 边框裁切，
            // 一大一小两层：后面那层可以溢出框外做氛围光，前面那层薄薄盖在框和字上。
            int soulY = CharacterTab.Size.Height - 15 - 36 - 120 - 40 - 44;

            SoulGlowBack = new SoulGlowFx
            {
                Parent = CharacterTab,
                // 贴图是 128×128，Sprite 是左上角对齐贴图尺寸，所以按 64 回推中心才能压在 36 格正中
                Location = new Point(-31, soulY - 46),
                Size = new Size(128, 128),
                IsControl = false,
                Visible = false,
            };

            SoulCell = new DXControl
            {
                Parent = CharacterTab,
                Location = new Point(15, soulY),
                Size = new Size(36, 36),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                Hint = "",
            };

            SoulChar = new DXLabel
            {
                Parent = SoulCell,
                IsControl = false,
                AutoSize = false,
                Size = new Size(36, 36),
                Font = new Font("宋体", CEnvir.FontSize(12F), FontStyle.Bold),
                ForeColour = Color.FromArgb(255, 252, 220),
                Outline = true,
                OutlineWeight = 2,
                OutlineColour = Color.FromArgb(120, 70, 10),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                Visible = false,
            };

            SoulGlowFront = new SoulGlowFx
            {
                Parent = CharacterTab,
                // C207：完全照 C201 的比例——前层是小光斑（72×72），压在 36 格正中
                Location = new Point(-3, soulY - 18),
                Size = new Size(72, 72),
                TextureWidth = 72,
                TextureHeight = 72,
                IsControl = false,
                Visible = false,
            };

            ShowHelmetBox = new DXCheckBox
            {
                AutoSize = true,
                Parent = CharacterTab,
                Hint = "显示头盔",
                ReadOnly = true,
            };
            ShowHelmetBox.Location = new Point(CharacterTab.Size.Width - ShowHelmetBox.Size.Width - 13, 57);
            ShowHelmetBox.MouseClick += (o, e) =>
            {
                CEnvir.Enqueue(new C.HelmetToggle { HideHelmet = ShowHelmetBox.Checked });
            };

            int y = 0;
            int offset = 35;
            int base_width = (StatsTab.Size.Width - 50) / 4;
            DXLabel label = new DXLabel
            {
                Parent = StatsTab,
                Text = "物防:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 10);

            DisplayStats[Stat.MaxAC] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "魔防:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.MaxMR] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "破坏:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.MaxDC] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "攻速:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.AttackSpeed] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "精神魔攻:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.MaxSC] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "自然魔攻:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.MaxMC] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "准确度:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.Accuracy] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "敏捷度:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.Agility] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "腕力:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            HandWeightLabel = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "负重:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            WearWeightLabel = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "舒适度:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.Comfort] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "生命窃取:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.LifeSteal] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "幸运:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.Luck] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "力量:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.Strength] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "暴击率:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.CriticalChance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "暴伤(PvE):"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.CriticalDamage] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "捡拾范围:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.PickUpRadius] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "经验增益:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.ExperienceRate] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "金币增益:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, y += 20);

            DisplayStats[Stat.GoldRate] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "掉率增益:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, y);

            DisplayStats[Stat.DropRate] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, y),
                ForeColour = Color.White,
                Text = "0"
            };


            #region Attack


            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "攻击元素:"
            };
            label.Location = new Point(70 - label.Size.Width, 190 + 25);

            DXImageControl icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 600,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     火",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AttackStats[Stat.FireAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };
            
            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 601,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     冰",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AttackStats[Stat.IceAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 602,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     雷",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AttackStats[Stat.LightningAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 603,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     风",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AttackStats[Stat.WindAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 604,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     神圣",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AttackStats[Stat.HolyAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 605,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     暗黑",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AttackStats[Stat.DarkAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 606,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     幻影",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AttackStats[Stat.PhantomAttack] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            #endregion

            #region Resistance


            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "元素抵抗:"
            };
            label.Location = new Point(70  - label.Size.Width, 245 + 25);


            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 600,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     火",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AdvantageStats[Stat.FireResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 601,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     冰",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AdvantageStats[Stat.IceResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 602,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     雷",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AdvantageStats[Stat.LightningResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 603,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     风",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            AdvantageStats[Stat.WindResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 604,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     神圣",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AdvantageStats[Stat.HolyResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 605,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     暗黑",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AdvantageStats[Stat.DarkResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 606,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     幻影",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AdvantageStats[Stat.PhantomResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.GameInter,
                Index = 1517,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     物理",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            AdvantageStats[Stat.PhysicalResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            #endregion

            #region Resistance


            label = new DXLabel
            {
                Parent = StatsTab,
                Text = "元素畏惧:"
            };
            label.Location = new Point(70 - label.Size.Width, 300 + 25);

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 600,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     火",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            DisadvantageStats[Stat.FireResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 601,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     冰",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            DisadvantageStats[Stat.IceResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 602,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     雷",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            DisadvantageStats[Stat.LightningResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 603,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     风",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            DisadvantageStats[Stat.WindResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 604,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     神圣",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            DisadvantageStats[Stat.HolyResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 605,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     暗黑",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            DisadvantageStats[Stat.DarkResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 606,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     幻影",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            DisadvantageStats[Stat.PhantomResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text ="0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = StatsTab,
                LibraryFile = LibraryFile.GameInter,
                Index = 1517,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     物理",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            DisadvantageStats[Stat.PhysicalResistance] = new DXLabel
            {
                Parent = StatsTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            #endregion

            base_width = (HermitTab.Size.Width - 50) / 4;

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "物防:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, 15);

            HermitDisplayStats[Stat.MaxAC] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "魔防:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, 15);

            HermitDisplayStats[Stat.MaxMR] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "破坏:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, 35);

            HermitDisplayStats[Stat.MaxDC] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "自然魔攻:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, 55);

            HermitDisplayStats[Stat.MaxMC] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0-0"
            };

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "精神魔攻:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, 55);

            HermitDisplayStats[Stat.MaxSC] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0-0"
            };
            
            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "生命:"
            };
            label.Location = new Point(offset + base_width - label.Size.Width, 75);

            HermitDisplayStats[Stat.Health] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0"
            };

            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "魔法:"
            };
            label.Location = new Point(offset + base_width * 3 - label.Size.Width, 75);

            HermitDisplayStats[Stat.Mana] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0"
            };


            #region Attack
            
            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "元素攻击:"
            };
            label.Location = new Point(70 - label.Size.Width, 90 + 20);

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 600,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     火",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            HermitAttackStats[Stat.FireAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 601,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     冰",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            HermitAttackStats[Stat.IceAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 602,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     雷",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            HermitAttackStats[Stat.LightningAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 603,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     风",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 150, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2);

            HermitAttackStats[Stat.WindAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 604,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     神圣",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            HermitAttackStats[Stat.HolyAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 605,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     暗黑",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 50, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            HermitAttackStats[Stat.DarkAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = HermitTab,
                LibraryFile = LibraryFile.ProgUse,
                Index = 606,
                ForeColour = Color.FromArgb(60, 60, 60),
                Hint = "     幻影",
            };
            icon.Location = new Point(label.Location.X + label.Size.Width + 100, label.Location.Y + (label.Size.Height - icon.Size.Height) / 2 + 25);

            HermitAttackStats[Stat.PhantomAttack] = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(icon.Location.X + icon.Size.Width, label.Location.Y + 25),
                ForeColour = Color.FromArgb(60, 60, 60),
                Text = "0",
                Tag = icon,
            };

            #endregion


            label = new DXLabel
            {
                Parent = HermitTab,
                Text = "未使用修炼点:"
            };
            label.Location = new Point(HermitTab.Size.Width / 2 - label.Size.Width / 2, 150 + 20);

            RemainingLabel = new DXLabel
            {
                Parent = HermitTab,
                Location = new Point(label.Location.X + label.Size.Width - 5, label.Location.Y),
                ForeColour = Color.White,
                Text = "0"
            };

            DXCheckBox check = new DXCheckBox
            {
                AutoSize = true,
                Parent = HermitTab,
                Text = "显示确认窗口",
                Checked = true,
            };
            check.Location = new Point(HermitTab.Size.Width - check.Size.Width - 5, HermitTab.Size.Height - check.Size.Height - 10);

            DXButton but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(50, 180 + 20),
                Label = { Text = "物防" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确定要提升物理防御?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxAC });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxAC });
                }
            };

            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(150, but.Location.Y),
                Label = { Text = "魔防" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight),
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升魔法防御力?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxMR });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxMR });
                }
            };

            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(50, but.Location.Y + 25),
                Label = { Text = "生命" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升生命值?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.Health });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.Health });
                }
            };

            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(150, but.Location.Y ),
                Label = { Text = "魔法" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升魔法量?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.Mana });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.Mana });
                }
            };


            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(100, but.Location.Y + 25),
                Label = { Text = "破坏" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升物理破坏力?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxDC });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxDC });
                }
            };

            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(50, but.Location.Y + 25),
                Label = { Text = "自然魔攻" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升自然魔法攻击力?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxMC });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxMC });
                }
            };

            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(150, but.Location.Y ),
                Label = { Text = "精神魔攻" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升精神魔法攻击力?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxSC });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.MaxSC });
                }
            };


            but = new DXButton
            {
                Parent = HermitTab,
                Location = new Point(100, but.Location.Y + 25),
                Label = { Text = "元素" },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight)
            };
            but.MouseClick += (o, e) =>
            {
                if (MapObject.User.HermitPoints == 0) return;

                if (check.Checked)
                {
                    DXMessageBox box = new DXMessageBox("确认要提升你的元素攻击力?", "修炼确认", DXMessageBoxButtons.YesNo);

                    box.YesButton.MouseClick += (o1, e1) =>
                    {
                        CEnvir.Enqueue(new C.Hermit { Stat = Stat.WeaponElement });
                    };
                }
                else
                {
                    CEnvir.Enqueue(new C.Hermit { Stat = Stat.WeaponElement });
                }
            };


        }

        #region Methods
        public void Draw(DXItemCell cell, int index)
        {
            if (InterfaceLibrary == null) return;

            if (cell.Item != null) return;

            Size s = InterfaceLibrary.GetSize(index);
            int x = (cell.Size.Width - s.Width) / 2 + cell.DisplayArea.X;
            int y = (cell.Size.Height - s.Height) / 2 + cell.DisplayArea.Y;

            InterfaceLibrary.Draw(index, x, y, Color.White, false, 0.2F, ImageType.Image);
        }

        public void DrawWingSlot(DXItemCell cell)
        {
            if (cell.Item != null) return;

            MirLibrary library;

            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.StoreItems, out library)) return;

            Size s = library.GetSize(2034);
            int x = (cell.Size.Width - s.Width) / 2 + cell.DisplayArea.X;
            int y = (cell.Size.Height - s.Height) / 2 + cell.DisplayArea.Y;

            library.Draw(2034, x, y, Color.White, false, 0.2F, ImageType.Image);
        }

        /// <summary>法宝空格底图：用物品库里的法宝图标（打神鞭 2800）淡显</summary>
        public void DrawFabaoSlot(DXItemCell cell)
        {
            if (cell.Item != null) return;

            MirLibrary library;

            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.StoreItems, out library)) return;

            Size s = library.GetSize(2800);
            int x = (cell.Size.Width - s.Width) / 2 + cell.DisplayArea.X;
            int y = (cell.Size.Height - s.Height) / 2 + cell.DisplayArea.Y;

            library.Draw(2800, x, y, Color.White, false, 0.2F, ImageType.Image);
        }
        
        /// <summary>3.0.0.237-C199：只刷新一个器魄套装槽（阶位字 + 悬停看套装属性）。</summary>
        public void UpdateSoulSlots()
        {
            GameScene game = GameScene.Game;
            if (game == null || SoulCell == null) return;

            bool active = game.SoulSetActive;

            // 五槽同阶时五个阶位字一样，取第一个非空的即可
            string tier = "";
            for (int i = 0; i < 5; i++)
            {
                string t = game.SoulTiers[i] ?? "";
                if (t.Length > 0) { tier = t; break; }
            }

            // 3.0.0.242-C204：只要槽里已经有器魄就把阶位字和光显示出来；套装没凑齐时提示“未激活”，
            // 不要让玩家看到一片空白还以为功能没做。
            bool show = tier.Length > 0;

            SoulChar.Text = show ? tier : "";
            SoulChar.Visible = show;

            SoulGlowBack.Visible = show;
            SoulGlowFront.Visible = show;

            // SetStats 里既有套装属性，也有 ◆ 开头的单颗器魄属性（C203 服务端下发）
            List<string> setLines = new List<string>();
            List<string> soulLines = new List<string>();

            if (game.SoulSetStats != null)
            {
                foreach (string line in game.SoulSetStats)
                {
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.StartsWith("◆")) soulLines.Add(line);
                    else setLines.Add(line);
                }
            }

            string hint;
            if (active)
            {
                hint = $"{game.SoulSetName}（套装已激活）\n{string.Join("\n", setLines)}";
            }
            else
            {
                hint = "器魄套装：未激活\n金木水火土五槽装同一阶器魄才激活";
            }

            if (soulLines.Count > 0)
                hint += "\n" + string.Join("\n", soulLines);

            SoulCell.Hint = hint;

            string sig = $"{active}|{tier}|{show}";

            if (sig != _lastSoulSig)
            {
                _lastSoulSig = sig;
                CEnvir.SoulLog($"UpdateSoulSlots：active={active} tier=\"{tier}\" show={show}");
            }
        }

        private static string _lastSoulSig;

        private void CharacterTab_BeforeChildrenDraw(object sender, EventArgs e)
        {
            // 器魄套装激活时，两团加算光斑错相位呼吸（后层大范围、前层小范围）
            if (SoulGlowBack != null && SoulGlowBack.Visible)
            {
                float t = (Environment.TickCount % 1600) / 1600F;

                // C207：套用 C201 的原始呼吸参数（后 0.30~0.85、前 0.12~0.42）
                SoulGlowBack.Rate = 0.30F + 0.55F * (float)Math.Abs(Math.Sin(t * Math.PI));
                SoulGlowFront.Rate = 0.12F + 0.30F * (float)Math.Abs(Math.Sin((t * Math.PI) + 1.1));
            }
            MirLibrary library;

            int x = 120;
            int y = 270 + 29;

            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Equip, out library)) return;

            if (Grid[(int)EquipmentSlot.Armour].Item != null)
            {
                int index = Grid[(int)EquipmentSlot.Armour].Item.Info.Image;

                MirLibrary effectLibrary;

                if (CEnvir.LibraryList.TryGetValue(LibraryFile.EquipEffect_UI, out effectLibrary))
                {
                    MirImage image = null;
                    switch (index)
                    {
                        //All
                        case 962:
                            image = effectLibrary.CreateImage(1700 + (GameScene.Game.MapControl.Animation % 10), ImageType.Image);
                            break;
                        case 972:
                            image = effectLibrary.CreateImage(1720 + (GameScene.Game.MapControl.Animation % 10), ImageType.Image);
                            break;

                        //War
                        case 963:
                            image = effectLibrary.CreateImage(400 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;
                        case 973:
                            image = effectLibrary.CreateImage(420 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;

                        //Wiz
                        case 964:
                            image = effectLibrary.CreateImage(300 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;
                        case 974:
                            image = effectLibrary.CreateImage(320 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;

                        //Tao
                        case 965:
                            image = effectLibrary.CreateImage(200 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;
                        case 975:
                            image = effectLibrary.CreateImage(220 + (GameScene.Game.MapControl.Animation % 15), ImageType.Image);
                            break;

                        //Ass
                        case 2007:
                            image = effectLibrary.CreateImage(500 + (GameScene.Game.MapControl.Animation % 13), ImageType.Image);
                            break;
                        case 2017:
                            image = effectLibrary.CreateImage(520 + (GameScene.Game.MapControl.Animation % 13), ImageType.Image);
                            break;

                        case 942:
                            image = effectLibrary.CreateImage(700, ImageType.Image);
                            break;
                        case 961:
                            image = effectLibrary.CreateImage(1600, ImageType.Image);
                            break;
                        case 982:
                            image = effectLibrary.CreateImage(800, ImageType.Image);
                            break;
                        case 983:
                            image = effectLibrary.CreateImage(1200, ImageType.Image);
                            break;
                        case 984:
                            image = effectLibrary.CreateImage(1100, ImageType.Image);
                            break;
                        case 1022:
                            image = effectLibrary.CreateImage(900, ImageType.Image);
                            break;
                        case 1023:
                            image = effectLibrary.CreateImage(1300, ImageType.Image);
                            break;
                        case 1002:
                            image = effectLibrary.CreateImage(1000, ImageType.Image);
                            break;
                        case 1003:
                            image = effectLibrary.CreateImage(1400, ImageType.Image);
                            break;

                        case 952:
                            image = effectLibrary.CreateImage(720, ImageType.Image);
                            break;
                        case 971:
                            image = effectLibrary.CreateImage(1620, ImageType.Image);
                            break;
                        case 992:
                            image = effectLibrary.CreateImage(820, ImageType.Image);
                            break;
                        case 993:
                            image = effectLibrary.CreateImage(1220, ImageType.Image);
                            break;
                        case 994:
                            image = effectLibrary.CreateImage(1120, ImageType.Image);
                            break;
                        case 1032:
                            image = effectLibrary.CreateImage(920, ImageType.Image);
                            break;
                        case 1033:
                            image = effectLibrary.CreateImage(1320, ImageType.Image);
                            break;
                        case 1012:
                            image = effectLibrary.CreateImage(1020, ImageType.Image);
                            break;
                        case 1013:
                            image = effectLibrary.CreateImage(1420, ImageType.Image);
                            break;
                    }
                    if (image != null)
                    {

                        bool oldBlend = DXManager.Blending;
                        float oldRate = DXManager.BlendRate;

                        DXManager.SetBlend(true, 0.8F);

                        PresentTexture(image.Image, CharacterTab, new Rectangle(DisplayArea.X + x + image.OffSetX, DisplayArea.Y + y + image.OffSetY, image.Width, image.Height), ForeColour, this);

                        DXManager.SetBlend(oldBlend, oldRate);
                    }
                }
            }

            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.ProgUse, out library)) return;

            if (MapObject.User.Class == MirClass.Assassin && MapObject.User.Gender == MirGender.Female && MapObject.User.HairType == 1 && Grid[(int) EquipmentSlot.Helmet].Item == null)
                library.Draw(1160, DisplayArea.X + x, DisplayArea.Y + y, MapObject.User.HairColour, true, 1F, ImageType.Image);

            switch (MapObject.User.Gender)
            {
                case MirGender.Male:
                    library.Draw(0, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                    break;
                case MirGender.Female:
                    library.Draw(1, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                    break;
            }


            if (CEnvir.LibraryList.TryGetValue(LibraryFile.Equip, out library))
            {
                if (Grid[(int) EquipmentSlot.Armour].Item != null)
                {
                    int index = Grid[(int) EquipmentSlot.Armour].Item.Info.Image;

                    MirLibrary effectLibrary;

                    if (CEnvir.LibraryList.TryGetValue(LibraryFile.EquipEffect_UI, out effectLibrary))
                    {
                        switch (index)
                        {
                            case 942:
                                effectLibrary.Draw(700, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                                break;
                            case 952:
                                effectLibrary.Draw(720, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                                break;
                        }
                    }



                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Grid[(int) EquipmentSlot.Armour].Item.Colour, true, 1F, ImageType.Overlay);
                }

                if (Grid[(int)EquipmentSlot.Weapon].Item != null)
                {
                    int index = Grid[(int)EquipmentSlot.Weapon].Item.Info.Image;

                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Grid[(int)EquipmentSlot.Weapon].Item.Colour, true, 1F, ImageType.Overlay);

                    if (Grid[(int)EquipmentSlot.Weapon].Item.Info.Rarity == Rarity.Elite && CEnvir.LibraryList.TryGetValue(LibraryFile.EquipEffect_UI, out var effectLibrary))
                    {
                        MirImage image = null;

                        switch (index)
                        {
                            case 2529:
                            case 2530:
                                image = effectLibrary.CreateImage(1900 + (GameScene.Game.MapControl.Animation % 12), ImageType.Image);
                                break;
                            case 1075:
                            case 1076:
                                image = effectLibrary.CreateImage(2000 + (GameScene.Game.MapControl.Animation % 10), ImageType.Image);
                                break;
                            case 3422:
                                image = effectLibrary.CreateImage(3183 + (GameScene.Game.MapControl.Animation % 30), ImageType.Image);
                                break;
                            default:
                                //image = effectLibrary.CreateImage(1932 + (GameScene.Game.MapControl.Animation % 30), ImageType.Image);
                                break;
                        }

                        if (image != null)
                        {

                            bool oldBlend = DXManager.Blending;
                            float oldRate = DXManager.BlendRate;
                            DXManager.SetBlend(true, 0.8F);
                            PresentTexture(image.Image, CharacterTab, new Rectangle(DisplayArea.X + x + image.OffSetX, DisplayArea.Y + y + image.OffSetY, image.Width, image.Height), ForeColour, this);
                            DXManager.SetBlend(oldBlend, oldRate);
                        }
                    }
                }
                if (Grid[(int)EquipmentSlot.Shield].Item != null)
                {
                    int index = Grid[(int)EquipmentSlot.Shield].Item.Info.Image;
                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                    library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Grid[(int)EquipmentSlot.Shield].Item.Colour, true, 1F, ImageType.Overlay);
                }
            }


            if (Grid[(int) EquipmentSlot.Helmet].Item != null && library != null)
            {
                int index = Grid[(int) EquipmentSlot.Helmet].Item.Info.Image;

                library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Color.White, true, 1F, ImageType.Image);
                //library.Draw(index, DisplayArea.X + x, DisplayArea.Y + y, Grid[(int) EquipmentSlot.Helmet].Item.Colour, true, 1F, ImageType.Overlay);
            }
            else if (MapObject.User.HairType > 0)
            {
                library = CEnvir.LibraryList[LibraryFile.ProgUse];

                switch (MapObject.User.Class)
                {
                    case MirClass.Warrior:
                    case MirClass.Wizard:
                    case MirClass.Taoist:
                        switch (MapObject.User.Gender)
                        {
                            case MirGender.Male:
                                library.Draw(60 + MapObject.User.HairType - 1, DisplayArea.X + x, DisplayArea.Y + y, MapObject.User.HairColour, true, 1F, ImageType.Image);
                                break;
                            case MirGender.Female:
                                library.Draw(80 + MapObject.User.HairType - 1, DisplayArea.X + x, DisplayArea.Y + y, MapObject.User.HairColour, true, 1F, ImageType.Image);
                                break;
                        }
                        break;
                    case MirClass.Assassin:
                        switch (MapObject.User.Gender)
                        {
                            case MirGender.Male:
                                library.Draw(1100 + MapObject.User.HairType - 1, DisplayArea.X + x, DisplayArea.Y + y, MapObject.User.HairColour, true, 1F, ImageType.Image);
                                break;
                            case MirGender.Female:
                                library.Draw(1120 + MapObject.User.HairType - 1, DisplayArea.X + x, DisplayArea.Y + y, MapObject.User.HairColour, true, 1F, ImageType.Image);
                                break;
                        }
                        break;
                }
            }
        }

        public void UpdateStats()
        {
            UpdateSoulSlots();

            foreach (KeyValuePair<Stat, DXLabel> pair in DisplayStats)
                pair.Value.Text = MapObject.User.Stats.GetFormat(pair.Key);

            
            foreach (KeyValuePair<Stat, DXLabel> pair in AttackStats)
            {

                if (MapObject.User.Stats[pair.Key] > 0)
                {
                    pair.Value.Text = $"+{MapObject.User.Stats[pair.Key]}";
                    pair.Value.ForeColour = Color.DeepSkyBlue;
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.White;
                }
                else
                {
                    pair.Value.Text = "0";
                    pair.Value.ForeColour = Color.FromArgb(60, 60, 60);
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.FromArgb(60, 60, 60);
                }
            }

            foreach (KeyValuePair<Stat, DXLabel> pair in AdvantageStats)
            {
                if (MapObject.User.Stats[pair.Key] > 0)
                {
                    pair.Value.Text = $"x{MapObject.User.Stats[pair.Key]}";
                    pair.Value.ForeColour = Color.Lime;
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.White;
                }
                else
                {
                    pair.Value.Text = "0";
                    pair.Value.ForeColour = Color.FromArgb(60, 60, 60);
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.FromArgb(60, 60, 60);
                }
            }

            foreach (KeyValuePair<Stat, DXLabel> pair in DisadvantageStats)
            {
                pair.Value.Text = MapObject.User.Stats.GetFormat(pair.Key);

                if (MapObject.User.Stats[pair.Key] < 0)
                {
                    pair.Value.Text = $"x{Math.Abs(MapObject.User.Stats[pair.Key])}";
                    pair.Value.ForeColour = Color.IndianRed;
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.White;
                }
                else
                {
                    pair.Value.Text = "0";
                    pair.Value.ForeColour = Color.FromArgb(60, 60, 60);
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.FromArgb(60, 60, 60);
                }
            }


            foreach (KeyValuePair<Stat, DXLabel> pair in HermitDisplayStats)
                pair.Value.Text = MapObject.User.HermitStats.GetFormat(pair.Key);


            foreach (KeyValuePair<Stat, DXLabel> pair in HermitAttackStats)
            {

                if (MapObject.User.HermitStats[pair.Key] > 0)
                {
                    pair.Value.Text = $"+{MapObject.User.HermitStats[pair.Key]}";
                    pair.Value.ForeColour = Color.White;
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.White;
                }
                else
                {
                    pair.Value.Text = "0";
                    pair.Value.ForeColour = Color.FromArgb(60, 60, 60);
                    ((DXImageControl)pair.Value.Tag).ForeColour = Color.FromArgb(60, 60, 60);
                }
            }

            RemainingLabel.Text = MapObject.User.HermitPoints.ToString();

            // 「全数值」页只有在切页时才构建，之前换装备/镶取器魄后这一页数字不会跟，必须在这里同步刷值
            if (TabControl != null && !TabControl.IsDisposed && TabControl.SelectedTab == AllStatsTab)
                RefreshAllStatsValues();

        }
        private readonly (string Title, Stat[] Stats)[] _statSections = new[]
        {
            ("基础数值", new[] {
                Stat.Health,
                Stat.Mana,
                Stat.BaseHealth,
                Stat.BaseMana,
                Stat.MaxAC,
                Stat.MaxMR,
                Stat.MaxDC,
                Stat.MaxMC,
                Stat.MaxSC,
                Stat.AttackSpeed,
                Stat.Agility,
                Stat.Accuracy,
                Stat.Comfort,
                Stat.BagWeight,
                Stat.WearWeight,
                Stat.HandWeight,
            }),
            ("进阶属性", new[] {
                Stat.Luck,
                Stat.Strength,
                Stat.CriticalChance,
                Stat.CriticalDamage,
                Stat.LifeSteal,
                Stat.PhysicalResistance,
                Stat.ReflectDamage,
                Stat.ParalysisChance,
                Stat.SlowChance,
                Stat.SilenceChance,
                Stat.DamageAdd,
                Stat.DamageReduction,
            }),
            ("收益加成", new[] {
                Stat.ExperienceRate,
                Stat.GoldRate,
                Stat.DropRate,
                Stat.SkillRate
            }),
            ("属性加成", new[] {
                Stat.HealthPercent,
                Stat.ManaPercent,
                Stat.DCPercent,
                Stat.SCPercent,
                Stat.MCPercent,
                Stat.PetHPPercent,
                Stat.PetDCPercent
            }),
            ("其他属性", new[] {
                Stat.PickUpRadius,
                Stat.MagicSpeed,
                Stat.CritReduction,
                Stat.JMCriticalDamage,
                Stat.BlockChance,
                Stat.EvasionChance,
                Stat.PoisonResistance,
                Stat.ProtectionRing,
                Stat.JudgementOfHeaven,
                Stat.Rebirth
            }),
        };

        private void UpdateAllStatsList()
        {
            if (AllStatsList == null || AllStatsList.IsDisposed) return;

            AllStatsList.VScrollBar.Value = 0;
            AllStatsList.RemoveAll();
            _allStatsCells.Clear();
            _allStatsBuilt = false;

            for (int i = 0; i < _statSections.Length; i++)
            {
                var section = _statSections[i];
                // Insert section title with custom styling
                uint titleRow = AllStatsList.InsertItem(AllStatsList.ItemCount, "");
                
                // Create custom title label with styling
                DXLabel titleLabel = new DXLabel
                {
                    Text = $"{i + 1}. {section.Title}",
                    ForeColour = Color.FromArgb(122, 103, 61), // Darker brown color
                    AutoSize = false,
                };
                
                AllStatsList.SetItem(titleRow, 0, titleLabel);
                AllStatsList.SetItem(titleRow, 1, "");
                AllStatsList.SetItem(titleRow, 2, "");

                // Insert each stat in the section
                foreach (Stat stat in section.Stats)
                {
                    string value = null;
                    // col0: enum name (Stat), col1: display title (StatDescription if present)
                    string enumName = stat.ToString();
                    string displayName = enumName;
                    var mi = typeof(Stat).GetMember(stat.ToString())[0];
                    var desc = mi.GetCustomAttribute<StatDescription>();
                    if (desc != null && !string.IsNullOrEmpty(desc.Title))
                        displayName = desc.Title;

                    // Use user's stats formatting where applicable
                    if (MapObject.User?.Stats != null)
                        value = MapObject.User.Stats.GetFormat(stat) ?? MapObject.User.Stats[stat].ToString();
                    else
                        value = "0";

                    uint row = AllStatsList.InsertItem(AllStatsList.ItemCount, "");
                    
                    // Set first column with hint
                    DXControl col0Control = AllStatsList.SetItem(row, 0, enumName);
                    if (col0Control is DXLabel col0Label)
                    {
                        col0Label.Hint = enumName;
                    }
                    
                    // Set second column to right align
                    DXControl col1Control = AllStatsList.SetItem(row, 1, displayName);
                    if (col1Control is DXLabel col1Label)
                    {
                        col1Label.DrawFormat = TextFormatFlags.Right;
                    }
                    
                    // Set third column to white color for numeric values
                    DXControl col2Control = AllStatsList.SetItem(row, 2, value);
                    if (col2Control is DXLabel col2Label)
                    {
                        col2Label.ForeColour = Color.White;
                        _allStatsCells.Add((col2Label, stat));
                    }
                }
            }

            _allStatsBuilt = true;
            AllStatsList.UpdateScrollBar();
            AllStatsList.UpdateItems();
        }

        /// <summary>
        /// 「全数值」页的值刷新：只改已有行的数字，不重建列表、不动滚动位置。
        /// </summary>
        private void RefreshAllStatsValues()
        {
            if (!_allStatsBuilt || AllStatsList == null || AllStatsList.IsDisposed || _allStatsCells.Count == 0) return;

            for (int i = 0; i < _allStatsCells.Count; i++)
            {
                DXLabel label = _allStatsCells[i].Label;
                if (label == null || label.IsDisposed) continue;

                Stat stat = _allStatsCells[i].Stat;
                string value = MapObject.User?.Stats != null
                    ? (MapObject.User.Stats.GetFormat(stat) ?? MapObject.User.Stats[stat].ToString())
                    : "0";
                if (label.Text != value) label.Text = value;
            }

            AllStatsList.UpdateItems();
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (TabControl != null)
                {
                    if (!TabControl.IsDisposed)
                        TabControl.Dispose();

                    TabControl = null;
                }

                if (CharacterTab != null)
                {
                    if (!CharacterTab.IsDisposed)
                        CharacterTab.Dispose();

                    CharacterTab = null;
                }

                if (StatsTab != null)
                {
                    if (!StatsTab.IsDisposed)
                        StatsTab.Dispose();

                    StatsTab = null;
                }

                if (HermitTab != null)
                {
                    if (!HermitTab.IsDisposed)
                        HermitTab.Dispose();

                    HermitTab = null;
                }

                if (CharacterNameLabel != null)
                {
                    if (!CharacterNameLabel.IsDisposed)
                        CharacterNameLabel.Dispose();

                    CharacterNameLabel = null;
                }

                if (GuildNameLabel != null)
                {
                    if (!GuildNameLabel.IsDisposed)
                        GuildNameLabel.Dispose();

                    GuildNameLabel = null;
                }

                if (GuildRankLabel != null)
                {
                    if (!GuildRankLabel.IsDisposed)
                        GuildRankLabel.Dispose();

                    GuildRankLabel = null;
                }

                if (MarriageIcon != null)
                {
                    if (!MarriageIcon.IsDisposed)
                        MarriageIcon.Dispose();

                    MarriageIcon = null;
                }

                if (Grid != null)
                {
                    for (int i = 0; i < Grid.Length; i++)
                    {
                        if (Grid[i] != null)
                        {
                            if (!Grid[i].IsDisposed)
                                Grid[i].Dispose();

                            Grid[i] = null;
                        }
                    }

                    Grid = null;
                }

                if (WearWeightLabel != null)
                {
                    if (!WearWeightLabel.IsDisposed)
                        WearWeightLabel.Dispose();

                    WearWeightLabel = null;
                }

                if (HandWeightLabel != null)
                {
                    if (!HandWeightLabel.IsDisposed)
                        HandWeightLabel.Dispose();

                    HandWeightLabel = null;
                }

                foreach (KeyValuePair<Stat, DXLabel> pair in DisplayStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                DisplayStats.Clear();
                DisplayStats = null;

                foreach (KeyValuePair<Stat, DXLabel> pair in AttackStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                AttackStats.Clear();
                AttackStats = null;

                foreach (KeyValuePair<Stat, DXLabel> pair in AdvantageStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                AdvantageStats.Clear();
                AdvantageStats = null;

                foreach (KeyValuePair<Stat, DXLabel> pair in DisadvantageStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                DisadvantageStats.Clear();
                DisadvantageStats = null;

                foreach (KeyValuePair<Stat, DXLabel> pair in HermitDisplayStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                HermitDisplayStats.Clear();
                HermitDisplayStats = null;

                foreach (KeyValuePair<Stat, DXLabel> pair in HermitAttackStats)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }
                HermitAttackStats.Clear();
                HermitAttackStats = null;

                if (RemainingLabel != null)
                {
                    if (!RemainingLabel.IsDisposed)
                        RemainingLabel.Dispose();

                    RemainingLabel = null;
                }

            }

        }

        #endregion

        /// <summary>
        /// 3.0.0.180-C297：小篆「尊」位图控件。
        /// 起因：DXLabel 走 GDI TextRenderer，玩家机器上没有篆体/行楷，字只能退回宋体，永远做不出
        /// 篆书笔画；也没有可靠的运行时注册私有字体（GDI 不认 PrivateFontCollection）。
        /// 所以把开源小篆字库里的「尊」离线烘焙成 PNG 内嵌进 exe，运行时贴成纹理自绘：
        /// 字形、粗细、描边全部固定，不随玩家系统字体变化。
        /// </summary>
        private sealed class MasterSealBadge : DXControl
        {
            private const string ResourceName = "Client.UI.master_seal_zun.png";

            private static D3D9.Texture _Texture;
            private static bool _Attempted;

            /// <summary>尝试加载一次内嵌位图；成功返回 true（静态缓存，全客户端只建一张纹理）。</summary>
            public static bool EnsureTexture()
            {
                if (_Texture != null && !_Texture.Disposed) return true;
                if (_Attempted && _Texture == null) return false;

                _Attempted = true;

                if (DXManager.Device == null) { _Attempted = false; return false; }

                try
                {
                    System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();

                    using (System.IO.Stream stream = asm.GetManifestResourceStream(ResourceName))
                    {
                        if (stream == null) return false;

                        using (Bitmap source = new Bitmap(stream))
                        {
                            int width = source.Width;
                            int height = source.Height;

                            using (Bitmap bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                            {
                                using (Graphics graphics = Graphics.FromImage(bitmap))
                                {
                                    graphics.Clear(Color.Transparent);
                                    graphics.DrawImage(source, new Rectangle(0, 0, width, height));
                                }

                                D3D9.Texture texture = new D3D9.Texture(DXManager.Device, width, height, 1,
                                    D3D9.Usage.None, D3D9.Format.A8R8G8B8, D3D9.Pool.Managed);

                                DataRectangle rect = texture.LockRectangle(0, D3D9.LockFlags.Discard);

                                System.Drawing.Imaging.BitmapData data = bitmap.LockBits(
                                    new Rectangle(0, 0, width, height),
                                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                                unsafe
                                {
                                    byte* dst = (byte*)rect.Data.DataPointer;
                                    byte* src = (byte*)data.Scan0;

                                    for (int y = 0; y < height; y++)
                                        Buffer.MemoryCopy(src + y * data.Stride, dst + y * rect.Pitch, rect.Pitch, width * 4);
                                }

                                bitmap.UnlockBits(data);
                                texture.UnlockRectangle(0);
                                rect.Data.Dispose();

                                _Texture = texture;
                                return true;
                            }
                        }
                    }
                }
                catch
                {
                    _Texture = null;
                    _Attempted = false;
                    return false;
                }
            }

            protected override void DrawControl()
            {
                if (!IsVisible) return;
                if (DisplayArea.Width <= 0 || DisplayArea.Height <= 0) return;
                if (!EnsureTexture()) return;

                try
                {
                    bool oldBlend = DXManager.Blending;
                    float oldRate = DXManager.BlendRate;

                    // 位图带 alpha 通道：走普通 alpha 混合（不走加算），黑描边才能压住背景
                    DXManager.SetBlend(false, 1F);

                    DXManager.Sprite.Draw(_Texture, Vector3.Zero,
                        new Vector3(DisplayArea.X, DisplayArea.Y, 0),
                        new Color4(1F, 1F, 1F, 1F));

                    CEnvir.DPSCounter++;

                    DXManager.SetBlend(oldBlend, oldRate);
                }
                catch
                {
                    // 设备重置后贴图失效，丢掉下次重建
                    _Texture = null;
                    _Attempted = false;
                }
            }
        }

        /// <summary>
        /// 3.0.0.239-C201：加算混合的径向光斑控件。
        /// 为什么不继续用 DXLabel：DXLabel 的纹理就是它自己的 Size，22 号字画在 36×36 里会被自己的
        /// 贴图边界裁掉，光永远出不了槽位框。这里改成自绘 128×128 的径向渐变贴图，
        /// 用 Sprite + 加算混合绘制，控件尺寸大于槽位时就能把光投到框外。
        /// </summary>
        private sealed class SoulGlowFx : DXControl
        {
            private static readonly Dictionary<string, D3D9.Texture> GlowTextures = new Dictionary<string, D3D9.Texture>();

            /// <summary>C301：4×4 有序抖动矩阵（Bayer），用来打散渐变的 8 位量化台阶。</summary>
            private static readonly int[] Bayer4 =
            {
                 0,  8,  2, 10,
                12,  4, 14,  6,
                 3, 11,  1,  9,
                15,  7, 13,  5,
            };

            /// <summary>
            /// 光斑贴图尺寸（像素）。按 1:1 贴图绘制、不做缩放，所以要做椭圆光就等直接画成椭圆贴图。
            /// C299：宽高分开给，配合竖长的篆体「尊」，光团也变成竖椭圆。
            /// </summary>
            public int TextureWidth = 128;
            public int TextureHeight = 128;

            /// <summary>加算强度上限 0~1（越大越亮）。</summary>
            public float Rate = 0.4F;

            /// <summary>呼吸幅度 0~1：0 = 不呼吸，0.7 = 最暗时只剩三成亮度，明暗起伏肉眼可见。</summary>
            public float PulseAmplitude;

            /// <summary>一个完整呼吸周期（秒），越小越快。</summary>
            public float PulsePeriod = 2F;

            /// <summary>相位偏移（秒）：三层错开相位，不同时亮到顶，看起来像活的。</summary>
            public float PulsePhase;

            private static string Key(int width, int height)
            {
                return width + "x" + height;
            }

            private static void EnsureTexture(int width, int height)
            {
                string key = Key(width, height);

                if (GlowTextures.ContainsKey(key)) return;

                try
                {
                    D3D9.Texture texture = new D3D9.Texture(DXManager.Device, width, height, 1, D3D9.Usage.None, D3D9.Format.A8R8G8B8, D3D9.Pool.Managed);

                    DataRectangle rect = texture.LockRectangle(0, D3D9.LockFlags.Discard);

                    // C301：不再用 PathGradientBrush 画。贴图这么小，画出来的渐进只有几级灰度，
                    // 放大后肉眼就是一圈圈台阶。改成逐像素解析式衰减 + 4×4 有序抖动：
                    // 台阶被打散成细噪点，看上去是连续渐淡，边缘也真正衰减到 0。
                    byte[] pixels = new byte[rect.Pitch * height];

                    float halfWidth = width / 2F;
                    float halfHeight = height / 2F;

                    for (int y = 0; y < height; y++)
                    {
                        int row = y * rect.Pitch;

                        for (int x = 0; x < width; x++)
                        {
                            float dx = (x + 0.5F - halfWidth) / halfWidth;
                            float dy = (y + 0.5F - halfHeight) / halfHeight;
                            float r = (float)Math.Sqrt(dx * dx + dy * dy);

                            float v;

                            if (r >= 1F)
                            {
                                v = 0F;
                            }
                            else
                            {
                                // 余弦平方：中心 1、边缘 0，两端导数都为 0，既没有硬边也不会出现亮圈
                                v = (float)Math.Cos(r * Math.PI * 0.5D);
                                v = v * v * 255F;
                            }

                            if (v > 0F) v += Bayer4[(y & 3) * 4 + (x & 3)] / 16F - 0.5F;

                            int level = (int)v;

                            if (level < 0) level = 0;
                            else if (level > 255) level = 255;

                            int offset = row + x * 4;

                            // 内存里是 BGRA（A8R8G8B8），暖白：R 最高、B 最低
                            pixels[offset + 0] = (byte)(level * 232 / 255);
                            pixels[offset + 1] = (byte)(level * 250 / 255);
                            pixels[offset + 2] = (byte)level;
                            pixels[offset + 3] = 255;
                        }
                    }

                    Marshal.Copy(pixels, 0, rect.Data.DataPointer, pixels.Length);

                    texture.UnlockRectangle(0);
                    GlowTextures[key] = texture;
                }
                catch
                {
                    // 设备丢失/重建时下次再试
                }
            }

            /// <summary>当前帧的呼吸强度：在 Rate 与 Rate×(1-Amplitude) 之间按正弦往复。</summary>
            private float CurrentRate()
            {
                float rate = Rate;

                if (PulseAmplitude > 0.001F && PulsePeriod > 0.05F)
                {
                    double seconds = CEnvir.Now.TimeOfDay.TotalSeconds + PulsePhase;
                    float wave = (float)Math.Sin(seconds * Math.PI * 2D / PulsePeriod);

                    rate *= 1F - PulseAmplitude * 0.5F * (1F - wave);
                }

                if (rate < 0F) rate = 0F;
                if (rate > 1F) rate = 1F;

                return rate;
            }

            protected override void DrawControl()
            {
                if (!IsVisible) return;
                if (DisplayArea.Width <= 0 || DisplayArea.Height <= 0) return;

                int width = TextureWidth;
                int height = TextureHeight;

                EnsureTexture(width, height);

                D3D9.Texture texture;

                if (!GlowTextures.TryGetValue(Key(width, height), out texture) || texture == null) return;

                float rate = CurrentRate();

                if (rate <= 0.01F) return;

                try
                {
                    bool oldBlend = DXManager.Blending;
                    float oldRate = DXManager.BlendRate;

                    DXManager.SetBlend(true, rate);

                    // SetBlend 在“已经是加算状态”时会直接 return，沿用它上一次的 BlendFactor，
                    // 呼吸的明暗就传不进去。这里每帧强制把混合因子写成本层的当前强度。
                    byte factor = (byte)Math.Min(255, Math.Max(0, (int)(255 * rate)));

                    DXManager.Device.SetRenderState(D3D9.RenderState.BlendFactor,
                        Color.FromArgb(factor, factor, factor, factor).ToArgb());

                    DXManager.Sprite.Draw(texture, Vector3.Zero,
                        new Vector3(DisplayArea.X, DisplayArea.Y, 0), new Color4(1F, 1F, 1F, 1F));

                    CEnvir.DPSCounter++;

                    DXManager.SetBlend(oldBlend, oldRate);
                }
                catch
                {
                    // 设备重置/贴图失效时不要让界面崩，丢掉旧贴图下次重建
                    GlowTextures.Remove(Key(width, height));
                }
            }
        }
    }
}
