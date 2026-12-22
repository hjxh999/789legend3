using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;
using Client.Envir;
using Library;
using Library.Network;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client
{
    /// <summary>
    /// 全量客户端下载。
    ///
    /// 背景：目录里资源缺失（换机、误删、杀软清理）时，增量更新救不了——因为它只补"清单里那 6 个文件"。
    /// 这里把服务器上的整包分卷（ClientFull.zip.part1 / part2）拉下来，拼回一个 zip 再解压到客户端目录。
    ///
    /// 入口在 Program.Main 里、进入任何渲染场景之前，所以不依赖 Data 里的任何美术资源。
    /// </summary>
    internal static class FullClient
    {
        /// <summary>服务端 datas/Database 下的分卷（登记在 ClientFiles.txt 里才允许下发）</summary>
        public static readonly string[] PartKeys = { "./ClientFull.zip.part1", "./ClientFull.zip.part2" };

        private static readonly string LogName = "fullclient.txt";

        /// <summary>是否正在全量下载（供 CConnection 分流数据包）</summary>
        public static bool Downloading { get; private set; }

        /// <summary>判断某个清单条目是不是整包分卷。增量更新必须无视它们。</summary>
        public static bool IsPackPart(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;

            for (int i = 0; i < PartKeys.Length; i++)
                if (string.Equals(key, PartKeys[i], StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private static string _dir;
        private static CConnection _conn;
        private static int _emptyRetry;
        private static DownloadForm _form;

        // ── 3.0.0.52 拉模式状态：客户端一次只要一块，收齐再要下一块 ──
        private enum SyncMode { None, Pack, Files }

        private static SyncMode _mode;
        private static readonly Dictionary<string, int> _sizes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static List<string> _queue = new List<string>();
        private static int _queueIndex;

        private static string _curKey;
        private static long _curTotal;
        private static long _curOffset;
        private static FileStream _curStream;
        private static DateTime _lastChunkAt;
        private static int _retry;

        private static long _allTotal;
        private static long _allDone;

        private static string _zipPath;
        private static bool _stopped;
        private static int _errStreak;

        /// <summary>差异总量超过 2 GB，或差异文件超过 300 个，才值得重下整包；否则只补差异文件</summary>
        public const long FullPackByteThreshold = 2L * 1024 * 1024 * 1024;
        public const int FullPackFileThreshold = 300;

        /// <summary>多少秒没收到块就重发同一个 offset（一问一答，不会静默到被服务端判掉线）</summary>
        private const int ChunkTimeoutSeconds = 15;
        private const int ChunkMaxRetry = 5;

        // ─────────────────────────────────────────────────────────────
        // 入口一：启动自检（唯一判定口径）
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 启动自检（3.0.0.53 起停用，不再由 Program.Main 调用）。
        /// 当初的问题是：它在渲染流程之前弹窗，玩家点一下客户端就被拦住，
        /// 而且它另开一条没握手的 TCP，服务端 Stage 永远停在 None，容易卡在“请求清单”。
        /// 现在改为登录握手完成后 FullCheck.AutoRequest() 静默比对，这里只保留给手工排查用。
        /// </summary>
        public static void BootCheck()
        {
            try { _dir = AppDomain.CurrentDomain.BaseDirectory; }
            catch { return; }

            ClientIntegrity.Report rep;

            try { rep = ClientIntegrity.Verify(_dir); }
            catch (Exception ex)
            {
                Log("启动自检异常，跳过：" + ex.Message);
                return;
            }

            ClientIntegrity.LogReport(_dir, rep);

            if (!rep.Broken) return;

            string detail = rep.Summary();
            if (rep.Details.Count > 0) detail += "\n\n" + string.Join("\n", rep.Details.ToArray());

            bool force = false;
            try { force = File.Exists(Path.Combine(_dir, "fullclient.force")); }
            catch { }

            if (!force)
            {
                DialogResult answer = MessageBox.Show(
                    "本地客户端的游戏资源文件不完整或已损坏：\n\n" + detail + "\n\n" +
                    "现在会连服务器逐项比对，只补真正不一致的文件；\n" +
                    "只有差异总量超过 2 GB（或差异文件超过 300 个）时，才会改下整包（2 个分卷，约 2.4 GB）。\n\n" +
                    "是否现在比对并修复？（期间请不要关闭窗口）",
                    "789传奇3 — 客户端资源校验",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1);

                if (answer != DialogResult.Yes)
                {
                    Log("用户在启动自检中选择了稍后处理，本次继续启动。");
                    return;
                }
            }
            else
            {
                Log("检测到 fullclient.force，跳过询问直接比对补齐。");
            }

            Run();
        }

        // ─────────────────────────────────────────────────────────────
        // 入口二：设置页手动触发（差异超阈值时由 FullCheck 调进来）
        // ─────────────────────────────────────────────────────────────

        public static void RunManual()
        {
            if (Downloading) return;

            Log("设置页手动触发全量包下载");
            Run();
        }

        private static void Run()
        {
            if (CEnvir.Connection == null || !CEnvir.Connection.ServerConnected)
            {
                MessageBox.Show("与服务器的连接已断开，请重新打开登录器后再试。",
                    "789传奇3 — 客户端更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 3.0.0.53：直接复用登录器已握手的连接，不再另开一条裸 TCP。
            // 裸连接没有走完版本握手，服务端 Stage 一直停在 None，请求清单极易石沉大海
            //（就是“卡在正在请求全量清单”那一次的根因）。
            Downloading = true;
            _conn = CEnvir.Connection;

            _form = new DownloadForm();
            _form.Shown += (o, e) => StartRequest();
            Application.Run(_form);

            Downloading = false;
        }

        private static void StartRequest()
        {
            try
            {
                Log("复用登录连接，请求全量清单（拉模式）");

                _form.SetStatus("已连接服务器，正在请求全量清单 …");
                _conn.Enqueue(new C.ClientFullCheck());

                _form.BeginTick();
            }
            catch (Exception ex)
            {
                Fail("请求清单失败：" + ex.Message);
            }
        }

        /// <summary>由 DownloadForm 的定时器驱动</summary>
        public static void Tick()
        {
            try
            {
                _conn?.FullClientKeepAlive();
                _conn?.Process();
                _errStreak = 0;
                _form?.Heartbeat();

                // 拉模式看门狗：超时没收到块就重发同一个 offset，绝不干等
                if (_curKey != null && _curStream != null &&
                    (DateTime.Now - _lastChunkAt).TotalSeconds >= ChunkTimeoutSeconds)
                {
                    if (_retry >= ChunkMaxRetry)
                    {
                        Fail("下载中断：连续 " + (ChunkTimeoutSeconds * ChunkMaxRetry) +
                             " 秒没有收到数据。\n请检查网络后重新打开登录器，会从已下载部分继续。");
                        return;
                    }

                    _retry++;
                    Log("等待数据超时，重发请求 " + _curKey + " @" + _curOffset + "（第 " + _retry + " 次）");
                    RequestChunkNow();
                }
            }
            catch (Exception ex)
            {
                // 下载模式没有登录场景、没有 CEnvir 全套初始化，偶尔会收到一条处理不了的包。
                _errStreak++;

                Log("通信异常（第 " + _errStreak + " 次）：" + ex);

                if (_errStreak > 200) Fail("通信异常过多，已停止：" + ex.Message);
            }
        }

        /// <summary>连接断了：交给这里统一收尾，避免走到会崩的弹框路径</summary>
        public static void OnConnectionLost()
        {
            if (_stopped) return;

            Fail("与服务器的连接已断开，请检查网络后重新打开登录器。");
        }

        // ─────────────────────────────────────────────────────────────
        // 清单 → 比对 → 分流
        // ─────────────────────────────────────────────────────────────

        /// <summary>收到服务端全量清单：交给后台比对，再由阈值决定走整包还是逐文件</summary>
        public static void OnFullList(S.ClientFullHash p)
        {
            List<ClientUpgradeItem> list = p?.ClientFileHash;

            if (list == null || list.Count == 0)
            {
                // 3.0.0.53：服务端清单是异步/启动期生成的，可能我们问得太早。
                // 原来这里直接判失败，用户看到的就是“卡一下然后报错”。改成静默重试 1 分钟。
                if (_emptyRetry++ < 20)
                {
                    Log("服务端清单尚未就绪，3 秒后重试（第 " + _emptyRetry + " 次）");
                    _form?.SetStatus("服务端正在生成全量清单，稍候自动重试 …");

                    try
                    {
                        new System.Threading.Timer(delegate
                        {
                            try { _conn?.Enqueue(new C.ClientFullCheck()); }
                            catch { }
                        }, null, 3000, System.Threading.Timeout.Infinite);
                    }
                    catch { }

                    return;
                }

                Fail("服务端还没有准备全量客户端目录（datas/ClientRoot）。\n请联系管理员。");
                return;
            }

            _sizes.Clear();

            foreach (ClientUpgradeItem item in list)
                if (item != null && !string.IsNullOrEmpty(item.Key) && !_sizes.ContainsKey(item.Key))
                    _sizes[item.Key] = item.Size;

            Log("收到全量清单 " + list.Count + " 项：" + (p.RootTag ?? ""));

            List<ClientUpgradeItem> snapshot = list;

            Thread thread = new Thread(delegate () { CompareAndPlan(snapshot); });
            thread.IsBackground = true;
            thread.Name = "ClientSyncCompare";
            thread.Start();
        }

        private static void CompareAndPlan(List<ClientUpgradeItem> list)
        {
            try
            {
                List<string> keys = new List<string>();
                long diffBytes;
                int same, skipped;

                FullCheck.CompareFiles(_dir, list, keys, out diffBytes, out same, out skipped,
                    delegate (int pct, string st) { _form?.SetStatus(st + "  " + pct + "%"); });

                Log("比对结束：一致 " + same + "，差异 " + keys.Count + " 个 / " + Format(diffBytes) + "，跳过 " + skipped);

                if (keys.Count == 0)
                {
                    FinishNothingToDo();
                    return;
                }

                bool pack = diffBytes > FullPackByteThreshold || keys.Count > FullPackFileThreshold;

                PlanAndStart(keys, diffBytes, pack);
            }
            catch (Exception ex)
            {
                Fail("比对失败：" + ex.Message);
            }
        }

        private static void PlanAndStart(List<string> keys, long diffBytes, bool pack)
        {
            Action start = delegate ()
            {
                try
                {
                    if (pack)
                    {
                        _mode = SyncMode.Pack;
                        _queue = new List<string>(PartKeys);
                        _allTotal = 0;

                        foreach (string k in PartKeys)
                        {
                            int sz;
                            if (_sizes.TryGetValue(k, out sz)) _allTotal += sz;
                        }

                        if (_allTotal <= 0)
                        {
                            Fail("服务器上没有找到完整客户端包（ClientFull.zip.part*）。\n请联系管理员确认已上传。");
                            return;
                        }

                        Log("差异 " + keys.Count + " 个 / " + Format(diffBytes) + "，超过阈值，改下整包分卷（" + Format(_allTotal) + "）");
                        _form.SetStatus("差异过大，开始下载完整客户端（2 个分卷，共 " + Format(_allTotal) + "）…");
                    }
                    else
                    {
                        _mode = SyncMode.Files;
                        _queue = keys;
                        _allTotal = diffBytes;

                        Log("差异 " + keys.Count + " 个文件 / " + Format(diffBytes) + "，按清单逐个补齐");
                        _form.SetStatus("开始下载 " + keys.Count + " 个差异文件（" + Format(diffBytes) + "）…");
                    }

                    _queueIndex = 0;
                    _allDone = 0;
                    _form.SetProgress(0, _allTotal <= 0 ? 1 : _allTotal);

                    BeginNext();
                }
                catch (Exception ex)
                {
                    Fail("准备下载失败：" + ex.Message);
                }
            };

            if (_form != null && _form.InvokeRequired) _form.BeginInvoke(start);
            else start();
        }

        // ─────────────────────────────────────────────────────────────
        // 拉模式：请求一块 → 写一块 → 要下一块
        // ─────────────────────────────────────────────────────────────

        private static void BeginNext()
        {
            if (_queueIndex >= _queue.Count)
            {
                if (_mode == SyncMode.Pack) OnAllPartsDone();
                else OnFilesDone();
                return;
            }

            _curKey = _queue[_queueIndex];

            int size;
            _curTotal = _sizes.TryGetValue(_curKey, out size) ? size : 0;

            string rel = _curKey.Replace("./", "").Replace('/', '\\');
            string path = Path.Combine(_dir, rel);

            // 逐文件同步统一写 .new，由下次启动的落地逻辑替换；整包分卷直接写临时分卷文件
            if (_mode == SyncMode.Files) path += ".new";

            try
            {
                string parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
            }
            catch { }

            try { _curStream?.Dispose(); } catch { }
            _curStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

            _curOffset = 0;
            _retry = 0;
            _lastChunkAt = DateTime.Now;

            _form.SetStatus((_mode == SyncMode.Pack ? "正在下载第 " + (_queueIndex + 1) + " / " + _queue.Count + " 个分卷：" : "正在下载 ") +
                            _curKey + "  " + Format(_allDone) + " / " + Format(_allTotal));

            RequestChunkNow();
        }

        private static void RequestChunkNow()
        {
            if (_conn == null || _curKey == null) return;

            _lastChunkAt = DateTime.Now;
            _conn.Enqueue(new C.ClientChunk { FileKey = _curKey, StartIndex = (int)_curOffset });
        }

        /// <summary>收到一个数据块</summary>
        public static void OnChunk(string file, int totalSize, int startIndex, byte[] datas)
        {
            try
            {
                if (_curKey == null || !string.Equals(file, _curKey, StringComparison.OrdinalIgnoreCase)) return;

                if (datas == null || datas.Length == 0 || totalSize <= 0)
                {
                    if (_retry < 2)
                    {
                        _retry++;
                        RequestChunkNow();
                        return;
                    }

                    Fail("服务器返回该文件不可用：" + file);
                    return;
                }

                if (_curTotal <= 0) _curTotal = totalSize;

                if (startIndex != _curOffset)
                {
                    // offset 对不上（重发/乱序）：丢掉这块，按自己的 offset 重新要
                    Log("块序号不符：收到 " + startIndex + "，期望 " + _curOffset + "，重发请求");
                    RequestChunkNow();
                    return;
                }

                _curStream.Write(datas, 0, datas.Length);
                _curStream.Flush();

                _curOffset += datas.Length;
                _allDone += datas.Length;
                _retry = 0;
                _lastChunkAt = DateTime.Now;

                _form.SetProgress(_allDone, _allTotal <= 0 ? 1 : _allTotal);
                _form.SetStatus((_mode == SyncMode.Pack ? "正在下载第 " + (_queueIndex + 1) + " / " + _queue.Count + " 个分卷：" : "正在下载 ") +
                                _curKey + "  " + Format(_curOffset) + " / " + Format(_curTotal));

                if (_curOffset >= _curTotal)
                {
                    _curStream.Dispose();
                    _curStream = null;

                    Log("文件完成 " + _curKey + "（" + _curTotal + " 字节）");

                    _queueIndex++;
                    _curKey = null;
                    BeginNext();
                    return;
                }

                RequestChunkNow();
            }
            catch (Exception ex)
            {
                Fail("写入文件失败：" + ex.Message);
            }
        }

        /// <summary>逐文件同步完成：非占用文件直接替换，占用文件登记给下次启动落地</summary>
        private static void OnFilesDone()
        {
            try
            {
                List<string> deferred = new List<string>();

                foreach (string key in _queue)
                {
                    string rel = key.Replace("./", "").Replace('/', '\\');

                    if (IsRunningFile(rel))
                    {
                        deferred.Add(rel);
                        continue;
                    }

                    string target = Path.Combine(_dir, rel);
                    string temp = target + ".new";

                    try
                    {
                        if (File.Exists(temp))
                        {
                            if (File.Exists(target)) File.Delete(target);
                            File.Move(temp, target);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("直接替换失败，改登记延后：" + rel + " " + ex.Message);
                        deferred.Add(rel);
                    }
                }

                if (deferred.Count > 0) WriteManifest(deferred);

                Log("差异文件同步完成：" + _queue.Count + " 个，延后替换 " + deferred.Count + " 个");

                _form.SetStatus("更新完成，正在重启客户端 …");
                _form.SetProgress(1, 1);

                RestartClient();
            }
            catch (Exception ex)
            {
                Fail("落地差异文件失败：" + ex.Message);
            }
        }

        /// <summary>本地与服务端清单完全一致：关窗，继续正常启动</summary>
        private static void FinishNothingToDo()
        {
            Action done = delegate ()
            {
                Log("本地与服务端清单完全一致，无需下载");

                _form.SetStatus("客户端与服务器一致，无需下载，继续启动 …");
                _form.SetProgress(1, 1);

                System.Threading.Thread.Sleep(600);
                try { _form.BeginInvoke(new Action(() => { try { _form.Close(); } catch { } })); }
                catch { }
            };

            if (_form != null && _form.InvokeRequired) _form.BeginInvoke(done);
            else done();
        }

        /// <summary>拉起客户端并退出本进程（解压完成与逐文件完成共用）</summary>
        private static void RestartClient()
        {
            System.Threading.Thread.Sleep(1200);

            try
            {
                string force = Path.Combine(_dir, "fullclient.force");
                if (File.Exists(force)) File.Delete(force);
            }
            catch { }

            try
            {
                string exe = Path.Combine(_dir, "Launcher.exe");
                if (File.Exists(exe))
                {
                    Log("重新拉起 " + exe);
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _dir, UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                Log("自动重启失败（请手动重开游戏）：" + ex.Message);
            }

            try { _form.BeginInvoke(new Action(() => { try { _form.Close(); } catch { } })); }
            catch { }

            System.Threading.Thread.Sleep(800);

            Environment.Exit(0);
        }

        private static void OnAllPartsDone()
        {
            try
            {
                _form.SetStatus("下载完成，正在合并分卷 …");

                using (FileStream zip = new FileStream(_zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    foreach (string key in PartKeys)
                    {
                        string f = Path.Combine(_dir, key.Replace("./", ""));
                        if (!File.Exists(f))
                        {
                            Fail("分卷缺失，无法合并：" + f);
                            return;
                        }

                        using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
                            fs.CopyTo(zip, 1024 * 1024);
                    }
                }

                Log("分卷已合并为 " + _zipPath + "（" + new FileInfo(_zipPath).Length + " 字节）");

                Extract();
            }
            catch (Exception ex)
            {
                Fail("合并分卷失败：" + ex.Message);
            }
        }

        // ─────────────────────────────────────────────────────────────
        // 解压
        // ─────────────────────────────────────────────────────────────

        private static void Extract()
        {
            int ok = 0, skipped = 0, failed = 0;
            List<string> deferred = new List<string>();
            List<string> failedNames = new List<string>();

            try
            {
                _form.SetStatus("正在解压到客户端目录，请耐心等待 …");
                _form.SetProgress(0, 1);

                using (ZipArchive archive = ZipFile.OpenRead(_zipPath))
                {
                    int total = archive.Entries.Count;
                    int i = 0;

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        i++;
                        if (i % 40 == 0) _form.SetProgress(i, total);

                        if (string.IsNullOrEmpty(entry.Name)) continue;   // 目录条目

                        string rel = entry.FullName.Replace('/', '\\');
                        string target = Path.Combine(_dir, rel);

                        try
                        {
                            string parent = Path.GetDirectoryName(target);
                            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                                Directory.CreateDirectory(parent);

                            entry.ExtractToFile(target, true);
                            ok++;
                        }
                        catch
                        {
                            // 正被本进程占用的（Launcher.exe / Library.dll 等）：先放 .new，交给下次启动的 Updater
                            if (IsRunningFile(rel))
                            {
                                try
                                {
                                    entry.ExtractToFile(target + ".new", true);
                                    deferred.Add(rel);
                                    skipped++;
                                }
                                catch
                                {
                                    failed++;
                                    failedNames.Add(rel);
                                }
                            }
                            else
                            {
                                failed++;
                                failedNames.Add(rel);
                            }
                        }
                    }
                }

                if (deferred.Count > 0) WriteManifest(deferred);

                // 解压完立刻复检：确认下载到的包真的把资源补齐了。
                // 如果仍然异常，必须在日志里留下证据，而不是让玩家下次启动又被弹一次窗。
                try
                {
                    ClientIntegrity.Report after = ClientIntegrity.Verify(_dir);
                    ClientIntegrity.LogReport(_dir, after);
                    Log("全量修复后复检：" + after.Summary());
                }
                catch (Exception ex)
                {
                    Log("全量修复后复检异常：" + ex.Message);
                }

                Log("解压结束：成功 " + ok + "，延后替换 " + skipped + "，失败 " + failed);
                if (failed > 0) Log("失败清单：" + string.Join(" | ", failedNames.ToArray()));

                Cleanup();

                // 测试开关用完就删，否则重启后新实例会再下一遍
                try
                {
                    string force = Path.Combine(_dir, "fullclient.force");
                    if (File.Exists(force)) File.Delete(force);
                }
                catch { }

                _form.SetStatus("客户端已下载完成，正在重启 …");
                _form.SetProgress(1, 1);

                Log("全量下载完成，准备重启客户端");

                System.Threading.Thread.Sleep(1200);

                try
                {
                    string exe = Path.Combine(_dir, "Launcher.exe");
                    if (File.Exists(exe))
                    {
                        Log("重新拉起 " + exe + "（新实例启动时会把 .new 落地）");
                        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _dir, UseShellExecute = true });
                    }
                }
                catch (Exception ex2)
                {
                    Log("自动重启失败（请手动重开游戏）：" + ex2.Message);
                }

                // 必须先把新实例拉起来再关窗：Application.Run 返回后 Run() 会立刻 Environment.Exit
                try { _form.BeginInvoke(new Action(() => { try { _form.Close(); } catch { } })); }
                catch { }

                System.Threading.Thread.Sleep(800);

                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Fail("解压失败：" + ex.Message);
            }
        }

        /// <summary>这些文件此刻被本进程/系统占用，只能写成 .new 延后替换</summary>
        private static bool IsRunningFile(string rel)
        {
            string name = rel.ToLowerInvariant();
            if (name.IndexOf('\\') >= 0) return false;      // 只看根目录

            return name == "launcher.exe"
                || name == "updater.exe"
                || name == "789传奇3.exe"
                || name == "legend.exe"
                || name.EndsWith(".dll");
        }

        /// <summary>把待替换清单追加进 clientupdate.txt，交由下次启动的 ClientBoot / Updater 落地</summary>
        private static void WriteManifest(List<string> keys)
        {
            try
            {
                string manifest = Path.Combine(_dir, "clientupdate.txt");
                List<string> lines = new List<string>();
                if (File.Exists(manifest)) lines.AddRange(File.ReadAllLines(manifest));

                foreach (string k in keys)
                    if (!lines.Contains(k)) lines.Add(k);

                File.WriteAllLines(manifest, lines.ToArray());
                Log("已登记 " + keys.Count + " 个待替换文件到 clientupdate.txt");
            }
            catch (Exception ex)
            {
                Log("写 clientupdate.txt 失败：" + ex.Message);
            }
        }

        private static void Cleanup()
        {
            try
            {
                if (File.Exists(_zipPath)) File.Delete(_zipPath);
                foreach (string key in PartKeys)
                {
                    string f = Path.Combine(_dir, key.Replace("./", ""));
                    if (File.Exists(f)) File.Delete(f);
                }
                Log("已清理下载的临时分卷与压缩包");
            }
            catch (Exception ex)
            {
                Log("清理临时文件失败（可手动删除 ClientFull.zip）：" + ex.Message);
            }
        }

        // ─────────────────────────────────────────────────────────────
        // 杂项
        // ─────────────────────────────────────────────────────────────

        private static void Fail(string message)
        {
            if (_stopped) return;
            _stopped = true;

            Log("失败：" + message);

            try { _curStream?.Dispose(); } catch { }
            try { _conn?.Disconnect(); } catch { }

            if (_form != null && !_form.IsDisposed)
            {
                _form.BeginInvoke((MethodInvoker)(() =>
                {
                    MessageBox.Show(message, "789传奇3 — 下载失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    _form.Close();
                }));
            }
            else
            {
                MessageBox.Show(message, "789传奇3 — 下载失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }
        }

        public static string Format(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }

        public static void Log(string msg)
        {
            try
            {
                File.AppendAllText(Path.Combine(_dir ?? AppDomain.CurrentDomain.BaseDirectory, LogName),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>每 5 秒记一次进度，排障用</summary>
        public static void HeartbeatLog(int tickCount)
        {
            if (tickCount <= 0 || tickCount % 50 != 0) return;

            Log("心跳 #" + tickCount + " 已收 " + Format(_curOffset) + " / " + Format(_curTotal) +
                "，总计 " + Format(_allDone) + " / " + Format(_allTotal) +
                "，下载中=" + Downloading + "，连接=" + (_conn == null ? "空" : "在"));
        }
    }

    /// <summary>极简进度窗：只用 GDI+ 画，不加载任何游戏资源</summary>
    internal sealed class DownloadForm : Form
    {
        private readonly Label _status;
        private readonly ProgressBar _bar;
        private readonly System.Threading.Timer _timer;
        private int _tickCount;

        public DownloadForm()
        {
            Text = "789传奇3 — 客户端文件同步";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            ClientSize = new Size(560, 150);
            BackColor = Color.FromArgb(28, 30, 36);
            ForeColor = Color.Gainsboro;
            Font = new Font("微软雅黑", 10F);

            _status = new Label
            {
                AutoSize = false,
                Bounds = new Rectangle(24, 24, 512, 48),
                Text = "准备中 …",
                ForeColor = Color.Gainsboro,
            };

            _bar = new ProgressBar
            {
                Bounds = new Rectangle(24, 84, 512, 24),
                Minimum = 0,
                Maximum = 1000,
                Style = ProgressBarStyle.Continuous,
            };

            Controls.Add(_status);
            Controls.Add(_bar);

            // 用线程池定时器，不依赖 UI 消息循环。
            // WinForms 的 Timer 必须由创建它的 UI 线程启动，从 BeginConnect 的完成回调里启动时
            // 会静默失败（不报错、也不触发），表现就是"连上了却一直没数据"。
            _timer = new System.Threading.Timer(_ => SafeTick(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        }

        private void SafeTick()
        {
            try { FullClient.Tick(); }
            catch { }
        }

        public void BeginTick()
        {
            try
            {
                if (IsDisposed) return;
                _timer.Change(0, 100);
            }
            catch { }
        }

        public void Heartbeat()
        {
            try { FullClient.HeartbeatLog(++_tickCount); }
            catch { }
        }

        public void SetStatus(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((MethodInvoker)(() => SetStatus(text))); return; }
            _status.Text = text;
        }

        public void SetProgress(long done, long total)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((MethodInvoker)(() => SetProgress(done, total))); return; }
            if (total <= 0) return;

            double ratio = (double)done / total;
            if (ratio > 1) ratio = 1;
            _bar.Value = (int)(ratio * _bar.Maximum);

            Text = "789传奇3 — 客户端文件同步  " + (ratio * 100).ToString("0.0") + "%";
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { _timer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { }
            try { _timer.Dispose(); } catch { }
            base.OnFormClosed(e);
        }
    }
}
