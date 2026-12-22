using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using C = Library.Network.ClientPackets;

//Cleaned
namespace Client.Scenes.Views
{

    public sealed class ChatTextBox : DXWindow
    {
        #region Properties

        #region Mode

        public ChatMode Mode
        {
            get { return _Mode; }
            set
            {
                if (_Mode == value) return;

                ChatMode oldValue = _Mode;
                _Mode = value;

                OnModeChanged(oldValue, value);
            }
        }
        private ChatMode _Mode;
        public event EventHandler<EventArgs> ModeChanged;
        public void OnModeChanged(ChatMode oValue, ChatMode nValue)
        {
            ModeChanged?.Invoke(this, EventArgs.Empty);

            if (ChatModeButton != null)
                ChatModeButton.Label.Text = Mode.ToString();

            OpenChat();
        }

        #endregion

        public string LastPM;
        

        public DXTextBox TextBox;
        public DXButton OptionsButton;
        public DXButton ChatModeButton;

        /// <summary>输入框右侧的装备预览小图标（Ctrl+右键带入装备时显示）</summary>
        public DXItemCell LinkIcon;
        public DXControl LinkBack;
        public string LinkToken;
        /// <summary>输入框里可见的占位文字「[装备名]」，回车时被替换成 LinkToken</summary>
        public string LinkText;

        public override void OnParentChanged(DXControl oValue, DXControl nValue)
        {
            base.OnParentChanged(oValue, nValue);

            if (GameScene.Game.MainPanel == null) return;

            Location = new Point(GameScene.Game.MainPanel.Location.X, (GameScene.Game.MainPanel.DisplayArea.Top - Size.Height));
        }
        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (TextBox == null || ChatModeButton == null || OptionsButton == null) return;

            ChatModeButton.Location = new Point(ClientArea.Location.X + 30, ClientArea.Y - 1);
            TextBox.Size = new Size(ClientArea.Width - 30 - ChatModeButton.Size.Width - 15, 25);
            TextBox.Location = new Point(ClientArea.Location.X + 30 + ChatModeButton.Size.Width + 15, ClientArea.Y);

            // 注意：输入框是原生 WinForms 文本框，永远盖在 D3D 画的图标上面，
            // 所以装备预览图标只能放在文本框左侧的空白槽位（原“本地”按钮往右让出 30px）
            if (LinkIcon != null)
                LinkIcon.Location = new Point(ClientArea.Location.X + 2, ClientArea.Y + 1);
                if (LinkBack != null) LinkBack.Location = new Point(ClientArea.Location.X + 1, ClientArea.Y);
            //OptionsButton.Location = new Point(ClientArea.Location.X + TextBox.Size.Width + ChatModeButton.Size.Width + 10, ClientArea.Y - 1);
        }

        public override WindowType Type => WindowType.ChatTextBox;
        public override bool CustomSize => true;
        public override bool AutomaticVisiblity => true;

        #endregion

        public ChatTextBox()
        {

            Size = new Size(400, 30);

            Opacity = 0.6F;

            HasTitle = false;
            HasFooter = false;
            HasTopBorder = false;
            CloseButton.Visible = false;
            

            AllowResize = false;
            CanResizeHeight = false;

            Movable = false;

            ChatModeButton = new DXButton
            {
                ButtonType = ButtonType.SmallButton,
                Size = new Size(60, SmallButtonHeight),
                Label = { Text = Mode.ToString() },
                Parent = this,
            };
            ChatModeButton.MouseClick += (o, e) => Mode = (ChatMode) (((int) (Mode) + 1)%5);

            OptionsButton = new DXButton
            {
                ButtonType = ButtonType.SmallButton,
                Size = new Size(50, SmallButtonHeight),
                Label = { Text = "选项" },
                Parent = this,
                Visible = false
            };
            OptionsButton.MouseClick += (o, e) =>
            {
                GameScene.Game.ChatOptionsBox.Visible = !GameScene.Game.ChatOptionsBox.Visible;
            };

            TextBox = new DXTextBox
            {
                Size = new Size(405, 20),
                Parent = this,
                MaxLength = Globals.MaxChatLength,
                Opacity = 1f,
                BackColour = Color.DarkGray,
                ForeColour = Color.White,
            };

            TextBox.TextBox.KeyPress += TextBox_KeyPress;
            TextBox.FocusEvent += (sender, focus) =>
            {
                if (focus)
                {
                    TextBox.BackColour = Color.White;
                    TextBox.ForeColour = Color.Black;
                }
                else
                {
                    TextBox.BackColour = Color.DarkGray;
                    TextBox.ForeColour = Color.White;
                }
            };
          //  TextBox.TextBox.KeyDown += TextBox_KeyDown;
          //   TextBox.TextBox.KeyUp += TextBox_KeyUp;

            // 诊断用红框：先画一个纯色方块打底，能确认这块区域到底有没有被画出来
            LinkBack = new DXControl
            {
                Size = new Size(28, 28),
                BackColour = Color.FromArgb(220, 200, 30, 30),
                Border = true,
                BorderColour = Color.Yellow,
                Parent = this,
                Visible = false,
            };

            LinkIcon = new DXItemCell
            {
                GridType = GridType.None,
                Slot = -1,
                ReadOnly = true,
                Size = new Size(26, 26),
                Parent = this,
                Visible = false,
            };

            SetClientSize(new Size(TextBox.Size.Width + ChatModeButton.Size.Width + 10, TextBox.Size.Height));

            ChatModeButton.Location = new Point(ClientArea.Location.X + 30, ClientArea.Y - 1);
            TextBox.Location = new Point(ClientArea.Location.X + 30 + ChatModeButton.Size.Width + 15, ClientArea.Y);
            LinkIcon.Location = new Point(ClientArea.Location.X + 2, ClientArea.Y + 1);
            if (LinkBack != null) LinkBack.Location = new Point(ClientArea.Location.X + 1, ClientArea.Y);
            //OptionsButton.Location = new Point(ClientArea.Location.X + TextBox.Size.Width + ChatModeButton.Size.Width + 10, ClientArea.Y - 1);
        }

        #region Methods
        /// <summary>Ctrl+右键：把装备当作一个小图标链接塞进输入框（文字里存 token，输入框右侧显示图标）</summary>
        public void InsertItemLink(ClientUserItem item)
        {
            if (item == null || item.Info == null) return;
            if (TextBox == null || TextBox.TextBox == null) return;

            string token = ChatItemLink.Encode(item);
            if (string.IsNullOrEmpty(token)) return;

            Visible = true;
            TextBox.Visible = true;
            TextBox.SetFocus();

            DXTextBox.MirTextBox textBox = TextBox.TextBox;
            textBox.SelectionLength = 0;
            textBox.SelectionStart = Math.Min(textBox.Text.Length, textBox.Text.Length);

            // 输入框是原生文本框画不出图形，但可以插一段可见的占位文字「[装备名]」，
            // 发送回车时把这段占位替换成链接 token，聊天栏再渲染成带色链接
            LinkToken = token;
            LinkText = "[" + (item.Info?.ItemName ?? "装备") + "]";

            LinkIcon.Item = null;
            LinkIcon.Visible = false;
            if (LinkBack != null) LinkBack.Visible = false;

            string current = textBox.Text ?? string.Empty;
            textBox.Text = current.Length == 0 ? LinkText + " " : current + " " + LinkText + " ";
            textBox.SelectionStart = textBox.Text.Length;
        }

        public void ClearLinkIcon()
        {
            LinkToken = null;
            LinkText = null;

            if (LinkIcon == null) return;

            LinkIcon.Visible = false;
            if (LinkBack != null) LinkBack.Visible = false;
            LinkIcon.Item = null;
        }
        private void TextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            switch (e.KeyChar)
            {
                case (char)Keys.Enter:
                    e.Handled = true;
                    {
                        string typed = TextBox.TextBox.Text;
                        string payload = typed;

                        // 输入框里的「[装备名]」占位：回车时替换成链接 token，聊天栏再渲染成带色链接
                        if (!string.IsNullOrEmpty(LinkToken) && !string.IsNullOrEmpty(LinkText))
                        {
                            int idx = typed.IndexOf(LinkText, System.StringComparison.Ordinal);
                            if (idx >= 0)
                                payload = typed.Remove(idx, LinkText.Length).Insert(idx, LinkToken);
                        }

                        // 聊天频道前缀（队伍!! / 行会!~ / 喊话! / 全服!@）：带装备链接时前缀必须放在最前面，
                        // 否则服务端会把整条当成「本地」聊天
                        string header = GetModeHeader(Mode);
                        if (!string.IsNullOrEmpty(header) && !(payload.StartsWith("!") || payload.StartsWith("/")))
                            payload = payload.Length == 0 ? header : (header + " " + payload);

                        if (!string.IsNullOrEmpty(payload))
                        {
                            CEnvir.Enqueue(new C.Chat
                            {
                                Text = payload,
                            });

                            if (typed.Length > 0 && typed[0] == '/')
                            {
                                string[] parts = typed.Split(' ');

                                if (parts.Length > 0) LastPM = parts[0];
                            }
                        }
                    }

                    DXTextBox.ActiveTextBox = null;
                    TextBox.TextBox.Text = string.Empty;
                    ClearLinkIcon();
                    return;
                case (char)Keys.Escape:
                    e.Handled = true;
                    DXTextBox.ActiveTextBox = null;
                    TextBox.TextBox.Text = string.Empty;
                    ClearLinkIcon();
                    return;
                case '！':
                    e.Handled = true;
                    //e.KeyChar = '!';
                    TextBox.TextBox.Text += '!';
                    break;
                case '＠':
                    e.Handled = true;
                    //e.KeyChar = '@';
                    TextBox.TextBox.Text += '@';

                    break;
                case '～':
                    e.Handled = true;
                    //e.KeyChar = '~';
                    TextBox.TextBox.Text += '~';

                    break;
                case '／':
                    e.Handled = true;
                    //e.KeyChar = '/';
                    TextBox.TextBox.Text += '/';

                    break;
                case '＃':
                    e.Handled = true;
                    //e.KeyChar = '#';
                    TextBox.TextBox.Text += '#';

                    break;
            }

            if (e.Handled)
            {
                TextBox.TextBox.SelectionLength = 0;
                TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
            }
        }

        public override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);

            switch (e.KeyChar)
            {
                case '@':
                    TextBox.SetFocus();
                    TextBox.TextBox.Text = @"@";
                    TextBox.Visible = true;
                    TextBox.TextBox.SelectionLength = 0;
                    TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
                    e.Handled = true;
                    break;
                case '!':
                    if (!Config.ShiftOpenChat) return;
                    TextBox.SetFocus();
                    TextBox.TextBox.Text = @"!";
                    TextBox.Visible = true;
                    TextBox.TextBox.SelectionLength = 0;
                    TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
                    e.Handled = true;
                    break;
                case ' ':
                case (char)Keys.Enter:
                    OpenChat();
                    e.Handled = true;
                    break;
                case '/':
                    TextBox.SetFocus();
                    if (string.IsNullOrEmpty(LastPM))
                        TextBox.TextBox.Text = "/";
                    else
                        TextBox.TextBox.Text = LastPM + " ";
                    TextBox.Visible = true;
                    TextBox.TextBox.SelectionLength = 0;
                    TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
                    e.Handled = true;
                    break;
            }
        }

        private string[] SplitCommand(string command, string[] commands)
        {
            string[] words = Regex.Replace(command.Trim(), @"\s+", " ").Split(' ');

            if (words.Length <= 0) return null;
            else if (words.Length < 3) return words;
            else
                return new string[]{ words[0], string.Join(" ", words, 1, words.Length - 1) };

        }

        private string GetModeHeader(ChatMode mode)
        {
            switch (mode)
            {
                case ChatMode.喊话: return "!";
                case ChatMode.队伍: return "!!";
                case ChatMode.行会: return "!~";
                case ChatMode.全服: return "!@";
                default: return string.Empty;
            }
        }

        public void OpenChat()
        {
            var cmd = SplitCommand(TextBox.TextBox.Text, CEnvir.ChatCommands);

            string header = "";
            switch (Mode)
            {
                case ChatMode.喊话:
                    header = @"!";
                    break;
                //case ChatMode.低语:
                //    if (!string.IsNullOrWhiteSpace(LastPM))
                //        TextBox.TextBox.Text = LastPM + " ";
                //    break;
                case ChatMode.队伍:
                    header = @"!!";
                    break;
                case ChatMode.行会:
                    header= @"!~";
                    break;
                case ChatMode.全服:
                    header= @"!@";
                    break;
                //case ChatMode.观察:
                //    TextBox.TextBox.Text = @"# ";
                //    break;
            }

            SetText(ChangeCommand(header, CEnvir.ChatCommands));

            TextBox.TextBox.SelectionLength = 0;
            TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
        }
        public void StartPM(string name)
        {
            TextBox.TextBox.Text = name[0] == '/' ? name : $"/{name} ";
            TextBox.SetFocus();
            TextBox.TextBox.SelectionLength = 0;
            TextBox.TextBox.SelectionStart = TextBox.TextBox.Text.Length;
        }
        public string ChangeCommand(string cmd, string[] commands)
        {
            string[] words = Regex.Replace(TextBox.TextBox.Text.Trim(), @"\s+", " ").Split(' ');

            bool hascmd = false;
            if (words.Length > 0 && !string.IsNullOrEmpty(words[0])) 
                foreach(var command in commands)
                    if (words[0] == command)
                    {
                        words[0] = cmd;
                        hascmd = true;
                        break;
                    }

            if (!hascmd && words.Length > 0 && words[0].IndexOf('/') == 0)
                hascmd = true;

            if (hascmd)
            {
                if (words.Length > 1)
                    return string.Join(" ", words);
                else
                    return $"{words[0]} ";
            }
            else
                return string.IsNullOrEmpty(words[0]) ? $"{cmd} " : $"{cmd} {string.Join(" ", words)}";
        }
        public void SetText(string text) 
        { 
            TextBox.TextBox.Text = text.TrimStart();

            TextBox.SetFocus();
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _Mode = 0;
                ModeChanged = null;

                LastPM = null;

                if (TextBox != null)
                {
                    if (!TextBox.IsDisposed)
                        TextBox.Dispose();

                    TextBox = null;
                }
                
                if (OptionsButton != null)
                {
                    if (!OptionsButton.IsDisposed)
                        OptionsButton.Dispose();

                    OptionsButton = null;
                }
                
                if (ChatModeButton != null)
                {
                    if (!ChatModeButton.IsDisposed)
                        ChatModeButton.Dispose();

                    ChatModeButton = null;
                }
            }

        }

        #endregion

    }

    public enum ChatMode
    {
        本地,
        //低语,
        队伍,
        行会,
        喊话,
        全服,
        //观察, //7
    }

    public class Message
    {
        public string Text { get; set; }
        public DateTime ReceivedTime { get; set; }
        public MessageType Type { get; set; }
    }
    
}
