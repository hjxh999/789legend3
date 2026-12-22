using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Scenes;
using Library;
using SlimDX.Windows;

namespace Client
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // ① 自举第一步：本程序内嵌了运行库（Library.dll / SlimDX / DirectX / Squish）。
            //    目录里缺哪个就先释放哪个——只有先有 Library.dll，下面一行才 JIT 得起来。
            //    注意：本方法体内不得出现任何 Library 命名空间的类型或局部变量，
            //    否则 CLR 会在 JIT Main 时就去加载 Library.dll，文件不在就 FileNotFoundException。
            Bootstrap.Prepare();

            // ② 本程序还内嵌了 Updater。目录里没有 Updater.exe 就先释放出来；
            //    只要出现这种情况，或自身/Library.dll 有待替换的新版本（含 C216 的版本自检），
            //    就把控制权交给 Updater（只有它在 Launcher 尚未启动时改得动 Launcher.exe 和 Library.dll），本进程退出。
            bool updaterChanged = ClientBoot.EnsureUpdater();

            if (updaterChanged || Bootstrap.NeedsRestart || ClientBoot.NeedsSelfReplace())
            {
                ClientBoot.StartUpdaterAndExit();
                return;
            }

            // ③ 把上一轮下载的 *.new 顶替正式文件（此时 Data\*.Zl 尚未被打开，可安全替换）
            ClientBoot.ApplyPendingUpdates();

            // ③.1 桌面缺「789传奇3」快捷方式时补一个；已有则不动
            Bootstrap.EnsureDesktopShortcut();

            // ④ 3.0.0.53 起：启动阶段不再做任何完整性询问、不再另开裸连接下载。
            //    比对与补齐改到登录界面握手完成后后台静默进行（CConnection.Process(G.Connected)
            //    里调 FullCheck.AutoRequest），玩家点开就是登录器，不会先被弹框拦住。

            // ⑤ 以上都过了才进正常的渲染流程（从这里开始才真正依赖 Library 里的类型）
            Run(args);
        }

        private static void Run(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            foreach (KeyValuePair<LibraryFile, string> pair in Libraries.LibraryList)
            {
                if (!File.Exists(@".\" + pair.Value)) continue;

                CEnvir.LibraryList[pair.Key] = new MirLibrary(@".\" + pair.Value);
            }


            ConfigReader.Load();

            CEnvir.SaveError($"命令行：{string.Join(" ", args)}");

            //解析命令行参数
            if (args.Length > 1)
            {
                string[] parts;

                foreach(var arg in args)
                {
                    if (string.IsNullOrEmpty(arg) || arg[0] != '-') continue;

                    parts = arg.Split(':');

                    switch(parts[0])
                    {
                        case "-QuickGame":
                            CEnvir.IsQuickGame = true;
                            break;
                        case "-Host":
                            if (parts.Length > 1)
                                Config.IPAddress = parts[1];
                            break;
                        case "-Port":
                            if (parts.Length > 1 && int.TryParse(parts[1], out int port))
                                Config.Port = port;
                            break;
                        case "-Ipv4":
                            if (parts.Length > 1 && bool.TryParse(parts[1], out bool ipv4))
                                Config.Ipv4 = ipv4;
                            break;
                        case "-FullScreen":
                            if (parts.Length > 1 && bool.TryParse(parts[1], out bool fs))
                                Config.FullScreen = fs;
                            break;
                        case "-GameSize":
                            if (parts.Length > 1)
                            {
                                string[] tmps = parts[1].Split('x');
                                if (tmps.Length != 2 || !int.TryParse(tmps[0], out int width) || !int.TryParse(tmps[1], out int height))
                                    continue;

                                Config.GameSize = new Size(width, height);
                            }
                            break;
                        case "-Account":
                            if (parts.Length < 2) continue;
                            Config.RememberedEMail = parts[1];

                            break;
                        case "-Remember":
                            if (parts.Length < 2 || !bool.TryParse(parts[1], out bool r)) continue;
                            Config.RememberDetails = r;
                            break;
                        case "-Password":
                            if (parts.Length < 2) continue;

                            Config.RememberedPassword = parts[1];
                            break;
                        case "-SelectChar":
                            if (parts.Length < 2 || !int.TryParse(parts[1], out int index)) continue;
                            CEnvir.QuickSelectCharacter = index;
                            
                            break;
                        case "-LauncherHash":
                            if (parts.Length < 2) continue;
                            CEnvir.LauncherHash = parts[1];
                            break;
                    }
                }
            }

            CEnvir.Target = new TargetForm();
            CEnvir.Target.ClientSize = Config.GameSize;
            CEnvir.Target.Location = new Point(0, 0);

            // 3.0.0.137：系统 DPI 缩放（本机 125%）会把窗口客户区缩到配置分辨率的 80%
            // （1440×900 实际只得到 1152×720）。后缓冲按客户区创建，而场景与地图仍按配置分辨率布局，
            // 超出的右侧 288px、下方 180px 永远画不到 —— 就是右边和下边那两条大黑边。
            // 这里以窗口真实客户区回写分辨率，保证「绘制坐标系 == 后缓冲 == 客户区」三者严格一致。
            Size configGameSize = Config.GameSize;
            Config.GameSize = CEnvir.Target.ClientSize;

            DXManager.Create();
            DXSoundManager.Create();
            
            DXControl.ActiveScene = new LoginScene(Config.GameSize);

            try { MessagePump.Run(CEnvir.Target, CEnvir.GameLoop); }
            catch(Exception ex)
            {
                CEnvir.SaveError(ex.Message);
                CEnvir.SaveError(ex.StackTrace);
            }

            DXControl.ActiveScene?.Dispose();

            if (!Config.RememberDetails) Config.RememberedPassword = "";
            Config.GameSize = configGameSize; // 还原配置，避免把 DPI 修正后的尺寸写进 Legend.ini
            ConfigReader.Save();

            CEnvir.Session?.Save(true);
            CEnvir.Unload();
            DXManager.Unload();
            DXSoundManager.Unload();
        }
    }
}
