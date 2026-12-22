using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Client.Controls;
using Client.Models;
using Client.Scenes;
using Client.Scenes.Views;
using Client.UserModels;
using Library;
using Library.Network;
using Library.SystemModels;
using MirDB;
using SlimDX.Direct3D9;
using System.IO.IsolatedStorage;
using System.Security;
using System.Security.Policy;
using System.Security.Permissions;
using System.Security.Cryptography.X509Certificates;
using Client.Envir.Translations;
using System.Reflection;
using C = Library.Network.ClientPackets;
using Library.Network.GeneralPackets;

namespace Client.Envir
{
    public static class CEnvir
    {
        public static readonly string[] ChatCommands = { "!!", "!~", "!@", "@!", "!", "@", "#" };

        /// <summary>3.0.0.241-C203：登录时收到的最新器魄信息（GameScene 未就绪时先存这里，建场景后补灌）</summary>
        public static Library.Network.ServerPackets.SoulInfo LastSoulInfo;

        #region 颜色定义
        public static Color LocalTextColour { get; } = Color.White;
        public static Color GMWhisperInTextColour { get; } = Color.Red;
        public static Color WhisperInTextColour { get;  } = Color.Cyan;
        public static Color WhisperOutTextColour { get;  } = Color.Aquamarine;
        public static Color GroupTextColour { get;  } = Color.Plum;
        public static Color GuildTextColour { get; } = Color.LightPink;
        public static Color ShoutTextColour { get; } = Color.Yellow;
        public static Color GlobalTextColour { get; } = Color.Orange;
        public static Color ObserverTextColour { get; } = Color.Silver;
        public static Color HintTextColour { get; } = Color.AntiqueWhite;
        public static Color SystemTextColour { get; } = Color.Red;
        public static Color GainsTextColour { get; } = Color.GreenYellow;
        public static Color AnnouncementTextColour { get; } = Color.DarkBlue;
        #endregion
        public static TargetForm Target { get; set; }
        public static Random Random = new Random();

        public static string RootPath { get; private set; }

        private static DateTime _FPSTime;
        private static int FPSCounter;
        private static int FPSCount;

        public static int DPSCounter;
        private static int DPSCount;

        public static bool IsQuickGame { get; set; } = false;

        /// <summary>C166：链路掉线后静默重登标记。置真时登录界面不显示登录框，
        /// 直接按 Legend.ini 里记住的账号密码自动登录，成功后再清掉。</summary>
        public static bool SilentRelogin { get; set; } = false;
        private static bool LauncherUpgrading { get; set; } = false;

        public static int QuickSelectCharacter { get; set; } = -1;

        public static bool Shift, Alt, Ctrl;
        public static DateTime Now;
        public static Point MouseLocation;
        public static bool SafeDisconnected { get; set; } = false;

        public static string LauncherHash { get; set; }
        public static byte[] LauncherDatas { get; set; }

        // 整包更新队列：Process(CheckClientHash) 比对本地 MD5 后收集，再由 ContinueUpgrade 逐个请求下载。
        // 下载结果统一落到 "<相对路径>.new"，下次启动由 ClientBoot（Client）/ Updater（Launcher.exe、Library.dll）替换。
        public static string[] PendingKeys { get; set; }

        /// <summary>
        /// 3.0.0.198-C141：与 PendingKeys 配套的「路径 → 期望 MD5」。
        /// 每个文件下载完就落一份 &lt;key&gt;.new.md5 旁证，落地阶段凭它判断这份 .new 是真货还是坏包。
        /// </summary>
        public static Dictionary<string, string> PendingHashes { get; set; }
        public static int PendingCount { get; set; }
        public static int PendingIndex { get; set; }

        // 3.0.0.54：这批要补的总字节数 + 已下载字节，用于“共 130 MB / 已下 45 MB”这种提示
        public static long PendingTotalBytes { get; set; }
        private static long _upgradeDoneBytes;

        public static CConnection Connection { get; set; }
        public static bool WrongVersion { get; set; }

        public static Dictionary<LibraryFile, MirLibrary> LibraryList = new Dictionary<LibraryFile, MirLibrary>();

        public static ClientUserItem[] MainStorage;
        public static ClientUserItem[] Storage { get; set; }


        public static List<ClientBlockInfo> BlockList = new List<ClientBlockInfo>();
        public static DBCollection<KeyBindInfo> KeyBinds { get; set; }
        public static DBCollection<WindowSetting> WindowSettings { get; set; }
        public static DBCollection<CastleInfo> CastleInfoList;
        public static Session Session;
        
        public static ConcurrentQueue<string> ChatLog = new ConcurrentQueue<string>();

        public static bool Loaded { get; set; }
        public static string BuyAddress;
        public static string C { get; private set; }

        public static bool TestServer;

        private static bool LoadingDb = false;

        public static bool DbVersionChecked { get; set; } = false;
        public static bool DbVersionChecking { get; set; } = false;

        public static StringMessages Language { get; set; }
        public static string LogonCharacterDesc { get; set; } = "";

        public static int WeaponRefineLevelLimit { get; set; } = 17;
        public static int WeaponRefineRarityStep { get; set; } = 2;

        public static int SkillLevelLimit { get; set; } = 3;
            
        static CEnvir()
        {
            RootPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);


            Thread workThread = new Thread(SaveChatLoop) { IsBackground = true };
            workThread.Start();

            try
            { A(); }
            catch { }
        }

        public static void LoadLanguage()
        {
            switch (Config.Language.ToUpper())
            {
                case "ENGLISH":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(EnglishMessages)]; //Todo Language Selections
                    break;
                case "CHINESE":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(ChineseMessages)]; //Todo Language Selections
                    break;
            }
        }

        private static void A()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Zircon");

            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            if (File.Exists(path + "\\CheckSum.bin"))
            {
                using (BinaryReader E = new BinaryReader(File.OpenRead(path + "\\CheckSum.bin")))
                    C = E.ReadString();
            }
            else
            {
                using (BinaryWriter E = new BinaryWriter(File.Create(path + "\\CheckSum.bin")))
                    E.Write(C = Functions.RandomString(Random, 20));
            }

        }

        public static void CheckLauncherUpgrade()
        {
            // Launcher.exe 自身已并入服务端 ClientFiles.txt 清单，统一走“下载 .new →
            // 下次启动由 Updater 替换”的通道。老的“直接写自己”流程必然撞文件锁，
            // 还会每次进游戏白拉 1.2MB，予以废弃。保留空实现仅为兼容 GameScene 的调用点。
        }

        public static void Upgrade(string file, int total_size, int index, byte[] datas)
        {
            if (!LauncherUpgrading) return;

            if (string.IsNullOrEmpty(file) || total_size <= 0)
            {
                SaveError($"更新客户端文件时收到异常数据包（FileKey={file}, TotalSize={total_size}），放弃该文件");
                LauncherDatas = null;
                LauncherUpgrading = false;
                ContinueUpgrade();
                return;
            }

            if (LauncherDatas == null || LauncherDatas.Length != total_size)
                LauncherDatas = new byte[total_size];

            try
            {
                datas.CopyTo(LauncherDatas, index);

                // 3.0.0.54：按“这批总共要补多少、已经补了多少”显示百分比，
                // 玩家一眼能看出是 130 MB 这种小补丁，还是真在拖大包。
                Interlocked.Add(ref _upgradeDoneBytes, datas.Length);

                long doneBytes = Interlocked.Read(ref _upgradeDoneBytes);
                long allBytes = PendingTotalBytes;

                double percent = allBytes > 0
                    ? Math.Min(100.0, doneBytes * 100.0 / allBytes)
                    : (total_size <= 0 ? -1 : (index + datas.Length) * 100.0 / total_size);

                // 3.0.0.106-C01：计数被清空时不要显示成 “0 / 0”，改为只报传输中
                string position = PendingCount > 0
                    ? Math.Min(PendingIndex, PendingCount) + " / " + PendingCount
                    : "传输中";

                UpdateProgressForm.Update(
                    "正在补齐客户端文件（" + position +
                        (allBytes > 0 ? "，共 " + FullCheck.Format(allBytes) : "") + "）",
                    file + "　已下载 " + FullCheck.Format(doneBytes) + (allBytes > 0 ? " / " + FullCheck.Format(allBytes) : ""),
                    percent);

                if ((index + datas.Length) >= total_size)
                {
                    // 不碰正式文件（可能正被本进程占用），先落成 *.new，由下一次启动替换
                    string target = Path.Combine(RootPath, file + ".new");
                    string dir = Path.GetDirectoryName(target);

                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    // 3.0.0.54：写盘不再占主线程。登录界面补上百 MB 的文件时，原来的同步
                    // File.WriteAllBytes 会直接把画面卡住；这里把缓冲交给后台线程写，
                    // 主线程立刻去收下一个文件的块，写完再统一重启。
                    byte[] payload = LauncherDatas;
                    LauncherDatas = null;
                    LauncherUpgrading = false;

                    Interlocked.Increment(ref _writesLeft);
                    WriteFileInBackground(target, file, payload, total_size);

                    ContinueUpgrade();
                }
            }
            catch (Exception ex)
            {
                SaveError($"更新客户端文件时发现异常：{file}");
                SaveError(ex.Message);
                SaveError(ex.StackTrace);
                LauncherDatas = null;
                LauncherUpgrading = false;
                ContinueUpgrade();
            }

        }

        public static void ContinueUpgrade()
        {
            if (PendingKeys == null)
            {
                // 3.0.0.106-C01 兜底：队列已被清空但还有文件在后台写盘（历史竞态残留的状态），
                // 也要把进度窗收掉并走一次重启流程，绝不把窗口挂在 100% 上等玩家手点 X。
                if (HasPendingWrites)
                {
                    SaveError("更新队列已被外部清空，等待后台写盘后自动重启");
                    WaitWritesThenRestart();
                }
                return;
            }

            if (PendingIndex >= PendingCount)
            {
                if (PendingCount > 0)
                {
                    SaveError("客户端文件已全部下载完成，等待后台写盘后自动重启");
                    WaitWritesThenRestart();
                }

                PendingKeys = null;
                PendingCount = 0;
                PendingIndex = 0;
                return;
            }

            if (LauncherUpgrading) return;

            string key = PendingKeys[PendingIndex];

            if (PendingIndex == 0)
                Interlocked.Exchange(ref _upgradeDoneBytes, 0);

            PendingIndex++;

            LauncherUpgrading = true;
            LauncherDatas = null;

            SaveError($"正在更新客户端文件：{key}");

            UpdateProgressForm.Update(
                "正在补齐客户端文件（" + PendingIndex + " / " + PendingCount +
                    (PendingTotalBytes > 0 ? "，共 " + FullCheck.Format(PendingTotalBytes) : "") + "）",
                key + "　正在请求…",
                PendingTotalBytes > 0
                    ? Interlocked.Read(ref _upgradeDoneBytes) * 100.0 / PendingTotalBytes
                    : (PendingCount <= 0 ? -1 : (PendingIndex - 1) * 100.0 / PendingCount));

            Connection?.Enqueue(new C.UpgradeClient { FileKey = key });
        }

        // 3.0.0.54：后台写盘计数。文件落在 *.new 上，写完才算这次同步完成；
        // 还有文件在写的时候绝不能重启，否则 Updater 会把写了一半的文件套上去。
        private static int _writesLeft;

        /// <summary>3.0.0.118-C34：clientupdate.txt 并发写保护（多个下载线程同时收尾）。</summary>
        private static readonly object _manifestLock = new object();

        private static bool HasPendingWrites
        {
            get { return Volatile.Read(ref _writesLeft) > 0; }
        }

        /// <summary>
        /// 3.0.0.106-C01：是否正处于一次增量同步中（待下载队列 / 正在下载 / 后台写盘任一环节）。
        /// 旧版白名单清单包（S.CheckClientHash）在同步进行中到达会把队列计数清零，
        /// 导致进度窗卡在 0/0 不关闭，这里给 CConnection 一个判断入口。
        /// </summary>
        public static bool UpgradeBusy
        {
            get { return PendingKeys != null || LauncherUpgrading || HasPendingWrites; }
        }

        private static System.Windows.Forms.Timer _writeWaitTimer;

        /// <summary>3.0.0.118-C34：把待落地文件写进清单，同一路径只保留一条。</summary>
        private static void AppendManifestUnique(string file)
        {
            try
            {
                lock (_manifestLock)
                {
                    string path = Path.Combine(RootPath, "clientupdate.txt");
                    List<string> lines = new List<string>();

                    if (File.Exists(path))
                    {
                        foreach (string raw in File.ReadAllLines(path))
                        {
                            string line = raw == null ? "" : raw.Trim();
                            if (line.Length == 0) continue;
                            if (!lines.Contains(line)) lines.Add(line);
                        }
                    }

                    string key = file == null ? "" : file.Trim();
                    if (key.Length > 0 && !lines.Contains(key)) lines.Add(key);

                    File.WriteAllLines(path, lines.ToArray());
                }
            }
            catch { }
        }

        private static void WriteFileInBackground(string target, string file, byte[] payload, int totalSize)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    File.WriteAllBytes(target, payload);

                    // 3.0.0.198-C141：给这份 .new 写一份 MD5 旁证，落地阶段凭它验货。
                    // 旧版没有任何校验，同尺寸的坏包会被当成"已下载"直接顶上去，
                    // 玩家端表现就是每次登录都判差异、反复下载同一个文件。
                    try
                    {
                        Dictionary<string, string> map = PendingHashes;
                        string expect = null;
                        if (map != null && file != null) map.TryGetValue(file, out expect);
                        if (!string.IsNullOrEmpty(expect))
                            File.WriteAllText(target + ".md5", expect);
                    }
                    catch { }

                    // 3.0.0.118-C34：清单必须去重。以前是纯追加，同一个 key 每次失败再叠一条，
                    // 结果启动时对同一个文件重复尝试替换 N 次、日志也刷成 N 行。
                    AppendManifestUnique(file);

                    SaveError($"更新完成 {file}，文件大小 {Functions.BytesToString(totalSize)}");
                }
                catch (Exception ex)
                {
                    SaveError($"写入更新文件失败：{file}");
                    SaveError(ex.Message);
                }
                finally
                {
                    Interlocked.Decrement(ref _writesLeft);
                }
            });
        }

        /// <summary>所有文件都写进 *.new 之后才自动重启，避免带着半截文件重启。</summary>
        private static void WaitWritesThenRestart()
        {
            if (!HasPendingWrites)
            {
                UpdateProgressForm.HideSafe();
                AutoRestartForUpdate();
                return;
            }

            if (_writeWaitTimer != null)
            {
                _writeWaitTimer.Stop();
                _writeWaitTimer.Dispose();
                _writeWaitTimer = null;
            }

            int guard = 0;

            _writeWaitTimer = new System.Windows.Forms.Timer { Interval = 300 };
            _writeWaitTimer.Tick += delegate
            {
                if (HasPendingWrites && ++guard < 200) return;

                System.Windows.Forms.Timer timer = _writeWaitTimer;
                _writeWaitTimer = null;

                if (timer != null)
                {
                    timer.Stop();
                    timer.Dispose();
                }

                UpdateProgressForm.HideSafe();
                AutoRestartForUpdate();
            };
            _writeWaitTimer.Start();
        }

        private static System.Windows.Forms.Timer _autoRestartTimer;

        /// <summary>
        /// 更新下载完成后的自动重启：游戏内提示 1.5 秒 → 拉起 Updater（-WaitPid）→ 本进程退出。
        /// Updater 等本进程放手后落地全部 *.new，再自动打开新的客户端，玩家不需要手动关窗重开。
        /// 防抖：30 秒内刚自动重启过（说明补丁没落地成功），退回旧的手动提示，避免无限重启。
        /// 3.0.0.179-C292：原来是 180 秒。一次发版里接着下来的第二批补丁（典型是 Library.dll）
        /// 往往离第一次重启不到 1 分钟，180 秒防抖会把它们一直挡在"请手动重开"，
        /// 玩家不重开就一直重复下载。收到 30 秒，既挡住真死循环，又不误伤正常补丁。
        /// </summary>
        private static void AutoRestartForUpdate()
        {
            try
            {
                string stamp = Path.Combine(RootPath ?? ".", "updaterestart.txt");
                DateTime last = DateTime.MinValue;

                try
                {
                    if (File.Exists(stamp))
                        DateTime.TryParse(File.ReadAllText(stamp).Trim(), out last);
                }
                catch
                {
                }

                if (last != DateTime.MinValue && (DateTime.Now - last).TotalSeconds < 30)
                {
                    SaveError($"距上次自动重启仅 {(int)(DateTime.Now - last).TotalSeconds} 秒，补丁可能未落地，改为提示玩家手动重开");
                    ShowUpgradeFinished();
                    return;
                }

                try
                {
                    File.WriteAllText(stamp, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                }
                catch
                {
                }

                // 给玩家一句可见的提示（此时可能还在登录界面，没有 GameScene）
                try
                {
                    GameScene.Game?.ReceiveChat("客户端已更新，正在自动重启…", MessageType.Hint);
                }
                catch
                {
                }

                if (_autoRestartTimer != null)
                {
                    _autoRestartTimer.Stop();
                    _autoRestartTimer.Dispose();
                    _autoRestartTimer = null;
                }

                // 用 WinForms 定时器在主线程上延迟执行：既能让提示文字刷出来，也避免在
                // 网络处理线程里直接退出进程或创建 DX 控件。
                _autoRestartTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                _autoRestartTimer.Tick += delegate
                {
                    System.Windows.Forms.Timer timer = _autoRestartTimer;
                    _autoRestartTimer = null;

                    if (timer != null)
                    {
                        timer.Stop();
                        timer.Dispose();
                    }

                    if (ClientBoot.RestartToApplyUpdate())
                    {
                        SaveError("自动重启已启动，本进程退出以释放文件锁");
                        Environment.Exit(0);
                    }
                    else
                    {
                        SaveError("自动重启失败，回退为手动提示");
                        ShowUpgradeFinished();
                    }
                };
                _autoRestartTimer.Start();
            }
            catch (Exception ex)
            {
                SaveError("自动重启异常：" + ex.Message);
                ShowUpgradeFinished();
            }
        }

        private static void ShowUpgradeFinished()
        {
            try
            {
                // 与全客户端其它提示保持一致，使用游戏内自绘弹窗（DXMessageBox），
                // 不再调用 Windows 原生 MessageBox（白底系统框）。
                // ContinueUpgrade 由 CConnection.Process 在主线程调用，此处可直接创建控件。
                if (DXControl.ActiveScene == null) return;

                DXMessageBox.Show("客户端文件已全部更新完毕，请关闭游戏后重新打开（重开才会生效）。", "更新完成");
            }
            catch
            {
            }
        }

        public static void SaveChatLoop()
        {
            List<string> lines = new List<string>();
            while (true)
            {
                while (ChatLog.IsEmpty)
                    Thread.Sleep(1000);

                while (!ChatLog.IsEmpty)
                {
                    string line;

                    if (!ChatLog.TryDequeue(out line)) continue;

                    lines.Add(line);
                }

                try
                {
                    File.AppendAllLines(@".\Chat Logs.txt", lines);
                    lines.Clear();
                }
                catch
                {
                }
            }
        }

        private static long _lastFrameStamp;
        private static bool _timerPeriodSet;

        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint ms);

        public static void GameLoop()
        {
            if (!_timerPeriodSet)
            {
                _timerPeriodSet = true;
                try { timeBeginPeriod(1); } catch { }
            }

            long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();

            long t0 = frameStart;
            UpdateGame();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderGame();
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();

            // 3.0.0.161-C85：帧耗时打点（只统计，见 Diag.Perf）
            {
                double perTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                Client.Models.UserObject u = GameScene.Game == null ? null : GameScene.Game.User;
                bool moving = u != null && (u.CurrentAction == MirAction.Moving || u.CurrentAction == MirAction.Pushed);

                long last = _lastFrameStamp;
                _lastFrameStamp = frameStart;
                if (last != 0)
                    Diag.Perf.Interval((frameStart - last)*perTick);

                Diag.Perf.Frame((t1 - t0)*perTick, (t2 - t1)*perTick, moving);
            }

            // 3.0.0.162-C86：精确限帧。
            // 原来是 DateTime.Now 比较 + Thread.Sleep(3)：DateTime.Now 精度约 15.6ms，
            // Sleep(3) 实际也落到 15.6ms 节拍上，于是帧间隔在 0 / 15.6ms 之间来回跳，
            // 跑动时表现为周期性的"顿一下"。这里改成 Stopwatch 目标时刻 + 1ms 粒度睡眠 + 尾部短自旋。
            if (Config.LimitFPS)
            {
                double perTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                long target = frameStart + (long) (System.Diagnostics.Stopwatch.Frequency / 60.0);

                while (true)
                {
                    long now = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (now >= target) break;

                    double remain = (target - now)*perTick;
                    if (remain > 1.2)
                        Thread.Sleep(1);
                    else
                        Thread.SpinWait(120);
                }
            }
        }
        private static void UpdateGame()
        {
            Now = Time.Now;
            DXControl.ActiveScene?.OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, MouseLocation.X, MouseLocation.Y, 0));

            if (Time.Now >= _FPSTime)
            {
                _FPSTime = Time.Now.AddSeconds(1);
                FPSCount = FPSCounter;
                FPSCounter = 0;
                DPSCount = DPSCounter;
                DPSCounter = 0;
                DXManager.MemoryClear();
            }

            Connection?.Process();
          //  DXControl.ActiveScene?.Process();
            DXControl.ActiveScene?.Process();

            string debugText = $"FPS: {FPSCount}";

            if (DXControl.MouseControl != null)
                debugText += $", Mouse Control: {DXControl.MouseControl.GetType().Name}";

            if (DXControl.FocusControl != null)
                debugText += $", Focus Control: {DXControl.FocusControl.GetType().Name}";

            if (GameScene.Game != null)
            {
                if (DXControl.MouseControl is MapControl)
                    debugText += $", Co Ords: {GameScene.Game.MapControl.MapLocation}";

                debugText += $", Objects: {GameScene.Game.MapControl.Objects.Count}";

                if (MapObject.MouseObject != null)
                    debugText += $", Mouse Object: {MapObject.MouseObject.Name}";
            }
            debugText += $", DPS: {DPSCount}";


            DXControl.DebugLabel.Text = debugText;

            if (Connection != null)
            {
                const decimal KB = 1024;
                const decimal MB = KB*1024;

                string sent, received;


                if (Connection.TotalBytesSent > MB)
                    sent = $"{Connection.TotalBytesSent/MB:#,##0.0}MB";
                else if (Connection.TotalBytesSent > KB)
                    sent = $"{Connection.TotalBytesSent/KB:#,##0}KB";
                else
                    sent = $"{Connection.TotalBytesSent:#,##0}B";

                if (Connection.TotalBytesReceived > MB)
                    received = $"{Connection.TotalBytesReceived/MB:#,##0.0}MB";
                else if (Connection.TotalBytesReceived > KB)
                    received = $"{Connection.TotalBytesReceived/KB:#,##0}KB";
                else
                    received = $"{Connection.TotalBytesReceived:#,##0}B";

                DXControl.PingLabel.Text = $"Ping: {Connection.Ping}, Sent: {sent}, Received: {received}";
                DXControl.PingLabel.Location = new Point(DXControl.DebugLabel.DisplayArea.Right +5, DXControl.DebugLabel.DisplayArea.Y);
            }
            else
            {
                DXControl.PingLabel.Text = String.Empty;
            }


            if (DXControl.MouseControl != null && DXControl.ActiveScene != null)
            {
                DXControl.HintLabel.Text = DXControl.MouseControl.Hint;

                Point location = new Point(MouseLocation.X, MouseLocation.Y + 17);

                if (location.X + DXControl.HintLabel.Size.Width > DXControl.ActiveScene.Size.Width)
                    location.X = DXControl.ActiveScene.Size.Width - DXControl.HintLabel.Size.Width - 1;

                if (location.Y + DXControl.HintLabel.Size.Height > DXControl.ActiveScene.Size.Height)
                    location.Y = DXControl.ActiveScene.Size.Height - DXControl.HintLabel.Size.Height - 1;

                if (location.X < 0) location.X = 0;
                if (location.Y < 0) location.Y = 0;
                
                DXControl.HintLabel.Location = location;
            }
            else
            {
                DXControl.HintLabel.Text = null;
            }
        }
        private static void RenderGame()
        {
            try
            {
                if (Target.ClientSize.Width == 0 || Target.ClientSize.Height == 0)
                {
                    Thread.Sleep(1);
                    return;
                }

                if (DXManager.DeviceLost)
                {
                    DXManager.AttemptReset();
                    Thread.Sleep(1);
                    return;
                }

                DXManager.Device.Clear(ClearFlags.Target, Color.Black, 1, 0);
                DXManager.Device.BeginScene();
                DXManager.Sprite.Begin(SpriteFlags.AlphaBlend);
                
                DXControl.ActiveScene?.Draw();
                
                DXManager.Sprite.End();
                DXManager.Device.EndScene();

                DXManager.Device.Present();
                FPSCounter++;
            }
            catch (Direct3D9Exception)
            {
                DXManager.DeviceLost = true;
            }
            catch (Exception ex)
            {
                SaveError(ex.ToString());

                DXManager.AttemptRecovery();
            }
        }

        public static void ReturnToLogin()
        {
            if (DXControl.ActiveScene is LoginScene) return; // handle ?

            DXControl.ActiveScene.Dispose();
            DXSoundManager.StopAllSounds();
            DXControl.ActiveScene = new LoginScene(Config.GameSize);

            BlockList = new List<ClientBlockInfo>();
        }

        public static void LoadDatabase()
        {
            if (LoadingDb) return;

            LoadingDb = true;

            Task.Run(() =>
            {
                Session = new Session(SessionMode.Users, @".\Data\");

                Globals.ItemInfoList = Session.GetCollection<ItemInfo>();
                Globals.MagicInfoList = Session.GetCollection<MagicInfo>();
                Globals.MapInfoList = Session.GetCollection<MapInfo>();
                Globals.NPCPageList = Session.GetCollection<NPCPage>();
                Globals.MonsterInfoList = Session.GetCollection<MonsterInfo>();
                Globals.StoreInfoList = Session.GetCollection<StoreInfo>();
                Globals.NPCInfoList = Session.GetCollection<NPCInfo>();
                Globals.MovementInfoList = Session.GetCollection<MovementInfo>();
                Globals.QuestInfoList = Session.GetCollection<QuestInfo>();
                Globals.QuestTaskList = Session.GetCollection<QuestTask>();
                Globals.CompanionInfoList = Session.GetCollection<CompanionInfo>();
                Globals.CompanionLevelInfoList = Session.GetCollection<CompanionLevelInfo>();
                
                KeyBinds = Session.GetCollection<KeyBindInfo>();
                WindowSettings = Session.GetCollection<WindowSetting>();
                CastleInfoList = Session.GetCollection<CastleInfo>();

                Globals.GoldInfo = Globals.ItemInfoList.Binding.FirstOrDefault(x => x.Effect == ItemEffect.Gold);

                CheckKeyBinds();

                Loaded = true;
                LoadingDb = false;
                Session.BackUpSpace = TimeSpan.MaxValue;
            });
        }

        public static IEnumerable<KeyBindAction> GetKeyAction(Keys key)
        {
            if (!Loaded) yield break;

            switch (key)
            {
                case Keys.NumPad0:
                    key = Keys.D0;
                    break;
                case Keys.NumPad1:
                    key = Keys.D1;
                    break;
                case Keys.NumPad2:
                    key = Keys.D2;
                    break;
                case Keys.NumPad3:
                    key = Keys.D3;
                    break;
                case Keys.NumPad4:
                    key = Keys.D4;
                    break;
                case Keys.NumPad5:
                    key = Keys.D5;
                    break;
                case Keys.NumPad6:
                    key = Keys.D6;
                    break;
                case Keys.NumPad7:
                    key = Keys.D7;
                    break;
                case Keys.NumPad8:
                    key = Keys.D8;
                    break;
                case Keys.NumPad9:
                    key = Keys.D9;
                    break;
            }

            foreach (KeyBindInfo bind in KeyBinds.Binding)
            {
                if ((bind.Control1 == Ctrl && bind.Alt1 == Alt && bind.Shift1 == Shift && bind.Key1 == key) ||
                    (bind.Control2 == Ctrl && bind.Alt2 == Alt && bind.Shift2 == Shift && bind.Key2 == key))
                    yield return bind.Action;
            }
        }

        public static void FillStorage(List<ClientUserItem> items, bool observer)
        {
            Storage = new ClientUserItem[1000];

            if (!observer)
                MainStorage = Storage;


            foreach (ClientUserItem item in items)
                Storage[item.Slot] = item;
        }
        public static void Enqueue(Packet packet)
        {
            Connection?.Enqueue(packet);
        }

        public static void ResetKeyBinds()
        {
            for (int i = KeyBinds.Count - 1; i >= 0; i--)
                KeyBinds[i].Delete();

            CheckKeyBinds();
        }
        public static void CheckKeyBinds()
        {
            foreach (KeyBindAction action in Enum.GetValues(typeof(KeyBindAction)).Cast<KeyBindAction>())
            {
                switch (action)
                {
                    case KeyBindAction.None:
                        break;
                    default:
                        if (KeyBinds.Binding.Any(x => x.Action == action)) continue;

                        ResetKeyBind(action);
                        break;
                }
            }
        }

        public static void ResetKeyBind(KeyBindAction action)
        {
            KeyBindInfo bind = KeyBinds.CreateNewObject();
            bind.Action = action;

            switch (action)
            {
                case KeyBindAction.ConfigWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.O;
                    break;
                case KeyBindAction.CharacterWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.Q;
                    break;
                case KeyBindAction.InventoryWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.W;
                    break;
                case KeyBindAction.MagicWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.E;
                    break;
                case KeyBindAction.MagicBarWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.E;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.RankingWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.R;
                    break;
                case KeyBindAction.GameStoreWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.Y;
                    break;
                case KeyBindAction.CompanionWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.U;
                    break;
                case KeyBindAction.GroupWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.P;
                    break;
                case KeyBindAction.AutoPotionWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.A;
                    break;
                case KeyBindAction.StorageWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.S;
                    break;
                case KeyBindAction.BlockListWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.F;
                    break;
                case KeyBindAction.GuildWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.G;
                    break;
                case KeyBindAction.QuestLogWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.J;
                    break;
                case KeyBindAction.QuestTrackerWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.L;
                    break;
                case KeyBindAction.BeltWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.Z;
                    break;
                case KeyBindAction.MarketPlaceWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.C;
                    break;
                case KeyBindAction.MapMiniWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.V;
                    break;
                case KeyBindAction.MapBigWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.B;
                    break;
                case KeyBindAction.MailBoxWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.Oemcomma;
                    break;
                case KeyBindAction.MailSendWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.OemPeriod;
                    break;
                case KeyBindAction.ChatOptionsWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.O;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ExitGameWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.Q;
                    bind.Alt1 = true;
                    bind.Key2 = Keys.X;
                    bind.Alt2 = true;
                    break;
                case KeyBindAction.ChangeAttackMode:
                    bind.Category = "功能";
                    bind.Key1 = Keys.H;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ChangePetMode:
                    bind.Category = "功能";
                    bind.Key1 = Keys.A;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.GroupAllowSwitch:
                    bind.Category = "功能";
                    bind.Key1 = Keys.P;
                    bind.Alt1 = true;
                    break;
                case KeyBindAction.GroupTarget:
                    bind.Category = "功能";
                    bind.Key1 = Keys.G;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.TradeRequest:
                    bind.Category = "功能";
                    bind.Key1 = Keys.T;
                    break;
                case KeyBindAction.TradeAllowSwitch:
                    bind.Category = "功能";
                    bind.Key1 = Keys.T;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.MountToggle:
                    bind.Category = "功能";
                    bind.Key1 = Keys.M;
                    break;
                case KeyBindAction.AutoRunToggle:
                    bind.Category = "功能";
                    bind.Key1 = Keys.D;
                    break;
                case KeyBindAction.ChangeChatMode:
                    bind.Category = "功能";
                    bind.Key1 = Keys.K;
                    break;
                case KeyBindAction.ItemPickUp:
                    bind.Category = "物品";
                    bind.Key1 = Keys.Tab;
                    break;
                case KeyBindAction.PartnerTeleport:
                    bind.Category = "物品";
                    bind.Key1 = Keys.Z;
                    bind.Shift1 = true;
                    break;
                case KeyBindAction.ToggleItemLock:
                    bind.Category = "物品";
                    bind.Key1 = Keys.Scroll;
                    break;
                case KeyBindAction.UseBelt01:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D1;
                    bind.Key2 = Keys.D1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt02:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D2;
                    bind.Key2 = Keys.D2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt03:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D3;
                    bind.Key2 = Keys.D3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt04:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D4;
                    bind.Key2 = Keys.D4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt05:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D5;
                    bind.Key2 = Keys.D5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt06:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D6;
                    bind.Key2 = Keys.D6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt07:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D7;
                    bind.Key2 = Keys.D7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt08:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D8;
                    bind.Key2 = Keys.D8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt09:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D9;
                    bind.Key2 = Keys.D9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt10:
                    bind.Category = "物品";
                    bind.Key1 = Keys.D0;
                    bind.Key2 = Keys.D0;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellSet01:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F1;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet02:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F2;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet03:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F3;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet04:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F4;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellUse01:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F1;
                    bind.Key2 = Keys.F1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse02:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F2;
                    bind.Key2 = Keys.F2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse03:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F3;
                    bind.Key2 = Keys.F3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse04:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F4;
                    bind.Key2 = Keys.F4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse05:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F5;
                    bind.Key2 = Keys.F5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse06:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F6;
                    bind.Key2 = Keys.F6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse07:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F7;
                    bind.Key2 = Keys.F7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse08:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F8;
                    bind.Key2 = Keys.F8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse09:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F9;
                    bind.Key2 = Keys.F9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse10:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F10;
                    bind.Key2 = Keys.F10;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse11:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F11;
                    bind.Key2 = Keys.F11;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse12:
                    bind.Category = "技能";
                    bind.Key1 = Keys.F12;
                    bind.Key2 = Keys.F12;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse13:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse14:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse15:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse16:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse17:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse18:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse19:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse20:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse21:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse22:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse23:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.SpellUse24:
                    bind.Category = "技能";
                    break;
                case KeyBindAction.FortuneWindow:
                    bind.Category = "窗口";
                    bind.Key1 = Keys.W;
                    bind.Control1 = true;
                    break;
            }
        }

        public static float FontSize(float size)
        {
            return (size - Config.FontSizeMod) * (96F / DXManager.Graphics.DpiX);
        }

        public static int ErrorCount;
        private static string LastError;
        /// <summary>
        /// 3.0.0.243-C205：器魄排查用的临时日志，直接写 soul_debug.txt（不经过 Errors 的节流/去重）。
        /// 排查完可以留着，体积很小。
        /// </summary>
        public static void SoulLog(string text)
        {
            try
            {
                File.AppendAllText(@".\soul_debug.txt",
                    $"[{DateTime.Now:MM-dd HH:mm:ss}] {text}\r\n", Encoding.UTF8);
            }
            catch
            {
                // 日志失败不影响游戏
            }
        }

        public static void SaveError(string ex)
        {
            try
            {
                if (++ErrorCount > 200 || String.Compare(ex, LastError, StringComparison.OrdinalIgnoreCase) == 0) return;

                const string LogPath = @".\Errors\";

                var now = DateTime.Now.ToLocalTime();

                LastError = $"[{now.Year}-{now.Month}-{now.Day}-{now.Hour}:{now.Minute}:{now.Second}:{now.Millisecond}] {ex}";

                if (!Directory.Exists(LogPath))
                    Directory.CreateDirectory(LogPath);

                File.AppendAllText($"{LogPath}{now.Year}-{now.Month}-{now.Day}.txt", LastError + Environment.NewLine);
            }
            catch
            { }
        }

        public static void Unload()
        {
            CConnection con = Connection;
            Connection = null;

            if (con != null)
            {
                SafeDisconnected = false;
                con.TrySendDisconnect(new Disconnect() { Reason = DisconnectReason.Unknown });
                DateTime timeout = DateTime.Now.AddSeconds(2);

                while (DateTime.Now < timeout && !SafeDisconnected) { Thread.Sleep(300); }

                try { con.Disconnect(); }
                catch { }
            }

        }
        public static KeyBindInfo GetKeyBind(KeyBindAction action)
        {
            return KeyBinds.Binding.FirstOrDefault(x => x.Action == action);
        }
        public static string GetText(Keys key)
        {
            switch (key)
            {
                case Keys.None:
                    return string.Empty;
                case Keys.Back:
                    return "Backspace";
                case Keys.Capital:
                    return "Cap Lock";
                case Keys.Scroll:
                    return "Scroll Lock";
                case Keys.NumLock:
                    return "Num Lock";
                case Keys.Prior:
                    return "Page Up";
                case Keys.Next:
                    return "Page Down";
                case Keys.Multiply:
                    return "Num Pad *";
                case Keys.Add:
                    return "Num Pad +";
                case Keys.Subtract:
                    return "Num Pad -";
                case Keys.Decimal:
                    return "Num Pad .";
                case Keys.Divide:
                    return "Num Pad /";
                case Keys.OemSemicolon:
                    return ";";
                case Keys.Oemplus:
                    return "=";
                case Keys.Oemcomma:
                    return ",";
                case Keys.OemMinus:
                    return "-";
                case Keys.OemPeriod:
                    return ".";
                case Keys.OemQuestion:
                    return "/";
                case Keys.Oemtilde:
                    return "'";
                case Keys.OemOpenBrackets:
                    return "[";
                case Keys.OemCloseBrackets:
                    return "]";
                case Keys.OemQuotes:
                    return "#";
                case Keys.Oem8:
                    return "`";
                case Keys.OemBackslash:
                    return "\\";
                case Keys.D1:
                    return "1";
                case Keys.D2:
                    return "2";
                case Keys.D3:
                    return "3";
                case Keys.D4:
                    return "4";
                case Keys.D5:
                    return "5";
                case Keys.D6:
                    return "6";
                case Keys.D7:
                    return "7";
                case Keys.D8:
                    return "8";
                case Keys.D9:
                    return "9";
                case Keys.D0:
                    return "0";
                default:
                    return key.ToString();
            }
        }
        public static string GetDirName(Point User, Point Item)
        {
            return Item.X >= User.X ? (Item.X != User.X ? (Item.Y >= User.Y ? (Item.Y != User.Y ? "右下↘" : "正右→") : "右上↗") : (Item.Y >= User.Y ? (Item.Y != User.Y ? "正下↓" : "脚下\x3289") : "正上↑")) : (Item.Y >= User.Y ? (Item.Y != User.Y ? "左下↙" : "正左←") : "左上↖");
        }
        public static int GetWeaponLimitLevel(Rarity r)
        {
            return WeaponRefineLevelLimit - (Rarity.Elite - r) * WeaponRefineRarityStep;
        }
        public static bool NeedAmulet(MagicInfo info)
        {
            switch (info.Magic)
            {
                case MagicType.ExplosiveTalisman:
                case MagicType.EvilSlayer:
                case MagicType.Invisibility:
                case MagicType.MagicResistance:
                case MagicType.MassInvisibility:
                case MagicType.Resilience:
                case MagicType.GreaterEvilSlayer:
                case MagicType.TrapOctagon:
                case MagicType.ElementalSuperiority:
                case MagicType.BloodLust:
                case MagicType.Resurrection:
                case MagicType.Purification:
                case MagicType.Transparency:
                case MagicType.CelestialLight:
                case MagicType.ImprovedExplosiveTalisman:
                case MagicType.SummonSkeleton:
                case MagicType.SummonShinsu:
                case MagicType.SummonJinSkeleton:
                case MagicType.StrengthOfFaith:
                case MagicType.SummonDemonicCreature:
                case MagicType.DemonExplosion:
                case MagicType.SummonPuppet:
                    return true;

            }

            return false;
        }
    }
}
