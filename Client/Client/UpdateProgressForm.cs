using System;
using System.Drawing;
using System.Windows.Forms;
using Client.Envir;

namespace Client
{
    /// <summary>
    /// “客户端文件同步”进度小窗（非模态、无按钮、不抢焦点）。
    /// 3.0.0.54：登录界面在后台补文件时既卡又没有反馈，玩家根本不知道在发生什么。
    /// 比对阶段显示不确定进度（转圈），下载阶段显示百分比，结束/重启前由调用方关闭。
    /// </summary>
    internal sealed class UpdateProgressForm : Form
    {
        private static UpdateProgressForm _instance;

        private readonly Label _title;
        private readonly Label _detail;
        private readonly ProgressBar _bar;

        private UpdateProgressForm()
        {
            Text = "789传奇3 — 客户端文件同步";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.Manual;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = new Size(460, 118);
            BackColor = Color.FromArgb(28, 30, 36);
            ForeColor = Color.Gainsboro;
            Font = new Font("微软雅黑", 10F);

            _title = new Label
            {
                AutoSize = false,
                Bounds = new Rectangle(20, 18, 420, 22),
                Text = "正在与服务器比对客户端文件 …",
                ForeColor = Color.Gainsboro,
            };

            _detail = new Label
            {
                AutoSize = false,
                Bounds = new Rectangle(20, 44, 420, 20),
                Text = "",
                ForeColor = Color.DarkGray,
                AutoEllipsis = true,
            };

            _bar = new ProgressBar
            {
                Bounds = new Rectangle(20, 74, 420, 20),
                Minimum = 0,
                Maximum = 1000,
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30,
            };

            Controls.Add(_title);
            Controls.Add(_detail);
            Controls.Add(_bar);
        }

        /// <summary>
        /// 对齐到登录窗口中心（不是屏幕中心）。
        /// 登录界面窗口化时和全屏时都能落在视觉正中间；窗口被拖到副屏也跟随所在屏幕。
        /// 3.0.0.55：用户要求“这个提示框跟登录界面居中”。
        /// </summary>
        private void CenterOnLogin()
        {
            try
            {
                Rectangle area;

                TargetForm owner = CEnvir.Target;

                if (owner != null && !owner.IsDisposed && owner.Visible && owner.WindowState != FormWindowState.Minimized)
                    area = owner.Bounds;
                else if (Screen.PrimaryScreen != null)
                    area = Screen.PrimaryScreen.Bounds;
                else
                    return;

                if (area.Width <= 0 || area.Height <= 0) return;

                Screen scr = Screen.FromRectangle(area);
                if (scr != null) area = Rectangle.Intersect(area, scr.WorkingArea);

                if (area.Width <= 0 || area.Height <= 0) return;

                int x = area.Left + (area.Width - Width) / 2;
                int y = area.Top + (area.Height - Height) / 2;

                int maxX = area.Right - Width;
                int maxY = area.Bottom - Height;

                if (x < area.Left) x = area.Left;
                if (y < area.Top) y = area.Top;
                if (maxX >= area.Left && x > maxX) x = maxX;
                if (maxY >= area.Top && y > maxY) y = maxY;

                Location = new Point(x, y);
            }
            catch
            {
            }
        }

        // 不抢焦点：登录场景是 DX 独占渲染，普通窗口 Show 会让它失去激活、画面顿一下。
        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return cp;
            }
        }

        /// <summary>主线程调用。percent &lt; 0 表示进度未知（转圈）。</summary>
        public static void Update(string title, string detail, double percent)
        {
            try
            {
                if (CEnvir.Target == null || CEnvir.Target.IsDisposed) return;

                UpdateProgressForm f = _instance;
                if (f == null || f.IsDisposed || f.Handle == IntPtr.Zero)
                {
                    f = new UpdateProgressForm();
                    _instance = f;
                    f.CenterOnLogin();
                    f.Show();
                }

                f.Apply(title, detail, percent);
            }
            catch
            {
            }
        }

        private void Apply(string title, string detail, double percent)
        {
            try
            {
                if (IsDisposed) return;

                if (!string.Equals(_title.Text, title, StringComparison.Ordinal)) _title.Text = title;
                if (!string.Equals(_detail.Text, detail, StringComparison.Ordinal)) _detail.Text = detail;

                if (percent < 0)
                {
                    if (_bar.Style != ProgressBarStyle.Marquee)
                    {
                        _bar.Style = ProgressBarStyle.Marquee;
                        _bar.MarqueeAnimationSpeed = 30;
                    }
                    return;
                }

                if (_bar.Style != ProgressBarStyle.Continuous)
                    _bar.Style = ProgressBarStyle.Continuous;

                int v = (int)(percent * 10.0);
                if (v < 0) v = 0;
                if (v > 1000) v = 1000;
                if (_bar.Value != v) _bar.Value = v;
            }
            catch
            {
            }
        }

        /// <summary>关闭进度窗。非 UI 线程调用时转投到主线程，不跨线程 Dispose。</summary>
        public static void HideSafe()
        {
            try
            {
                UpdateProgressForm f = _instance;
                _instance = null;

                if (f == null || f.IsDisposed) return;

                if (f.InvokeRequired)
                {
                    f.BeginInvoke((MethodInvoker)delegate
                    {
                        try { f.Close(); } catch { }
                    });
                }
                else
                {
                    f.Close();
                }
            }
            catch
            {
            }
        }
    }
}
