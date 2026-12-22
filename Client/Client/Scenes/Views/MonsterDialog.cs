using System;
using System.Drawing;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using System.Collections.Generic;
using System.Linq;


//Cleaned
namespace Client.Scenes.Views
{
    public sealed class MonsterDialog : DXWindow
    {
        private sealed class DropCompareByName : IEqualityComparer<Library.SystemModels.DropInfo>
        {
            public bool Equals(Library.SystemModels.DropInfo x, Library.SystemModels.DropInfo y)
            {
                return x.Item.ItemName == y.Item.ItemName;
            }

            public int GetHashCode(Library.SystemModels.DropInfo obj)
            {
                return obj.Item.GetHashCode();
            }
        }

        #region Properties

        #region Monster

        public MonsterObject Monster
        {
            get => _Monster;
            set
            {
                if (_Monster == value || (value != null && value.Dead)) return;

                MonsterObject oldValue = _Monster;
                _Monster = value;

                OnMonsterChanged(oldValue, value);
            }
        }
        private MonsterObject _Monster;
        public void OnMonsterChanged(MonsterObject oValue, MonsterObject nValue)
        {
            Visible = Monster != null && Config.MonsterBoxVisible;

            if (Monster == null) return;

            NameLabel.Text = Monster.MonsterInfo.MonsterName;
            RaceLabel.Text = Monster.MonsterInfo.CanTame ? "生" : (Monster.MonsterInfo.Undead ? "死" : "魔");
            LevelLabel.Text = Monster.MonsterInfo.Level.ToString();

            RefreshStats();
        }

        #endregion

        #region Expanded

        public bool Expanded
        {
            get => _Expanded;
            set
            {
                if (_Expanded == value) return;

                bool oldValue = _Expanded;
                _Expanded = value;

                OnExpandedChanged(oldValue, value);
            }
        }
        private bool _Expanded;
        public event EventHandler<EventArgs> ExpandedChanged;
        public void OnExpandedChanged(bool oValue, bool nValue)
        {
            ExpandButton.Index = Expanded ? 44 : 46;

            Size = Expanded ? new Size(Size.Width, ExpandPanel.Location.Y + ExpandPanel.Size.Height + 4) : new Size(186, 54);
            Config.MonsterBoxExpanded = Expanded;

            UpdateDrops();

            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion
        
        public DXImageControl AttackIcon;

        public DXLabel LevelLabel, HealthLabel, ACLabel, MRLabel, DCLabel, RaceLabel;
        public DXLabel NameLabel { get; set; }
        public DXLabel FireResistLabel, IceResistLabel, LightningResistLabel, WindResistLabel, HolyResistLabel, DarkResistLabel, PhantomResistLabel, PhysicalResistLabel;
        public DXButton ExpandButton;

        private DXControl ExpandPanel { get; set; }

        // 3.0.0.170-C94：名字框与血条的底板，用于在展开掉落时把宽度拉到与列表一致
        private DXControl NamePanel;
        private DXControl HealthPanel;

        private DXControl DropsPanel { get; set; }

        private readonly List<DXLabel> DropsList = new List<DXLabel>();

        public override WindowType Type => WindowType.MonsterBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisiblity => false;
        #endregion

        public MonsterDialog()
        {
            HasTitle = false;
            HasFooter = false;
            HasTopBorder = false;
            TitleLabel.Visible = false;
            CloseButton.Visible = false;
            Opacity = 0.3F;

            Size = new Size(186, 54);
            Location = new Point(250, 50);
            DXControl panel = new DXControl
            {
                Size = new Size(31, 20),
                Location = new Point(5, 5),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                BackColour = Color.Black,
                Parent = this,
                Opacity = 0.6F,
                DrawTexture = true,
                IsControl = false
            };

            LevelLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(30,18),
                Location = new Point(0,0),
                Border = true,
                Parent = panel,
                ForeColour = Color.White,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                IsControl = false
            };

            NamePanel = new DXControl
            {
                Size = new Size(140, 20),
                Location = new Point(41, 5),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                BackColour = Color.Black,
                Parent = this,
                Opacity = 0.6F,
                DrawTexture = true,
                IsControl = false
            };

            RaceLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(24, 18),
                BorderSize = 1,
                Location = new Point(0, 0),
                Border = true,
                Parent = NamePanel,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                IsControl = false
            };

            NameLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(115, 18),
                Location = new Point(24, 0),
                Border = true,
                Parent = NamePanel,
                ForeColour = Color.White,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                IsControl = false
            };

            HealthPanel = new DXControl
            {
                Size = new Size(121, 16),
                Location = new Point(41, 32),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                BackColour = Color.Black,
                Parent = this,
                Opacity = 0.6F,
                DrawTexture = true,
                IsControl = false
            };

            HealthLabel = new DXLabel
            {
                AutoSize = false,
                Size = new Size(120, 18),
                Location = new Point(41, 30),
                Border = true,
                Parent = this,
                ForeColour = Color.White,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                IsControl = false
            };

            HealthPanel.AfterDraw += (o, e) =>
            {
                if (Monster == null) return;

                MirLibrary lib;

                if (!CEnvir.LibraryList.TryGetValue(LibraryFile.GameInter, out lib)) return;


                ClientObjectData data;
                GameScene.Game.DataDictionary.TryGetValue(Monster.ObjectID, out data);

                float percent = Monster.CompanionObject != null ? 1 : 0;
                //if (MapObject.User.Stats[Stat.Health] == 0) return;

                if (data != null && data.MaxHealth > 0)
                    percent = Math.Min(1, Math.Max(0, data.Health / (float)data.MaxHealth));// MapObject.User.CurrentHP / (float)MapObject.User.Stats[Stat.Health]));

                if (percent == 0) return;

                MirImage image = lib.CreateImage(5430, ImageType.Image);

                if (image == null || image.Image == null) return;

                // 3.0.0.171-C95：血量条底板已随面板拉宽，红条必须按底板宽度横向拉伸，
                // 否则固定宽贴图只填左侧一段、右侧留黑边，血量数字还会跑到条外（用户反馈「显示不完全」）。
                int barX = HealthPanel.DisplayArea.X + 1;
                int barY = HealthPanel.DisplayArea.Y + 2;
                int barFull = HealthPanel.Size.Width - 2;
                if (barFull <= 0) return;

                int srcW = (int)Math.Round(image.Width * percent);
                if (srcW <= 0) return;

                float barScale = barFull / (float)image.Width;

                DXManager.Sprite.Flush();
                DXManager.Sprite.Transform = SlimDX.Matrix.Scaling(barScale, 1F, 0F)
                                           * SlimDX.Matrix.Translation(barX * (1F - barScale), 0F, 0F);
                DXManager.Sprite.Draw(image.Image, new Rectangle(0, 0, srcW, image.Height), SlimDX.Vector3.Zero, new SlimDX.Vector3(barX, barY, 0), Color.White);
                DXManager.Sprite.Transform = SlimDX.Matrix.Identity;
            };


            ExpandPanel = new DXControl
            {
                Size = new Size(31, 20),
                Location = new Point(5, 30),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                BackColour = Color.Black,
                Parent = this,
                Opacity = 0.6F,
                DrawTexture = true,
                PassThrough =  true,
            };

            AttackIcon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Opacity = 0.7F,
                Location =  new Point(5,0),
                IsControl = false

            };

            ExpandButton = new DXButton
            {
                Parent = this,
                Location = new Point(167, 34),
                LibraryFile = LibraryFile.Interface,
                Index = 46
            };
            ExpandButton.MouseClick += (o, e) => Expanded = !Expanded;

            ExpandPanel = new DXControl
            {
                Size = new Size(Size.Width - 10, 95),
                Location = new Point(5, 60),
                Border = true,
                BorderColour = Color.FromArgb(198, 166, 99),
                BackColour = Color.Black,
                Parent = this,
                Opacity = 0.6F,
                DrawTexture = true,
                PassThrough = true,
            };

            DXLabel label = new DXLabel
            {
                Parent = ExpandPanel,
                IsControl = false,
                Text = "物防:"
            };
            // 3.0.0.218-C161：物防/魔防/破坏改为各占一行、标签左对齐，窗口才收得窄
            label.Location = new Point(6, 3);

            ACLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(52, 3),
                ForeColour = Color.White,
            };

            label = new DXLabel
            {
                Parent = ExpandPanel,
                IsControl = false,
                Text = "魔防:"
            };
            label.Location = new Point(6, 19);

            MRLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(52, 19),
                ForeColour = Color.White,
            };
            label = new DXLabel
            {
                Parent = ExpandPanel,
                IsControl = false,
                Text = "破坏:"
            };
            label.Location = new Point(6, 35);

            DCLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(52, 35),
                ForeColour = Color.White,
            };

            DXImageControl icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1510,
                Location = new Point(5, 53),
                Hint = "火"
            };

            FireResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 55),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1511,
                Location = new Point(icon.Location.X + 43, 53),
                Hint = "冰"
            };

            IceResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 55),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1512,
                Location = new Point(icon.Location.X + 43, 53),
                Hint = "雷"
            };

            LightningResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 55),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1513,
                Location = new Point(icon.Location.X + 43, 53),
                Hint = "风"
            };

            WindResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 55),
                Tag = icon,
            };


            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1514,
                Location = new Point(5, 75),
                Hint = "神圣",
            };

            HolyResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 77),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1515,
                Location = new Point(icon.Location.X + 43, 75),
                Hint = "暗黑",
            };

            DarkResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 77),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1516,
                Location = new Point(icon.Location.X + 43, 75),
                Hint = "幻影",
            };

            PhantomResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 77),
                Tag = icon,
            };

            icon = new DXImageControl
            {
                Parent = ExpandPanel,
                LibraryFile = LibraryFile.GameInter,
                Index = 1517,
                Location = new Point(icon.Location.X + 43, 75),
                Hint = "物理"
            };

            PhysicalResistLabel = new DXLabel
            {
                Parent = ExpandPanel,
                Location = new Point(icon.Location.X + icon.Size.Width, 77),
                Tag = icon,
            };

            Expanded = Config.MonsterBoxExpanded;

            UpdateDrops();
        }

        private void UpdateDrops()
        {
            if (DropsList.Count > 0)
                foreach (var drop in DropsList)
                    drop.Dispose();

            DropsList.Clear();

            int panel_height = 95;

            if (ExpandPanel == null) return;

            if ((Monster?.MonsterInfo?.Drops ?? null) == null || !Expanded)
            {
                ExpandPanel.Size = new Size(176, panel_height);
                Size = new Size(186, 54);
                ResizeHeader(176);
                return;
            }


            panel_height += 15;

            // 3.0.0.164-C88：掉落列表改为「全部显示」。
            // 原逻辑在条目超过 12 条时，先砍掉 Common 的消耗品/材料/球类，再砍 30 级以下的普通装备，
            // 结果老虎 18 条掉落只剩「大师徽章、青铜盾牌、结晶」3 条，六色球、药丸、金币全被吃掉。
            // 现在只保留「数据层明确不掉」的两类：节日活动掉落(EasterEvent)、标记 BlockMonsterDrop 的物品。
            List<Library.SystemModels.DropInfo> drops = Monster.MonsterInfo.Drops
                .Where(n => n.Item != null
                         && n.Chance > 0
                         && n.Amount > 0
                         && !n.EasterEvent
                         && !n.Item.BlockMonsterDrop)
                .GroupBy(n => n.Item.ItemName)
                .Select(g => g.OrderByDescending(n => n.Chance).First())
                .OrderByDescending(n => n.Chance)
                .ToList();

            const int RowHeight = 20;
            const int ColGap = 12;   // 同一行相邻两个物品名之间的间距
            const int PadX = 6;      // 左右内边距

            if (drops.Count == 0)
            {
                panel_height += RowHeight + 10;
                ExpandPanel.Size = new Size(176, panel_height);
                Size = new Size(186, ExpandPanel.Location.Y + ExpandPanel.Size.Height + 4);
                ResizeHeader(176);
                return;
            }

            // 3.0.0.218-C161：掉落列表由「固定两列」改为「按名字实际像素宽流式横排」。
            // 旧做法每列都按最长名定宽（标准宽 105），短名字后面必然空一大片，窗体也被撑宽；
            // 现在用 DXLabel.GetSize 精确量宽度，从左往右依次排，放不下就换行，
            // 窗体宽度改为「属性行 / 抵抗图标行 / 最长物品名」三者取最大，右侧不再留空段。
            int[] nameWidths = new int[drops.Count];
            int maxNameWidth = 0;
            int statNeed = 0;

            Font dropFont = new Font("宋体", CEnvir.FontSize(9F));
            try
            {
                for (int i = 0; i < drops.Count; i++)
                {
                    int w = DXLabel.GetSize(drops[i].Item.ItemName, dropFont, 1).Width;
                    nameWidths[i] = w;
                    if (w > maxNameWidth) maxNameWidth = w;
                }

                if (ACLabel != null) statNeed = Math.Max(statNeed, ACLabel.Size.Width);
                if (MRLabel != null) statNeed = Math.Max(statNeed, MRLabel.Size.Width);
                if (DCLabel != null) statNeed = Math.Max(statNeed, DCLabel.Size.Width);
            }
            finally
            {
                dropFont.Dispose();
            }

            int panelWidth = Math.Max(176, 52 + statNeed + PadX);
            if (maxNameWidth + PadX * 2 > panelWidth) panelWidth = maxNameWidth + PadX * 2;

            int bodyTop = panel_height + RowHeight;

            DXLabel label = new DXLabel
            {
                Parent = ExpandPanel,
                Outline = false,
                AutoSize = false,
                Size = new Size(panelWidth - 4, 30),
                VerticalCenter = true,
                Location = new Point(2, panel_height),
                Text = "主要掉落物品"
            };

            int x = PadX;
            int rows = 1;
            int[] itemLeft = new int[drops.Count];
            int[] itemTop = new int[drops.Count];

            for (int i = 0; i < drops.Count; i++)
            {
                int w = nameWidths[i];

                if (x > PadX && x + ColGap + w > panelWidth - PadX)
                {
                    rows++;
                    x = PadX;
                }

                itemLeft[i] = x;
                itemTop[i] = bodyTop + (rows - 1) * RowHeight;
                x += w + ColGap;
            }

            for (int i = 0; i < drops.Count; i++)
            {
                var drop = drops[i];

                label = new DXLabel
                {
                    Parent = ExpandPanel,
                    AutoSize = false,
                    Outline = true,
                    ForeColour = drop.Item.Rarity == Rarity.Common ? Color.WhiteSmoke : (drop.Item.Rarity == Rarity.Superior ? Color.LightGreen : Color.Violet),
                    Location = new Point(itemLeft[i], itemTop[i]),
                    DrawFormat = TextFormatFlags.Left | TextFormatFlags.NoPadding,
                    Size = new Size(nameWidths[i] + 2, RowHeight),
                    Text = drop.Item.ItemName
                };

                DropsList.Add(label);
            }

            panel_height = bodyTop + rows * RowHeight + 10;
            ExpandPanel.Size = new Size(panelWidth, panel_height);
            Size = new Size(panelWidth + 10, ExpandPanel.Location.Y + ExpandPanel.Size.Height + 4);

            // 3.0.0.170-C94：名字框与血条底板拉到与掉落列表同宽，使上下宽度一致（原来固定 140/121，比列表窄一大截）
            ResizeHeader(panelWidth);
        }

        /// <summary>把顶部怪物名字框、血量条底板拉宽到与掉落列表同宽。</summary>
        private void ResizeHeader(int panelWidth)
        {
            int titleWidth = panelWidth - 41 - 4;
            if (titleWidth < 100) titleWidth = 100;

            if (NamePanel != null)
                NamePanel.Size = new Size(titleWidth + 4, 20);

            if (NameLabel != null)
                NameLabel.Size = new Size(titleWidth - 21, 18);

            if (HealthPanel != null)
                HealthPanel.Size = new Size(titleWidth, 16);

            if (HealthLabel != null)
                HealthLabel.Size = new Size(titleWidth, 18);

            // 3.0.0.173-C97：展开/收起掉落列表的小箭头跟着血条右沿走（原来固定在 x=167，
            // 血条拉宽后它压在血量数字上，末位数字被挡）。
            if (ExpandButton != null)
                ExpandButton.Location = new Point(panelWidth - 25, 34);
        }

        #region Methods
        private void PopulateLabel(Stat stat, DXLabel label, Stats stats)
        {
            label.Text = $"x{Math.Abs(stats[stat]):0}";

            if (stats[stat] == 0)
                label.ForeColour = Color.White;
            else if (stats[stat] > 0)
                label.ForeColour = Color.Lime;
            else if (stats[stat] < 0)
                label.ForeColour = Color.IndianRed;
        }
        
        public void RefreshHealth()
        {
            ClientObjectData data;
            HealthLabel.Text = !GameScene.Game.DataDictionary.TryGetValue(Monster.ObjectID, out data) ? string.Empty : $"{data.Health} / {data.MaxHealth}";
        }

        public void RefreshStats()
        {
            ClientObjectData data;
            if (!GameScene.Game.DataDictionary.TryGetValue(Monster.ObjectID, out data) || data.Stats == null)
            {
                HealthLabel.Text = string.Empty;

                ACLabel.Text = $"{Monster.MonsterInfo.Stats[Stat.MinAC]} - {Monster.MonsterInfo.Stats[Stat.MaxAC]}";
                MRLabel.Text = $"{Monster.MonsterInfo.Stats[Stat.MinMR]} - {Monster.MonsterInfo.Stats[Stat.MaxMR]}";
                DCLabel.Text = $"{Monster.MonsterInfo.Stats[Stat.MinDC]} - {Monster.MonsterInfo.Stats[Stat.MaxDC]}";

                PopulateLabel(Stat.FireResistance, FireResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.IceResistance, IceResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.LightningResistance, LightningResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.WindResistance, WindResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.HolyResistance, HolyResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.DarkResistance, DarkResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.PhantomResistance, PhantomResistLabel, Monster.MonsterInfo.Stats);
                PopulateLabel(Stat.PhysicalResistance, PhysicalResistLabel, Monster.MonsterInfo.Stats);



                switch (Monster.Stats.GetAffinityElement())
                {
                    case Element.None:
                        AttackIcon.Index = 1517;
                        AttackIcon.Hint = "物理";
                        break;
                    case Element.Fire:
                        AttackIcon.Index = 1510;
                        AttackIcon.Hint = "火";
                        break;
                    case Element.Ice:
                        AttackIcon.Index = 1511;
                        AttackIcon.Hint = "冰";
                        break;
                    case Element.Lightning:
                        AttackIcon.Index = 1512;
                        AttackIcon.Hint = "雷";
                        break;
                    case Element.Wind:
                        AttackIcon.Index = 1513;
                        AttackIcon.Hint = "风";
                        break;
                    case Element.Holy:
                        AttackIcon.Index = 1514;
                        AttackIcon.Hint = "神圣";
                        break;
                    case Element.Dark:
                        AttackIcon.Index = 1515;
                        AttackIcon.Hint = "暗黑";
                        break;
                    case Element.Phantom:
                        AttackIcon.Index = 1516;
                        AttackIcon.Hint = "幻影";
                        break;
                }
            }
            else
            {
                HealthLabel.Text = $"{data.Health} / {data.MaxHealth}";


                ACLabel.Text = $"{data.Stats[Stat.MinAC]}-{data.Stats[Stat.MaxAC]}";
                MRLabel.Text = $"{data.Stats[Stat.MinMR]}-{data.Stats[Stat.MaxMR]}";
                DCLabel.Text = $"{data.Stats[Stat.MinDC]}-{data.Stats[Stat.MaxDC]}";


                PopulateLabel(Stat.FireResistance, FireResistLabel, data.Stats);
                PopulateLabel(Stat.IceResistance, IceResistLabel, data.Stats);
                PopulateLabel(Stat.LightningResistance, LightningResistLabel, data.Stats);
                PopulateLabel(Stat.WindResistance, WindResistLabel, data.Stats);
                PopulateLabel(Stat.HolyResistance, HolyResistLabel, data.Stats);
                PopulateLabel(Stat.DarkResistance, DarkResistLabel, data.Stats);
                PopulateLabel(Stat.PhantomResistance, PhantomResistLabel, data.Stats);
                PopulateLabel(Stat.PhysicalResistance, PhysicalResistLabel, data.Stats);


                switch (data.Stats.GetAffinityElement())
                {
                    case Element.None:
                        AttackIcon.Index = 1517;
                        AttackIcon.Hint = "物理";
                        break;
                    case Element.Fire:
                        AttackIcon.Index = 1510;
                        AttackIcon.Hint = "火";
                        break;
                    case Element.Ice:
                        AttackIcon.Index = 1511;
                        AttackIcon.Hint = "冰";
                        break;
                    case Element.Lightning:
                        AttackIcon.Index = 1512;
                        AttackIcon.Hint = "雷";
                        break;
                    case Element.Wind:
                        AttackIcon.Index = 1513;
                        AttackIcon.Hint = "风";
                        break;
                    case Element.Holy:
                        AttackIcon.Index = 1514;
                        AttackIcon.Hint = "神圣";
                        break;
                    case Element.Dark:
                        AttackIcon.Index = 1515;
                        AttackIcon.Hint = "暗黑";
                        break;
                    case Element.Phantom:
                        AttackIcon.Index = 1516;
                        AttackIcon.Hint = "幻影";
                        break;
                }
            }

            UpdateDrops();
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _Monster = null;

                _Expanded = false;
                ExpandedChanged = null;

                foreach(var label in DropsList)
                    label.Dispose();

                DropsList.Clear();
                
                if (AttackIcon != null)
                {
                    if (!AttackIcon.IsDisposed)
                        AttackIcon.Dispose();

                    AttackIcon = null;
                }

                if (LevelLabel != null)
                {
                    if (!LevelLabel.IsDisposed)
                        LevelLabel.Dispose();

                    LevelLabel = null;
                }

                if (NameLabel != null)
                {
                    if (!NameLabel.IsDisposed)
                        NameLabel.Dispose();

                    NameLabel = null;
                }

                if (HealthLabel != null)
                {
                    if (!HealthLabel.IsDisposed)
                        HealthLabel.Dispose();

                    HealthLabel = null;
                }

                if (ACLabel != null)
                {
                    if (!ACLabel.IsDisposed)
                        ACLabel.Dispose();

                    ACLabel = null;
                }

                if (MRLabel != null)
                {
                    if (!MRLabel.IsDisposed)
                        MRLabel.Dispose();

                    MRLabel = null;
                }

                if (DCLabel != null)
                {
                    if (!DCLabel.IsDisposed)
                        DCLabel.Dispose();

                    DCLabel = null;
                }

                if (FireResistLabel != null)
                {
                    if (!FireResistLabel.IsDisposed)
                        FireResistLabel.Dispose();

                    FireResistLabel = null;
                }

                if (IceResistLabel != null)
                {
                    if (!IceResistLabel.IsDisposed)
                        IceResistLabel.Dispose();

                    IceResistLabel = null;
                }

                if (LightningResistLabel != null)
                {
                    if (!LightningResistLabel.IsDisposed)
                        LightningResistLabel.Dispose();

                    LightningResistLabel = null;
                }

                if (WindResistLabel != null)
                {
                    if (!WindResistLabel.IsDisposed)
                        WindResistLabel.Dispose();

                    WindResistLabel = null;
                }

                if (HolyResistLabel != null)
                {
                    if (!HolyResistLabel.IsDisposed)
                        HolyResistLabel.Dispose();

                    HolyResistLabel = null;
                }

                if (DarkResistLabel != null)
                {
                    if (!DarkResistLabel.IsDisposed)
                        DarkResistLabel.Dispose();

                    DarkResistLabel = null;
                }

                if (PhantomResistLabel != null)
                {
                    if (!PhantomResistLabel.IsDisposed)
                        PhantomResistLabel.Dispose();

                    PhantomResistLabel = null;
                }

                if (ExpandButton != null)
                {
                    if (!ExpandButton.IsDisposed)
                        ExpandButton.Dispose();

                    ExpandButton = null;
                }

            }
        }

        #endregion
    }
}
