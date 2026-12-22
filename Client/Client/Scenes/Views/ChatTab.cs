using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using Library.SystemModels;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    public sealed class ChatTab : DXTab
    {
        #region Properties
        public static List<ChatTab> Tabs { get; set; } = new List<ChatTab>();


        public DXImageControl AlertIcon;

        public ChatOptionsPanel Panel;
        public DXControl TextPanel;

        public DXVScrollBar ScrollBar;

        public List<DXControl> History = new List<DXControl>();

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            // DrawTexture = true;
            if (ScrollBar == null || TextPanel == null) return;

            TextPanel.Location = new Point(ResizeBuffer, ResizeBuffer);
            TextPanel.Size = new Size(Size.Width - ScrollBar.Size.Width - 1 - ResizeBuffer*2, Size.Height - ResizeBuffer*2);

            ScrollBar.VisibleSize = TextPanel.Size.Height;
            ScrollBar.Location = new Point(Size.Width - ScrollBar.Size.Width - ResizeBuffer, ResizeBuffer);
            ScrollBar.Size = new Size(14, Size.Height - ResizeBuffer*2 - 15);  // 缩短滚动条高度 15px

            if (!IsResizing)
                ResizeChat();
            
        }
        public override void OnIsResizingChanged(bool oValue, bool nValue)
        {
            ResizeChat();


            base.OnIsResizingChanged(oValue, nValue);
        }
        public override void OnSelectedChanged(bool oValue, bool nValue)
        {
            base.OnSelectedChanged(oValue, nValue);

            if (Panel == null || CurrentTabControl == null || CurrentTabControl.SelectedTab != this) return;

            float opacity = Panel.TransparentCheckBox?.Checked ?? false ? 0.2F : 1F;

            foreach (DXButton button in CurrentTabControl.TabButtons)
                button.Opacity = opacity;
        }
        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);

            if (IsVisible && AlertIcon != null)
                AlertIcon.Visible = false;
        }

        #endregion

        public ChatTab()
        {
            Opacity = 0.5F;
            DrawOtherBorder = true;
            AllowResize = false;


            ScrollBar = new DXVScrollBar
            {
                Parent = this,
                Size = new Size(14, Size.Height),
                VisibleSize = Size.Height,
            };
            ScrollBar.Location = new Point(Size.Width - ScrollBar.Size.Width - ResizeBuffer , 0);
            ScrollBar.ValueChanged += (o, e) => UpdateItems();


            TextPanel = new DXControl
            {
                Parent = this,
                PassThrough = true,
                Location = new Point(ResizeBuffer, ResizeBuffer),
                Size = new Size(Size.Width - ScrollBar.Size.Width - 1 - ResizeBuffer * 2, Size.Height - ResizeBuffer * 2),
            };

            AlertIcon = new DXImageControl
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 240,
                Parent = TabButton,
                IsControl = false,
                Location = new Point(2, 2),
                Visible = false,
            };

            MouseWheel += ScrollBar.DoMouseWheel;
            Tabs.Add(this);
        }

        #region Methods

        public void ResizeChat()
        {
            if (!IsResizing)
            {
                foreach (DXControl label in History)
                {
                    DXLabel textLabel = label as DXLabel;
                    if (textLabel == null) continue;      // 装备链接行自带尺寸，不重排
                    if (textLabel.Size.Width == TextPanel.Size.Width) continue;

                    Size size = DXLabel.GetHeight(textLabel, TextPanel.Size.Width);
                    textLabel.Size = new Size(size.Width, size.Height + 1);

                    //label.Size = new Size(TextPanel.Size.Width, DXLabel.GetHeight(label, TextPanel.Size.Width).Height);
                }

                UpdateItems();
                UpdateScrollBar();
            }
        }
        public void UpdateItems()
        {
            int y = -ScrollBar.Value;

            foreach (DXControl control in History)
            {
                control.Location = new Point(0, y);
                y += control.Size.Height + 2;
            }

        }

        public void UpdateScrollBar()
        {
            ScrollBar.VisibleSize = TextPanel.Size.Height;

            int height = 0;

            foreach (DXControl control in History)
                height += control.Size.Height + 2;

            ScrollBar.MaxValue = height;
        }

        public void ReceiveChat(string message, MessageType type)
        {
            if (Panel == null) return;

            switch (type)
            {
                case MessageType.Normal:
                    if (!Panel.LocalCheckBox.Checked) return;
                    break;
                case MessageType.Shout:
                    if (!Panel.ShoutCheckBox.Checked) return;
                    break;
                case MessageType.Global:
                    if (!Panel.GlobalCheckBox.Checked) return;
                    break;
                case MessageType.Group:
                    if (!Panel.GroupCheckBox.Checked) return;
                    break;
                case MessageType.Hint:
                    if (!Panel.HintCheckBox.Checked) return;
                    break;
                case MessageType.System:
                    if (!Panel.SystemCheckBox.Checked) return;
                    break;
                case MessageType.WhisperIn:
                case MessageType.WhisperOut:
                    if (!Panel.WhisperCheckBox.Checked) return;
                    break;
                case MessageType.Combat:
                    if (!Panel.GainsCheckBox.Checked) return;
                    break;
                case MessageType.ObserverChat:
                    if (!Panel.ObserverCheckBox.Checked) return;
                    break;
                case MessageType.Guild:
                    if (!Panel.GuildCheckBox.Checked) return;
                    break;
                case MessageType.Announcement:
                    if (!Panel.AnnouncementCheckBox.Checked) return;
                    break;
            }


            DXControl entry = null;
            Match linkMatch = Regex.Match(message ?? string.Empty, "\\[#i:[^\\]]+\\]");
            if (linkMatch.Success)
            {
                ClientUserItem linkItem = ChatItemLink.TryDecode(linkMatch.Value);
                if (linkItem != null)
                {
                    // 聊天栏是自绘的：前缀 + 稀有度着色的「[装备名]」+ 后缀，鼠标指向装备名弹出完整属性面板
                    entry = new ChatLinkLine(message.Substring(0, linkMatch.Index), "[" + (linkItem.Info?.ItemName ?? "装备") + "]",
                                             linkItem, message.Substring(linkMatch.Index + linkMatch.Length),
                                             ChatItemLink.NameColour(linkItem))
                    {
                        Parent = TextPanel,
                        Tag = type,
                    };
                }
            }

            if (entry == null)
            {
                DXLabel label = new DXLabel
                {
                    AutoSize = false,
                    Text = message,
                    Outline = false,
                    DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.WordEllipsis,
                    Parent = TextPanel,
                    VerticalCenter = true,
                };
                entry = label;
            }

            entry.MouseWheel += ScrollBar.DoMouseWheel;
            entry.Tag = type;

            switch (type)
            {
                case MessageType.Normal:
                case MessageType.Shout:
                case MessageType.Global:
                case MessageType.WhisperIn:
                case MessageType.WhisperOut:
                case MessageType.Group:
                case MessageType.ObserverChat:
                case MessageType.Guild:
                    entry.MouseUp += (o, e) =>
                    {
                        string text = entry is DXLabel ? ((DXLabel)entry).Text : ((ChatLinkLine)entry).RawText;
                        string[] parts = text.Split(':', ' ');
                        if (parts.Length == 0 || string.IsNullOrEmpty(parts[0])) return;

                        GameScene.Game.ChatTextBox.StartPM(parts[0]);
                    };
                    break;
            }

            DXLabel plainLabel = entry as DXLabel;
            if (plainLabel != null)
            {
                UpdateColours(plainLabel);

                Size size = DXLabel.GetHeight(plainLabel, TextPanel.Size.Width);
                plainLabel.Size = new Size(size.Width, size.Height + 4);
            }
            else
            {
                UpdateColours(entry);
            }

            History.Add(entry);

            while (History.Count > 250)
            {
                DXControl oldLabel = History[0];
                History.Remove(oldLabel);
                oldLabel.Dispose();
            }

            AlertIcon.Visible = !IsVisible && Panel.AlertCheckBox.Checked;

            bool update = ScrollBar.Value >= ScrollBar.MaxValue - ScrollBar.VisibleSize;

            UpdateScrollBar();

            if (update)
            {
                ScrollBar.Value = ScrollBar.MaxValue - entry.Size.Height;
            }
            else UpdateItems();
        }
        public void ReceiveChat(MessageAction action, params object[] args)
        {
            DXLabel label;
            switch (action)
            {
                case MessageAction.Revive:
                    label = new DXLabel
                    {
                        AutoSize = false,
                        VerticalCenter = true,
                        Text = "你已经死亡，点击这里复活回城.",
                        Outline = false,
                        DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.WordEllipsis,
                        Parent = TextPanel,
                        Opacity = 1f,
                    };
                    label.MouseClick += (o, e) =>
                    {
                        CEnvir.Enqueue(new C.TownRevive());
                        label.Dispose();
                    };
                    label.MouseWheel += ScrollBar.DoMouseWheel;
                    label.Disposing += (o, e) =>
                    {
                        if (IsDisposed) return;

                        History.Remove(label);
                        UpdateScrollBar();
                        ScrollBar.Value = ScrollBar.MaxValue - label.Size.Height;
                    };
                    label.Tag = MessageType.Announcement;
                    break;
                default:
                    return;
            }

            UpdateColours(label);

            Size size = DXLabel.GetHeight(label, TextPanel.Size.Width);
            label.Size = new Size(size.Width, size.Height + 4);

            History.Add(label);

            while (History.Count > 250)
            {
                DXControl oldLabel = History[0];
                History.Remove(oldLabel);
                oldLabel.Dispose();
            }

            AlertIcon.Visible = !IsVisible && Panel.AlertCheckBox.Checked;

            bool update = ScrollBar.Value >= ScrollBar.MaxValue - ScrollBar.VisibleSize;

            UpdateScrollBar();


            if (update)
            {
                ScrollBar.Value = ScrollBar.MaxValue - label.Size.Height;
            }
            else UpdateItems();
        }
        public void UpdateColours()
        {
            foreach (DXControl label in History)
                UpdateColours(label);
        }
        /// <summary>
        /// 是否属于“我们自己新增的播报”（要对它做浅棕底+白字）：
        /// 服务端新增的播报基本都用“【xxx】”开头（【状态】【地狱回疗】【器魄】…），
        /// 另有少数以“器魄/熔铸/精炼”直接开头的行，一并纳入。
        /// </summary>
        private static bool IsHighlightLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.StartsWith("【", StringComparison.Ordinal)) return true;
            if (text.StartsWith("器魄", StringComparison.Ordinal)) return true;
            if (text.StartsWith("熔铸", StringComparison.Ordinal)) return true;
            if (text.StartsWith("精炼", StringComparison.Ordinal)) return true;
            return false;
        }

        private void UpdateColours(DXControl control)
        {            Color empty = Panel?.TransparentCheckBox.Checked == true ? Color.FromArgb(100, 0, 0, 0) : Color.Empty;

            Color foreColour = Color.White;
            Color backColour = Color.Empty;
            bool outline = false;

            // 3.0.0.250-C212：我们新增的播报（【状态】/【地狱回疗】/【器魄…】/熔铸/精炼等）统一浅棕底 + 白字，
            // 与原生系统信息（深色底）区分开。凡是“【”开头的系统行都按新增播报处理。
            string lineText = control is DXLabel ? ((DXLabel)control).Text : (control is ChatLinkLine ? ((ChatLinkLine)control).RawText : null);
            bool isStatusLine = IsHighlightLine(lineText);
            bool isRentalLine = !string.IsNullOrEmpty(lineText) &&
                (lineText.StartsWith("【随从叛变】", StringComparison.Ordinal) ||
                 lineText.StartsWith("【宝宝租赁】", StringComparison.Ordinal) ||
                 lineText.StartsWith("全服随从即将叛变", StringComparison.Ordinal) ||
                 lineText.StartsWith("神秘高人诞生", StringComparison.Ordinal));

            switch ((MessageType)control.Tag)
            {
                case MessageType.Normal:
                    backColour = empty;
                    foreColour = CEnvir.LocalTextColour;
                    outline = true;
                    break;
                case MessageType.Shout:
                    backColour = empty;
                    foreColour = CEnvir.ShoutTextColour;
                    outline = true;
                    break;
                case MessageType.Group:
                    backColour = empty;
                    foreColour = CEnvir.GroupTextColour;
                    outline = true;
                    break;
                case MessageType.Global:
                    backColour = empty;
                    foreColour = CEnvir.GlobalTextColour;
                    outline = true;
                    break;
                case MessageType.Hint:
                    backColour = empty;
                    foreColour = CEnvir.HintTextColour;
                    outline = true;
                    break;
                case MessageType.System:
                    backColour = isRentalLine ? Color.FromArgb(255, 0, 160, 90)
                        : isStatusLine ? Color.FromArgb(255, 158, 118, 74) : CEnvir.SystemTextColour;
                    foreColour = Color.White;
                    break;
                case MessageType.Announcement:
                    backColour = Color.White;
                    foreColour = CEnvir.AnnouncementTextColour;
                    break;
                case MessageType.WhisperIn:
                    backColour = empty;
                    foreColour = CEnvir.WhisperInTextColour;
                    outline = true;
                    break;
                case MessageType.GMWhisperIn:
                    backColour = Color.FromArgb(255, 255, 255, 255);
                    foreColour = CEnvir.GMWhisperInTextColour;
                    outline = true;
                    break;
                case MessageType.WhisperOut:
                    backColour = empty;
                    foreColour = CEnvir.WhisperOutTextColour;
                    outline = true;
                    break;
                case MessageType.Combat:
                    backColour = empty;
                    foreColour = CEnvir.GainsTextColour;
                    break;
                case MessageType.ObserverChat:
                    backColour = empty;
                    foreColour = CEnvir.ObserverTextColour;
                    break;
                case MessageType.Guild:
                    backColour = empty;
                    foreColour = CEnvir.GuildTextColour;
                    outline = true;
                    break;
            }

            DXLabel label = control as DXLabel;
            if (label != null)
            {
                label.BackColour = backColour;
                label.ForeColour = foreColour;
                label.Outline = outline;
                return;
            }

            ChatLinkLine line = control as ChatLinkLine;
            if (line != null) line.ApplyColour(foreColour, backColour, outline);
        }
        public void TransparencyChanged()
        {
            if (Panel.TransparentCheckBox.Checked)
            {
                ScrollBar.Visible = false;
                DrawTexture = false;
                DrawOtherBorder = false;
                AllowResize = false;

                if (CurrentTabControl.SelectedTab == this)
                    foreach (DXButton button in CurrentTabControl.TabButtons)
                        button.Opacity = 0.2f;


                foreach (DXControl label in History)
                    UpdateColours(label);
            }
            else
            {
                ScrollBar.Visible = true;
                DrawTexture = true;
                AllowResize = false; // 保持禁止调整大小
                DrawOtherBorder = true;

                if (CurrentTabControl.SelectedTab == this)
                    foreach (DXButton button in CurrentTabControl.TabButtons)
                        button.Opacity = 1f;
                
                foreach (DXControl label in History)
                    UpdateColours(label);
            }
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                Tabs.Remove(this);

                if (Panel != null)
                {
                    if (!Panel.IsDisposed)
                        Panel.Dispose();

                    Panel = null;
                }

                if (TextPanel != null)
                {
                    if (!TextPanel.IsDisposed)
                        TextPanel.Dispose();

                    TextPanel = null;
                }

                if (ScrollBar != null)
                {
                    if (!ScrollBar.IsDisposed)
                        ScrollBar.Dispose();

                    ScrollBar = null;
                }

                if (History != null)
                {
                    for (int i = 0; i < History.Count; i++)
                    {
                        if (History[i] != null)
                        {
                            if (!History[i].IsDisposed)
                                    History[i].Dispose();

                            History[i] = null;
                        }
                    }
                    
                    History.Clear();
                    History = null;
                }

                if (AlertIcon != null)
                {
                    if (!AlertIcon.IsDisposed)
                        AlertIcon.Dispose();

                    AlertIcon = null;
                }
            }

        }

        #endregion
    }

    /// <summary>
    /// 聊天栏装备链接：把一件装备编码进一段纯文本 token，随聊天原文下发，
    /// 任何客户端收到后都还原成「小图标 + 全文属性悬浮窗」，无需新增网络包。
    /// 格式：[#i:物品Index,精炼等级,当前持久,最大持久,属性=值;属性=值]
    /// </summary>
    public static class ChatItemLink
    {
        public static string Encode(ClientUserItem item)
        {
            if (item == null || item.Info == null) return string.Empty;

            StringBuilder sb = new StringBuilder();
            sb.Append("[#i:").Append(item.Info.Index).Append(',')
              .Append(item.Level).Append(',')
              .Append(item.CurrentDurability).Append(',')
              .Append(item.MaxDurability).Append(',');

            bool first = true;
            foreach (KeyValuePair<Stat, int> pair in item.AddedStats.Values)
            {
                if (pair.Value == 0) continue;
                if (!first) sb.Append(';');
                sb.Append((int)pair.Key).Append('=').Append(pair.Value);
                first = false;
            }

            sb.Append(']');

            string text = sb.ToString();

            // 聊天上限 120 字，极品词条太多时退化为「只带图标与基础信息」，悬浮窗仍按数据库原样显示
            if (text.Length > 112)
                text = "[#i:" + item.Info.Index + "," + item.Level + "," + item.CurrentDurability + "," + item.MaxDurability + "]";

            return text;
        }

        /// <summary>与游戏内物品名一致的颜色：普通白灰、高级浅绿(极品化亮绿)、稀世紫(极品化紫红)</summary>
        public static Color NameColour(ClientUserItem item)
        {
            if (item == null || item.Info == null) return Color.Gainsboro;

            bool added = item.AddedStats != null && item.AddedStats.Values.Count > 0;

            switch (item.Info.Rarity)
            {
                case Rarity.Superior:
                    return added ? Color.Lime : Color.LightGreen;
                case Rarity.Elite:
                    return added ? Color.Magenta : Color.Violet;
                default:
                    return Color.Gainsboro;
            }
        }

        public static ClientUserItem TryDecode(string token)
        {

            string body = token.Trim();
            if (!body.StartsWith("[#i:") || !body.EndsWith("]")) return null;
            body = body.Substring(4, body.Length - 5);

            string[] parts = body.Split(',');
            if (parts.Length < 4) return null;

            int index, level, current, max;
            if (!int.TryParse(parts[0], out index)) return null;
            if (!int.TryParse(parts[1], out level)) return null;
            if (!int.TryParse(parts[2], out current)) return null;
            if (!int.TryParse(parts[3], out max)) return null;

            ItemInfo info = Globals.ItemInfoList?.Binding?.FirstOrDefault(x => x.Index == index);
            if (info == null) return null;

            ClientUserItem item = new ClientUserItem(info, 1)
            {
                Level = level,
                CurrentDurability = current,
                MaxDurability = max,
            };

            if (parts.Length >= 5 && !string.IsNullOrEmpty(parts[4]))
            {
                foreach (string pairText in parts[4].Split(';'))
                {
                    if (string.IsNullOrEmpty(pairText)) continue;
                    string[] kv = pairText.Split('=');
                    if (kv.Length != 2) continue;

                    int stat, value;
                    if (!int.TryParse(kv[0], out stat)) continue;
                    if (!int.TryParse(kv[1], out value)) continue;

                    if (!Enum.IsDefined(typeof(Stat), stat)) continue;
                    item.AddedStats[(Stat)stat] = value;
                }
            }

            return item;
        }
    }

    /// <summary>聊天栏里的一行装备链接：前缀文字 + 稀有度着色的「[装备名]」+ 后缀文字；鼠标指向装备名即弹出与背包一致的属性面板。</summary>
    public sealed class ChatLinkLine : DXControl
    {
        public DXLabel Prefix { get; private set; }
        public DXLabel NameLabel { get; private set; }
        public DXLabel Suffix { get; private set; }
        public ClientUserItem Item { get; private set; }
        public string RawText { get; private set; }

        public ChatLinkLine(string prefix, string nameText, ClientUserItem item, string suffix, Color nameColour)
        {
            Item = item;
            RawText = (prefix ?? string.Empty) + nameText + (suffix ?? string.Empty);

            IsControl = true;

            Prefix = new DXLabel
            {
                AutoSize = true,
                Text = prefix ?? string.Empty,
                Outline = false,
                Parent = this,
                Location = new Point(0, 0),
            };

            NameLabel = new DXLabel
            {
                AutoSize = true,
                Text = nameText ?? string.Empty,
                ForeColour = nameColour,
                Outline = false,
                Parent = this,
                Location = new Point(Prefix.Size.Width, 0),
            };

            Suffix = new DXLabel
            {
                AutoSize = true,
                Text = suffix ?? string.Empty,
                Outline = false,
                Parent = this,
                Location = new Point(NameLabel.Location.X + NameLabel.Size.Width, 0),
            };

            Size = new Size(Suffix.Location.X + Suffix.Size.Width, 16);

            // 三段都可能接收鼠标，逐段挂同一个悬停回调，避免命中不到子控件时整行失效
            foreach (DXControl part in new DXControl[] { this, Prefix, NameLabel, Suffix })
            {
                part.MouseEnter += (o, e) => GameScene.Game.MouseItem = Item;
                part.MouseMove += (o, e) => { if (GameScene.Game.MouseItem != Item) GameScene.Game.MouseItem = Item; };
                part.MouseLeave += (o, e) => { if (GameScene.Game.MouseItem == Item) GameScene.Game.MouseItem = null; };
            }
        }

        public void ApplyColour(Color foreColour, Color backColour, bool outline)
        {
            Prefix.ForeColour = foreColour;
            Prefix.BackColour = backColour;
            Prefix.Outline = outline;

            Suffix.ForeColour = foreColour;
            Suffix.BackColour = backColour;
            Suffix.Outline = outline;

            // 装备名保留稀有度颜色，只跟随背景与描边
            NameLabel.BackColour = backColour;
        }

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (Prefix == null || NameLabel == null || Suffix == null) return;

            NameLabel.Location = new Point(Prefix.Size.Width, 0);
            Suffix.Location = new Point(NameLabel.Location.X + NameLabel.Size.Width, 0);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                Prefix = null;
                NameLabel = null;
                Suffix = null;
                Item = null;
            }
        }
    }
}
