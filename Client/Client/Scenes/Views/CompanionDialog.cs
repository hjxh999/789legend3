using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using C = Library.Network.ClientPackets;
using D3D = SlimDX.Direct3D9;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class CompanionDialog : DXWindow
    {
        #region Properties

        public DXItemCell[] EquipmentGrid;
        public DXItemGrid InventoryGrid;

        public MonsterObject CompanionDisplay;
        public Point CompanionDisplayPoint;

        public DXLabel WeightLabel, HungerLabel, NameLabel, LevelLabel, ExperienceLabel, Level3Label, Level5Label, Level7Label, Level10Label, Level11Label, Level13Label, Level15Label;
        public DXComboBox ModeComboBox;

        // 3.0.0.106-C14：伙伴面板左侧功能按钮
        public DXButton DiscardCompanionAllButton;
        // 3.0.0.106-C15：伙伴自动捡取档位三档按钮
        public DXButton PickGrade1Button, PickGrade2Button, PickGrade3Button;
        public DXButton PickNoPartButton;
        // 3.0.0.159-C83：伙伴背包一键转移到人物背包
        public DXButton TakeAllToBagButton;
        private static D3D.Texture _transferTex;
        private static D3D.Texture _transferTexOn;
        private bool _takeAllRunning;
        private DateTime _takeAllNextSend = DateTime.MinValue;
        private readonly HashSet<int> _takeAllTried = new HashSet<int>();
        private DateTime _takeAllStart = DateTime.MinValue;
        private readonly List<int> _discardSlots = new List<int>();
        private DateTime _discardAllTime = DateTime.MinValue;
        private DateTime _discardNextSend = DateTime.MinValue;

        public int BagWeight, MaxBagWeight, InventorySize;


        public override WindowType Type => WindowType.CompanionBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisiblity => true;

        #endregion

        public CompanionDialog()
        {
            TitleLabel.Text = "伙伴";
            SetClientSize(new Size(460, 341));

            // 3.0.0.106-C15：宠物图整体右移 40（60→100），把左侧 0~60 一整条让给功能按钮，
            // 原来 x+60 时宠物左边缘会压到按钮。装备格在 196、等级标签在 235，右移后都不冲突。
            CompanionDisplayPoint = new Point(ClientArea.X + 100, ClientArea.Y + 50);

            InventoryGrid = new DXItemGrid
            {
                GridSize = new Size(12, 4),
                Parent = this,
                GridType = GridType.CompanionInventory,
            };
            // 3.0.0.106-C16：背包格子整体左右居中
            InventoryGrid.Location = new Point(ClientArea.X + (ClientArea.Width - InventoryGrid.Size.Width) / 2, ClientArea.Y + 200);

            EquipmentGrid = new DXItemCell[Globals.CompanionEquipmentSize];
            DXItemCell cell;
            EquipmentGrid[(int)CompanionSlot.Bag] = cell = new DXItemCell
            {
                Location = new Point(ClientArea.X + 304, ClientArea.Y + 5),
                Parent = this,
                FixedBorder = true,
                Border = true,
                Slot = (int)CompanionSlot.Bag,
                GridType = GridType.CompanionEquipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 99);

            EquipmentGrid[(int)CompanionSlot.Head] = cell = new DXItemCell
            {
                Location = new Point(ClientArea.X + 344, ClientArea.Y + 5),
                Parent = this,
                FixedBorder = true,
                Border = true,
                Slot = (int)CompanionSlot.Head,
                GridType = GridType.CompanionEquipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 100);

            EquipmentGrid[(int)CompanionSlot.Back] = cell = new DXItemCell
            {
                Location = new Point(ClientArea.X + 384, ClientArea.Y + 5),
                Parent = this,
                FixedBorder = true,
                Border = true,
                Slot = (int)CompanionSlot.Back,
                GridType = GridType.CompanionEquipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 101);

            EquipmentGrid[(int)CompanionSlot.Food] = cell = new DXItemCell
            {
                Location = new Point(ClientArea.X + 424, ClientArea.Y + 5),
                Parent = this,
                FixedBorder = true,
                Border = true,
                Slot = (int)CompanionSlot.Food,
                GridType = GridType.CompanionEquipment,
            };
            cell.BeforeDraw += (o, e) => Draw((DXItemCell)o, 102);

            DXCheckBox PickUpCheckBox = new DXCheckBox
            {
                AutoSize = true,
                Parent = this,
                Text = "捡拾物品:",
                Visible = false
            };
            PickUpCheckBox.Location = new Point(ClientArea.Right - PickUpCheckBox.Size.Width +3, ClientArea.Y + 45);

            /*
            new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "Abilities",
                Location = new Point(ClientArea.X + 196, CompanionDisplayPoint.Y - 20),
                Size = new Size(156, 20),
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
            };
            */

            DXLabel label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 3",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y );

            Level3Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 3),
                Text = "无效的"
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 5",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 20);

            Level5Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 23),
                Text = "无效的"
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 7",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 40);

            Level7Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 43),
                Text = "无效的"
            };


            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 10",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 60);

            Level10Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 63),
                Text = "无效的"
            };


            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 11",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 80);

            Level11Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 83),
                Text = "无效的"
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 13",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 100);

            Level13Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 103),
                Text = "无效的"
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级 15",
            };
            label.Location = new Point(270 - label.Size.Width, CompanionDisplayPoint.Y + 120);

            Level15Label = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(305, CompanionDisplayPoint.Y + 123),
                Text = "无效"
            };

            NameLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(CompanionDisplayPoint.X + 25, CompanionDisplayPoint.Y + 43)
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "名称",
            };
            label.Location = new Point(CompanionDisplayPoint.X + 30 - label.Size.Width, CompanionDisplayPoint.Y + 40);

            LevelLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(CompanionDisplayPoint.X + 25, CompanionDisplayPoint.Y + 63)
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "等级",
            };
            label.Location = new Point(CompanionDisplayPoint.X + 30 - label.Size.Width, CompanionDisplayPoint.Y + 60);

            ExperienceLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(CompanionDisplayPoint.X + 25, CompanionDisplayPoint.Y + 83)
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "经验",
            };
            label.Location = new Point(CompanionDisplayPoint.X + 30 - label.Size.Width, CompanionDisplayPoint.Y + 80);

            HungerLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(CompanionDisplayPoint.X + 25, CompanionDisplayPoint.Y + 103)
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "饥饿",
            };
            label.Location = new Point(CompanionDisplayPoint.X + 30 - label.Size.Width, CompanionDisplayPoint.Y + 100);

            WeightLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                IsControl = false,
                Location = new Point(CompanionDisplayPoint.X + 25, CompanionDisplayPoint.Y + 123)
            };

            label = new DXLabel
            {
                Parent = this,
                Outline = true,
                Font = new Font("宋体", CEnvir.FontSize(10F), FontStyle.Bold),
                ForeColour = Color.FromArgb(198, 166, 99),
                OutlineColour = Color.Black,
                IsControl = false,
                Text = "负重",
            };
            label.Location = new Point(CompanionDisplayPoint.X + 30 - label.Size.Width, CompanionDisplayPoint.Y + 120);

            // 3.0.0.106-C15：左侧空白竖条（宠物图右移到 x+100 后，x 0~60 整条空出来）放功能按钮
            DiscardCompanionAllButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 362,
                Parent = this,
                Hint = "丢弃伙伴背包所有物品（锁定物品不丢）",
                Location = new Point(ClientArea.X + 6, ClientArea.Y + 52)
            };
            DiscardCompanionAllButton.MouseClick += (o, e) => DiscardCompanionAllItems();

            // 3.0.0.159-C83：一键转移（紧贴“丢弃”按钮正上方，同尺寸 36x34，内部为一左一右双箭头）
            TakeAllToBagButton = new CompanionIconButton
            {
                Parent = this,
                Size = new Size(36, 34),
                Hint = "一键转移：伙伴背包全部物品转入人物背包（同类自动堆叠，装不下即停）",
            };
            TakeAllToBagButton.Location = new Point(ClientArea.X + 6,
                DiscardCompanionAllButton.Location.Y - TakeAllToBagButton.Size.Height - 4);
            TakeAllToBagButton.MouseClick += (o, e) => TakeAllToInventory();

            PickGrade1Button = CreatePickGradeButton("只捡极品", 92, BigPatchDialog.PickBitJipin);
            PickGrade2Button = CreatePickGradeButton("高级物品", 112, BigPatchDialog.PickBitSuperior);
            PickGrade3Button = CreatePickGradeButton("稀世物品", 132, BigPatchDialog.PickBitElite);

            // 3.0.0.106-C20：不捡碎片（独立开关，紧跟档位按钮下方）
            PickNoPartButton = new DXButton
            {
                Parent = this,
                ButtonType = ButtonType.SmallButton,
                Size = new Size(56, 18),
                Location = new Point(ClientArea.X + 2, ClientArea.Y + 152),
                Hint = "伙伴不捡装备碎片（再点一次恢复）",
            };
            PickNoPartButton.Label.Text = "不捡碎片";
            PickNoPartButton.MouseClick += (o, e) => TogglePickNoPart();

            RefreshPickGradeButtons();
        }

        private DXButton CreatePickGradeButton(string text, int top, int grade)
        {
            DXButton button = new DXButton
            {
                Parent = this,
                ButtonType = ButtonType.SmallButton,
                Size = new Size(56, 18),
                Location = new Point(ClientArea.X + 2, ClientArea.Y + top),
                Hint = text + "（再点一次取消）",
            };
            button.Label.Text = text;
            button.MouseClick += (o, e) => TogglePickFlag(grade);
            return button;
        }

        /// <summary>C165：伙伴捡取三个选项互不干涉，点一下加上/清掉对应位；全为 0 即按物品过滤列表捡取。</summary>
        public void TogglePickFlag(int bit)
        {
            int current = BigPatchDialog.伙伴捡取档位;
            // -1 表示跟随人物档位，这时按人物当前设置起算
            if (current < 0) current = BigPatchDialog.人物捡取档位;

            int next = ((current & bit) != 0) ? (current & ~bit) : (current | bit);

            BigPatchDialog.SaveCompanionPickGrade(next);

            CEnvir.Enqueue(new C.CompanionPickGrade { Grade = next, NoPart = BigPatchDialog.伙伴不捡碎片 });

            RefreshPickGradeButtons();

            string what = next == 0
                ? "伙伴捡取已全部取消（恢复按物品过滤列表捡取）"
                : "伙伴捡取：" + DescribePickFlags(next);
            GameScene.Game?.ReceiveChat(what, MessageType.System);
        }

        private static string DescribePickFlags(int flags)
        {
            if (flags <= 0) return "无";
            string s = "";
            if ((flags & BigPatchDialog.PickBitJipin) != 0) s += "极品 ";
            if ((flags & BigPatchDialog.PickBitSuperior) != 0) s += "高级物品 ";
            if ((flags & BigPatchDialog.PickBitElite) != 0) s += "稀世物品 ";
            return s.Trim();
        }

        public void RefreshPickGradeButtons()
        {
            int grade = BigPatchDialog.伙伴捡取档位;
            bool inherit = grade < 0;
            if (inherit) grade = BigPatchDialog.人物捡取档位;

            // 选中态用金色文字表示，未选为灰白
            SetButtonActive(PickGrade1Button, (grade & BigPatchDialog.PickBitJipin) != 0);
            SetButtonActive(PickGrade2Button, (grade & BigPatchDialog.PickBitSuperior) != 0);
            SetButtonActive(PickGrade3Button, (grade & BigPatchDialog.PickBitElite) != 0);
            SetButtonActive(PickNoPartButton, BigPatchDialog.伙伴不捡碎片);
        }

        /// <summary>3.0.0.106-C20：切换「不捡碎片」，立即下发给服务端并落盘。</summary>
        public void TogglePickNoPart()
        {
            bool next = !BigPatchDialog.伙伴不捡碎片;

            BigPatchDialog.SaveCompanionNoPart(next);

            CEnvir.Enqueue(new C.CompanionPickGrade { Grade = BigPatchDialog.伙伴捡取档位, NoPart = next });

            RefreshPickGradeButtons();

            GameScene.Game?.ReceiveChat(next ? "伙伴不再捡取装备碎片" : "伙伴恢复捡取装备碎片", MessageType.System);
        }

        private static void SetButtonActive(DXButton button, bool active)
        {
            if (button == null) return;
            button.Label.ForeColour = active ? Color.FromArgb(255, 216, 112) : Color.FromArgb(220, 220, 220);
        }

        #region Methods
        public void CompanionChanged()
        {
            if (GameScene.Game.Companion == null)
            {
                Visible = false;
                return;
            }

            if (GameScene.Game.Companion.InventoryArray != null)
                InventoryGrid.ItemGrid = GameScene.Game.Companion.InventoryArray;

            if (GameScene.Game.Companion.EquipmentArray != null)
            {
                foreach (DXItemCell cell in EquipmentGrid)
                    cell.ItemGrid = GameScene.Game.Companion.EquipmentArray;
            }

            CompanionDisplay = new MonsterObject(GameScene.Game.Companion.CompanionInfo);
            NameLabel.Text = GameScene.Game.Companion.Name;

            Refresh();

        }

        public void Draw(DXItemCell cell, int index)
        {
            if (InterfaceLibrary == null) return;

            if (cell.Item != null) return;

            Size s = InterfaceLibrary.GetSize(index);
            int x = (cell.Size.Width - s.Width) / 2 + cell.DisplayArea.X;
            int y = (cell.Size.Height - s.Height) / 2 + cell.DisplayArea.Y;

            InterfaceLibrary.Draw(index, x, y, Color.White, false, 0.2F, ImageType.Image);
        }

        public override void Process()
        {
            base.Process();

            EnsureCompanionGridBound();
            DiscardCompanionAllProcess();
            TakeAllToInventoryProcess();

            CompanionDisplay?.Process();
        }

        // 3.0.0.160-C84：伙伴窗口是随 GameScene 一起重建的，而 CompanionChanged() 只在服务端推数据时调用。
        // 重建后若服务端不再推（Companion 对象没变），InventoryGrid.ItemGrid 会一直是 null：
        // 格子读不到物品（显示全空），一旦有物品移动 set_Item 就 NullReferenceException，
        // 异常从 ProcessPacket 抛出后整条连接/界面停摆 —— 玩家看到的就是“伙伴界面失效”。
        private void EnsureCompanionGridBound()
        {
            if (InventoryGrid == null || InventoryGrid.ItemGrid != null) return;
            if (GameScene.Game == null || GameScene.Game.Companion == null) return;

            CompanionChanged();
        }

        /// <summary>3.0.0.106-C15：每次打开面板都把本地档位同步给服务端（服务端档位只在本次会话内有效）。</summary>
        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);

            if (!nValue) return;
            if (GameScene.Game == null || GameScene.Game.User == null) return;

            CEnvir.Enqueue(new C.CompanionPickGrade { Grade = BigPatchDialog.伙伴捡取档位, NoPart = BigPatchDialog.伙伴不捡碎片 });

            // 每次打开面板按最新容量重算格子可用性，避免停留在上一次 Enabled=false 的状态
            Refresh();
            RefreshPickGradeButtons();
        }

        // 3.0.0.106-C14：丢弃伙伴背包所有物品（锁定/结婚/不可丢弃的跳过）
        // 服务端 PlayerObject.ItemDrop 已支持 GridType.CompanionInventory，并会二次校验 Locked，
        // 所以这里只做客户端侧筛选与分批，不需要改服务端。
        public void DiscardCompanionAllItems()
        {
            if (_discardAllTime > CEnvir.Now) return;

            GameScene scene = GameScene.Game;
            if (scene == null || scene.Observer || scene.Companion == null) return;

            if (scene.User == null || scene.User.Dead)
            {
                scene.ReceiveChat("死亡状态无法丢弃物品", MessageType.System);
                return;
            }

            ClientUserItem[] bag = scene.Companion.InventoryArray;
            if (bag == null) return;

            _discardSlots.Clear();

            for (int i = 0; i < bag.Length; i++)
            {
                ClientUserItem item = bag[i];

                if (item == null) continue;
                if ((item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked) continue;
                if ((item.Flags & UserItemFlags.Marriage) == UserItemFlags.Marriage) continue;
                if (!item.Info.CanDrop) continue;

                _discardSlots.Add(i);
            }

            if (_discardSlots.Count == 0)
            {
                scene.ReceiveChat("伙伴背包没有可丢弃的物品（锁定物品不会被丢弃）", MessageType.System);
                return;
            }

            _discardAllTime = CEnvir.Now.AddSeconds(2);
            _discardNextSend = DateTime.MinValue;
        }

        // 分批发送：服务端单连接积压超过 Config.MaxPacket（50）会直接断线并封 IP，
        // 每 120 毫秒最多发 5 个，40 格伙伴背包约 1 秒发完。
        public void DiscardCompanionAllProcess()
        {
            if (DiscardCompanionAllButton != null)
            {
                if (_discardSlots.Count > 0 || _discardAllTime > CEnvir.Now)
                {
                    if (DiscardCompanionAllButton.Index != 363)
                    {
                        DiscardCompanionAllButton.Index = 363;
                        DiscardCompanionAllButton.Hint = "正在丢弃伙伴背包…";
                    }
                }
                else if (DiscardCompanionAllButton.Index != 362)
                {
                    DiscardCompanionAllButton.Index = 362;
                    DiscardCompanionAllButton.Hint = "丢弃伙伴背包所有物品（锁定物品不丢）";
                }
            }

            if (_discardSlots.Count == 0) return;
            if (_discardNextSend > CEnvir.Now) return;

            GameScene scene = GameScene.Game;
            if (scene == null || scene.Companion == null || scene.User == null || scene.User.Dead)
            {
                _discardSlots.Clear();
                return;
            }

            ClientUserItem[] bag = scene.Companion.InventoryArray;
            if (bag == null)
            {
                _discardSlots.Clear();
                return;
            }

            _discardNextSend = CEnvir.Now.AddMilliseconds(120);

            for (int sent = 0; sent < 5 && _discardSlots.Count > 0; sent++)
            {
                int slot = _discardSlots[0];
                _discardSlots.RemoveAt(0);

                if (slot < 0 || slot >= bag.Length) continue;

                ClientUserItem item = bag[slot];
                if (item == null) continue;
                if ((item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked) continue;
                if (!item.Info.CanDrop) continue;

                BigPatchDialog.MarkSelfDrop(item.Index);

                CEnvir.Enqueue(new C.ItemDrop
                {
                    Link = new CellLinkInfo { GridType = GridType.CompanionInventory, Slot = slot, Count = item.Count }
                });
            }
        }

        // 3.0.0.159-C83：一键把伙伴背包物品按格序转入人物背包。
        // 走现有 C.ItemMove（FromGrid=CompanionInventory → ToGrid=Inventory），服务端 ItemMove 已支持该组合，
        // 同类可合并时置 MergeItem=true 实现自动堆叠，因此不需要改 Library/协议。
        // 节奏与“丢弃全部”一致：每 120ms 最多 5 包，避免触发 MaxPacket(50) 积压断线。
        public void TakeAllToInventory()
        {
            GameScene scene = GameScene.Game;
            if (scene == null || scene.Observer || scene.Companion == null || scene.User == null) return;
            if (_takeAllRunning) return;

            // 面板刚重建时数据绑定可能还没建立，先补上，避免“读全空”或 set_Item 抛空引用。
            EnsureCompanionGridBound();

            if (scene.User.Dead)
            {
                scene.ReceiveChat("死亡状态无法转移物品", MessageType.System);
                return;
            }

            bool any = false;
            if (InventoryGrid != null && InventoryGrid.Grid != null)
            {
                for (int i = 0; i < InventoryGrid.Grid.Length; i++)
                {
                    if (InventoryGrid.Grid[i] != null && InventoryGrid.Grid[i].Item != null) { any = true; break; }
                }
            }

            if (!any)
            {
                scene.ReceiveChat("伙伴背包是空的", MessageType.System);
                return;
            }

            _takeAllTried.Clear();
            _takeAllRunning = true;
            _takeAllStart = DateTime.Now;
            _takeAllNextSend = DateTime.MinValue;
            SetTransferButtonActive(true);
        }

        public void TakeAllToInventoryProcess()
        {
            if (!_takeAllRunning) return;

            GameScene scene = GameScene.Game;
            if (scene == null || scene.Companion == null || scene.User == null || scene.User.Dead
                || InventoryGrid == null || InventoryGrid.Grid == null
                || scene.InventoryBox == null || scene.InventoryBox.Grid == null)
            {
                FinishTakeAll(null);
                return;
            }

            if (_takeAllNextSend > CEnvir.Now) return;
            _takeAllNextSend = CEnvir.Now.AddMilliseconds(120);

            int sent = 0;
            int pending = 0;
            int left = 0;
            bool blocked = false;

            DXItemCell[] compGrid = InventoryGrid.Grid;
            for (int i = 0; i < compGrid.Length; i++)
            {
                DXItemCell cell = compGrid[i];
                if (cell == null || cell.Item == null) continue;
                left++;

                // 已在途（本地锁定）或本回已尝试过，跳过，等下一轮或收尾
                if (cell.Locked) { pending++; continue; }
                if (_takeAllTried.Contains(i)) continue;

                if (sent >= 5) { pending++; continue; }

                _takeAllTried.Add(i);

                if (cell.MoveItem(scene.InventoryBox.Grid, true))
                {
                    sent++;
                    pending++;
                }
                else
                {
                    // 人物背包既无空格也无同类可堆叠 → 空间不足，剩下的不转
                    blocked = true;
                }
            }

            if (pending > 0)
            {
                // 有格子一直 Locked（服务端没回包/回包丢了）不能无限等，超时收尾并给出提示
                if (_takeAllStart != DateTime.MinValue && (DateTime.Now - _takeAllStart).TotalSeconds > 12)
                    FinishTakeAll($"有 {left} 件物品未能转移（人物背包已满或物品被锁定）");

                return;
            }

            if (left == 0)
                FinishTakeAll("伙伴背包物品已全部转移");
            else if (blocked)
                FinishTakeAll($"人物背包空间不足，剩余 {left} 件物品未转移");
            else
                FinishTakeAll($"有 {left} 件物品未能转移（可能被锁定或不可移动）");
        }

        private void FinishTakeAll(string message)
        {
            _takeAllRunning = false;
            _takeAllTried.Clear();
            SetTransferButtonActive(false);

            if (message != null && GameScene.Game != null)
                GameScene.Game.ReceiveChat(message, MessageType.System);
        }

        private void SetTransferButtonActive(bool active)
        {
            CompanionIconButton button = TakeAllToBagButton as CompanionIconButton;
            if (button != null) button.UseActive = active;
        }

        // 3.0.0.159-C83：按钮图（36x34）走嵌入资源，运行时转 Texture，风格与 GameInter[362] 一致。
        private static D3D.Texture GetTransferTexture(bool active)
        {
            if (active)
            {
                if (_transferTexOn != null && !_transferTexOn.Disposed) return _transferTexOn;

                if (_transferTexOn == null || _transferTexOn.Disposed)
                    _transferTexOn = CreateTextureFromPng(ReadEmbeddedResource("Client.UI.btn_transfer_on.png"));

                return _transferTexOn;
            }

            if (_transferTex != null && !_transferTex.Disposed) return _transferTex;

            if (_transferTex == null || _transferTex.Disposed)
                _transferTex = CreateTextureFromPng(ReadEmbeddedResource("Client.UI.btn_transfer.png"));

            return _transferTex;
        }

        private static byte[] ReadEmbeddedResource(string name)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();

                using (Stream stream = asm.GetManifestResourceStream(name))
                {
                    if (stream == null) return null;

                    byte[] buffer = new byte[stream.Length];
                    int offset = 0;

                    while (offset < buffer.Length)
                    {
                        int read = stream.Read(buffer, offset, buffer.Length - offset);
                        if (read <= 0) break;
                        offset += read;
                    }

                    return buffer;
                }
            }
            catch
            {
                return null;
            }
        }

        private static unsafe D3D.Texture CreateTextureFromPng(byte[] png)
        {
            if (png == null || png.Length == 0) return null;
            if (DXManager.Device == null) return null;

            try
            {
                using (MemoryStream stream = new MemoryStream(png))
                using (Bitmap source = new Bitmap(stream))
                {
                    int width = source.Width;
                    int height = source.Height;

                    using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics graphics = Graphics.FromImage(bitmap))
                            graphics.DrawImage(source, new Rectangle(0, 0, width, height));

                        D3D.Texture texture = new D3D.Texture(DXManager.Device, width, height, 1,
                            D3D.Usage.None, D3D.Format.A8R8G8B8, D3D.Pool.Managed);

                        SlimDX.DataRectangle rect = texture.LockRectangle(0, D3D.LockFlags.Discard);
                        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

                        byte* dst = (byte*)rect.Data.DataPointer;
                        byte* src = (byte*)data.Scan0;

                        for (int y = 0; y < height; y++)
                            Buffer.MemoryCopy(src + y * data.Stride, dst + y * rect.Pitch, rect.Pitch, width * 4);

                        bitmap.UnlockBits(data);
                        texture.UnlockRectangle(0);
                        rect.Data.Dispose();

                        return texture;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        // 只用自带 PNG 绘制的图标按钮：不走 DXButton 的库图/ScratchSurface 分支
        private sealed class CompanionIconButton : DXButton
        {
            public bool UseActive;

            protected override void DrawMirTexture()
            {
                D3D.Texture texture = GetTransferTexture(UseActive);
                if (texture == null)
                {
                    // 纹理还没准备好（设备刚建/资源缺失）时退回库图，避免按钮整块画不出来
                    base.DrawMirTexture();
                    return;
                }

                DXManager.SetOpacity(Opacity);
                PresentTexture(texture, Parent, DisplayArea, ForeColour, this);
                DXManager.SetOpacity(1F);
            }
        }

        protected override void OnAfterDraw()
        {
            base.OnAfterDraw();


            if (CompanionDisplay == null) return;

            int x = DisplayArea.X + CompanionDisplayPoint.X;
            int y = DisplayArea.Y + CompanionDisplayPoint.Y;

            if (CompanionDisplay.Image == MonsterImage.Companion_Donkey)
            {
                x += 10;
                y -= 5;
            }


            CompanionDisplay.DrawShadow(x, y);
            CompanionDisplay.DrawBody(x, y);
        }

        public void Refresh()
        {
            // 3.0.0.59：没打开过宠物寄存箱时 Game.Companion 是 null，而服务端照样会推
            // CompanionWeightUpdate / CompanionUpdate / CompanionSkillUpdate。原来这里直接取
            // Game.Companion.Level 就抛 NullReferenceException，BaseConnection.ProcessPacket
            // 又把异常重新 throw 出去，整条连接被断言 —— 玩家看到的就是“卡一下然后掉线”。
            if (GameScene.Game.Companion == null) return;

            LevelLabel.Text = GameScene.Game.Companion.Level.ToString();

            // 3.0.0.160-C84：等级表缺行时不能抛异常，否则 Refresh 中断、名称/经验/饥饿/负重全部空白，
            // 整个伙伴面板看起来像“失效”。改为 FirstOrDefault + 兜底。
            CompanionLevelInfo info = Globals.CompanionLevelInfoList.Binding.FirstOrDefault(x => x.Level == GameScene.Game.Companion.Level);

            // 3.0.0.106-C18：容量由服务端下发（等级基础 + Bag 槽皮包加成，满级+华丽的皮包=48）。
            // 服务端 CompanionWeightUpdate 未到时按等级表兜底，避免全格被 Enabled=false 锁死点不动。
            if (info != null)
            {
                if (InventorySize <= 0) InventorySize = info.InventorySpace;
                if (MaxBagWeight <= 0) MaxBagWeight = info.InventoryWeight;
            }

            // 等级表查不到时也要保证至少一格可用，否则全部格子 Enabled=false，整个背包点不动。
            if (InventorySize <= 0) InventorySize = 12;
            if (MaxBagWeight <= 0) MaxBagWeight = 1000;

            ExperienceLabel.Text = info != null && info.MaxExperience > 0
                ? $"{GameScene.Game.Companion.Experience / (decimal)info.MaxExperience:p2}"
                : "100%";

            HungerLabel.Text = info != null
                ? $"{GameScene.Game.Companion.Hunger} / {info.MaxHunger}"
                : GameScene.Game.Companion.Hunger.ToString();

            WeightLabel.Text = $"{BagWeight} / {MaxBagWeight}";

            WeightLabel.ForeColour = BagWeight >= MaxBagWeight ? Color.Red : Color.White;

            Level3Label.Text = GameScene.Game.Companion.Level3 == null ? "无效" : GameScene.Game.Companion.Level3.GetDisplay(GameScene.Game.Companion.Level3.Values.Keys.First());

            Level5Label.Text = GameScene.Game.Companion.Level5 == null ? "无效" : GameScene.Game.Companion.Level5.GetDisplay(GameScene.Game.Companion.Level5.Values.Keys.First());
            
            Level7Label.Text = GameScene.Game.Companion.Level7 == null ? "无效" : GameScene.Game.Companion.Level7.GetDisplay(GameScene.Game.Companion.Level7.Values.Keys.First());

            Level10Label.Text = GameScene.Game.Companion.Level10 == null ? "无效" : GameScene.Game.Companion.Level10.GetDisplay(GameScene.Game.Companion.Level10.Values.Keys.First());

            Level11Label.Text = GameScene.Game.Companion.Level11 == null ? "无效" : GameScene.Game.Companion.Level11.GetDisplay(GameScene.Game.Companion.Level11.Values.Keys.First());

            Level13Label.Text = GameScene.Game.Companion.Level13 == null ? "无效" : GameScene.Game.Companion.Level13.GetDisplay(GameScene.Game.Companion.Level13.Values.Keys.First());

            Level15Label.Text = GameScene.Game.Companion.Level15 == null ? "无效" : GameScene.Game.Companion.Level15.GetDisplay(GameScene.Game.Companion.Level15.Values.Keys.First());

            // 3.0.0.106-C18：按服务端下发的真实容量开放格子（满级 12 + 华丽皮包 36 = 48 全开）
            for (int i = 0; i < InventoryGrid.Grid.Length; i++)
                InventoryGrid.Grid[i].Enabled = i < InventorySize;
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                CompanionDisplay = null;
                CompanionDisplayPoint = Point.Empty;
                
                if (EquipmentGrid != null)
                {
                    for (int i = 0; i < EquipmentGrid.Length; i++)
                    {
                        if (EquipmentGrid[i] != null)
                        {
                            if (!EquipmentGrid[i].IsDisposed)
                                EquipmentGrid[i].Dispose();

                            EquipmentGrid[i] = null;
                        }
                    }

                    EquipmentGrid = null;
                }

                if (InventoryGrid != null)
                {
                    if (!InventoryGrid.IsDisposed)
                        InventoryGrid.Dispose();

                    InventoryGrid = null;
                }

                if (WeightLabel != null)
                {
                    if (!WeightLabel.IsDisposed)
                        WeightLabel.Dispose();

                    WeightLabel = null;
                }

                if (HungerLabel != null)
                {
                    if (!HungerLabel.IsDisposed)
                        HungerLabel.Dispose();

                    HungerLabel = null;
                }

                if (NameLabel != null)
                {
                    if (!NameLabel.IsDisposed)
                        NameLabel.Dispose();

                    NameLabel = null;
                }

                if (LevelLabel != null)
                {
                    if (!LevelLabel.IsDisposed)
                        LevelLabel.Dispose();

                    LevelLabel = null;
                }

                if (ExperienceLabel != null)
                {
                    if (!ExperienceLabel.IsDisposed)
                        ExperienceLabel.Dispose();

                    ExperienceLabel = null;
                }

                if (Level3Label != null)
                {
                    if (!Level3Label.IsDisposed)
                        Level3Label.Dispose();

                    Level3Label = null;
                }

                if (Level5Label != null)
                {
                    if (!Level5Label.IsDisposed)
                        Level5Label.Dispose();

                    Level5Label = null;
                }

                if (Level7Label != null)
                {
                    if (!Level7Label.IsDisposed)
                        Level7Label.Dispose();

                    Level7Label = null;
                }

                if (Level10Label != null)
                {
                    if (!Level10Label.IsDisposed)
                        Level10Label.Dispose();

                    Level10Label = null;
                }

                if (ModeComboBox != null)
                {
                    if (!ModeComboBox.IsDisposed)
                        ModeComboBox.Dispose();

                    ModeComboBox = null;
                }

                if (DiscardCompanionAllButton != null)
                {
                    if (!DiscardCompanionAllButton.IsDisposed)
                        DiscardCompanionAllButton.Dispose();

                    DiscardCompanionAllButton = null;
                }

                if (TakeAllToBagButton != null)
                {
                    if (!TakeAllToBagButton.IsDisposed)
                        TakeAllToBagButton.Dispose();

                    TakeAllToBagButton = null;
                }

                _takeAllRunning = false;
                _takeAllTried.Clear();

                if (PickGrade1Button != null)
                {
                    if (!PickGrade1Button.IsDisposed) PickGrade1Button.Dispose();
                    PickGrade1Button = null;
                }

                if (PickGrade2Button != null)
                {
                    if (!PickGrade2Button.IsDisposed) PickGrade2Button.Dispose();
                    PickGrade2Button = null;
                }

                if (PickGrade3Button != null)
                {
                    if (!PickGrade3Button.IsDisposed) PickGrade3Button.Dispose();
                    PickGrade3Button = null;
                }

                if (PickNoPartButton != null)
                {
                    if (!PickNoPartButton.IsDisposed) PickNoPartButton.Dispose();
                    PickNoPartButton = null;
                }

                _discardSlots.Clear();

                BagWeight = 0;
                MaxBagWeight = 0;
                InventorySize = 0;
            }

        }

        #endregion
    }
}
