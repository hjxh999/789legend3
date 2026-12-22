using System;
using System.Collections.Generic;
using System.IO;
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
    /// 客户端全量对比更新（3.0.0.51）。
    ///
    /// 与登录时那条“只认 ClientFiles.txt 十几条”的自动更新完全独立：
    /// 用户点“设置 → 客户端全量对比更新”才会向服务端要一份未压缩干净全量客户端的完整清单，
    /// 逐项比对本地文件，只补差异；差异总量超过 2 GB 就直接改下全量压缩包。
    ///
    /// 比对在后台线程跑（7.7 GB 目录，不能在网络线程/渲染线程里做），
    /// 结果交回 UI 线程执行下载，避免 WinForms 定时器绑错线程。
    /// </summary>
    internal static class FullCheck
    {
        /// <summary>差异总量超过这个值就不做增量，直接下全量包</summary>
        public const long FullPackThreshold = 2L * 1024 * 1024 * 1024;

        /// <summary>3.0.0.52：差异文件超过这个数量也下整包（几千个小文件逐个请求比整包还慢）</summary>
        public const int FullPackFileLimit = 300;

        /// <summary>小于等于这个大小的文件比对 MD5，更大的只比大小（地图/音乐包逐个读太慢）</summary>
        public const long Md5SizeLimit = 8L * 1024 * 1024;

        private const string LogName = "fullcheck.txt";

        /// <summary>
        /// 3.0.0.74：本地比对缓存的键值（路径|大小|最后写入时间|MD5）。
        /// 客户端目录放在机械盘上，2782 个 8MB 以内的小文件共 1.35 GB，每次启动都重算 MD5
        /// 冷盘随机读要 40-60 秒；文件的大小和修改时间都没变就直接复用上次的结果。
        /// 每次全量包解压/增量下载后文件时间会变，缓存自然失效，不会漏检。
        /// </summary>
        private const string CacheName = "checkcache.txt";

        /// <summary>本次比对里 MD5 直接命中缓存、没有再读盘的文件数（仅用于日志）</summary>
        public static int LastCacheHits;

        /// <summary>
        /// 3.0.0.198-C141：最近一次比对用的「客户端相对路径 → 服务端 MD5」。
        /// 下载收尾时按它写 &lt;key&gt;.new.md5，落地前用它核对，杜绝同尺寸坏文件被静默顶上去。
        /// </summary>
        public static Dictionary<string, string> LastHashes;

        private sealed class CacheEntry
        {
            public long Size;
            public long Ticks;
            public string Hash;
        }

        private static Dictionary<string, CacheEntry> LoadCache(string dir)
        {
            Dictionary<string, CacheEntry> map = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

            try
            {
                string path = Path.Combine(dir, CacheName);
                if (!File.Exists(path)) return map;

                foreach (string line in File.ReadAllLines(path))
                {
                    if (string.IsNullOrEmpty(line)) continue;

                    string[] parts = line.Split('|');
                    if (parts.Length < 4) continue;

                    CacheEntry e = new CacheEntry();
                    if (!long.TryParse(parts[1], out e.Size)) continue;
                    if (!long.TryParse(parts[2], out e.Ticks)) continue;
                    e.Hash = parts[3];
                    if (string.IsNullOrEmpty(e.Hash)) continue;

                    map[parts[0]] = e;
                }
            }
            catch { }

            return map;
        }

        private static void SaveCache(string dir, Dictionary<string, CacheEntry> map)
        {
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder(map.Count * 80);

                foreach (KeyValuePair<string, CacheEntry> kv in map)
                    sb.Append(kv.Key).Append('|').Append(kv.Value.Size).Append('|')
                      .Append(kv.Value.Ticks).Append('|').Append(kv.Value.Hash).Append("\r\n");

                File.WriteAllText(Path.Combine(dir, CacheName), sb.ToString());
            }
            catch { }
        }

        // ── 供设置窗口轮询显示的状态 ──
        public static bool Running { get; private set; }
        public static string Stage = "未检查";
        public static string Detail = "";
        public static int Percent { get; private set; }
        public static int DiffCount { get; private set; }
        public static long DiffBytes { get; private set; }

        private static bool _requested;

        private static string Dir { get { return CEnvir.RootPath; } }

        // ─────────────────────────────────────────────────────────────
        // 入口：设置窗口点按钮
        // ─────────────────────────────────────────────────────────────

        public static void Request()
        {
            if (Running || _requested)
            {
                Detail = "正在检查中，请稍候…";
                return;
            }

            if (FullClient.Downloading)
            {
                Stage = "全量包正在下载中";
                Detail = "下载完成后会自动重启，请先等它结束。";
                return;
            }

            if (CEnvir.PendingKeys != null)
            {
                Stage = "自动更新正在进行";
                Detail = "请等当前更新下载完成后再做全量对比。";
                return;
            }

            if (CEnvir.Connection == null || !CEnvir.Connection.ServerConnected)
            {
                Stage = "未连接服务器";
                Detail = "请先在登录界面点“登录”连上服务器，再执行全量对比更新。";
                return;
            }

            Log("用户触发客户端全量对比更新");

            Begin();
        }

        // ─────────────────────────────────────────────────────────────
        // 3.0.0.53：登录握手完成后自动比对（启动阶段不再弹任何窗）
        // ─────────────────────────────────────────────────────────────

        private static bool _autoTried;
        private static int _autoTries;
        private static System.Windows.Forms.Timer _autoTimer;

        /// <summary>
        /// 自动比对入口：由 CConnection.Process(G.Connected) 在握手完成后调用一次。
        /// 白名单自动更新或整包下载正忙时，5 秒后重试，最多 12 次（约 1 分钟）。
        /// </summary>
        public static void AutoRequest()
        {
            if (_autoTried) return;

            if (Running || _requested || FullClient.Downloading || CEnvir.PendingKeys != null)
            {
                if (_autoTries++ >= 12)
                {
                    _autoTried = true;
                    Log("自动比对延后超时，本轮跳过（不影响正常进入游戏）");
                    return;
                }

                if (_autoTimer == null)
                {
                    _autoTimer = new System.Windows.Forms.Timer { Interval = 5000 };

                    _autoTimer.Tick += delegate
                    {
                        _autoTimer.Stop();
                        AutoRequest();
                    };
                }

                _autoTimer.Start();
                return;
            }

            if (CEnvir.Connection == null || !CEnvir.Connection.ServerConnected) return;

            _autoTried = true;

            Log("登录后自动比对客户端文件");

            Begin();
        }

        private static void Begin()
        {
            _requested = true;
            Running = true;
            Percent = 0;
            DiffCount = 0;
            DiffBytes = 0;
            Stage = "正在与服务器比对客户端文件…";
            Detail = "";

            // 3.0.0.54：比对/补文件全程给玩家一个可见的进度窗，不再“黑箱卡着”。
            UpdateProgressForm.Update("正在与服务器比对客户端文件 …", "正在读取服务器的文件清单", -1);

            CEnvir.Connection.Enqueue(new C.ClientFullCheck());
        }

        // ─────────────────────────────────────────────────────────────
        // 收到全量清单
        // ─────────────────────────────────────────────────────────────

        public static void OnList(S.ClientFullHash p)
        {
            if (!_requested)
            {
                // 不是我们点的（旧服务端/异常包），静默忽略，绝不能干扰正常登录
                return;
            }

            _requested = false;

            List<ClientUpgradeItem> list = p?.ClientFileHash;

            if (list == null || list.Count == 0)
            {
                Running = false;
                Stage = "服务端还没有准备全量客户端目录";
                Detail = "请在服务器 datas 下放好 ClientRoot（未压缩干净全量客户端）后重试。";
                Log("服务端返回空的全量清单");
                UpdateProgressForm.HideSafe();
                return;
            }

            Stage = "已收到清单 " + list.Count + " 项，开始比对本地文件…";
            Detail = p.RootTag ?? "";
            Log("收到全量清单 " + list.Count + " 项：" + (p.RootTag ?? ""));

            Thread thread = new Thread(delegate () { Compare(list); });
            thread.IsBackground = true;
            thread.Name = "ClientFullCheck";
            thread.Start();
        }

        // ─────────────────────────────────────────────────────────────
        // 后台比对
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 比对核心（3.0.0.52 起为唯一实现）：给一份服务端清单和本地目录，算出缺/坏哪些文件、差异总量。
        /// 设置页的手动比对和启动自检共用这里，所以不能依赖 CEnvir / WinForms。
        /// </summary>
        public static void CompareFiles(string dir, List<ClientUpgradeItem> list,
            List<string> keys, out long diffBytes, out int same, out int skipped,
            Action<int, string> progress)
        {
            long diff = 0;
            int sameCount = 0, skipCount = 0, cacheHits = 0;

            // 3.0.0.198-C141：把本次清单的"路径→MD5"存下来，下载收尾时要写进 <key>.new.md5 旁证。
            LastHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                ClientUpgradeItem it = list[i];
                if (it == null || string.IsNullOrEmpty(it.Key) || string.IsNullOrEmpty(it.Hash)) continue;
                LastHashes[it.Key] = it.Hash;
            }

            // 3.0.0.74：先读上次的 MD5 结果，文件没动过就不再读盘
            Dictionary<string, CacheEntry> cache = LoadCache(dir);
            Dictionary<string, CacheEntry> fresh = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < list.Count; i++)
            {
                ClientUpgradeItem item = list[i];

                if (item == null || string.IsNullOrEmpty(item.Key))
                {
                    skipCount++;
                    continue;
                }

                // 全量包分卷不参与比对，它们是“超阈值时的下载源”，本地本来就不该有
                if (FullClient.IsPackPart(item.Key))
                {
                    skipCount++;
                    continue;
                }

                if (progress != null && (i % 10 == 0 || i == list.Count - 1))
                    progress((int)((i + 1) * 100L / list.Count), "正在比对 " + (i + 1) + " / " + list.Count + " 项…");

                string full;
                try { full = Path.Combine(dir, item.Key.Replace("./", "").Replace('/', '\\')); }
                catch { skipCount++; continue; }

                FileInfo fi;
                try { fi = new FileInfo(full); }
                catch { skipCount++; continue; }

                if (!fi.Exists)
                {
                    keys.Add(item.Key);
                    diff += item.Size;
                    continue;
                }

                if (fi.Length != item.Size)
                {
                    // 3.0.0.118-C34：上一轮已经把完整的新文件写成 *.new，只是当时被占用没能顶替正式文件。
                    // 这种情况不再重复下载（曾经一个 36.9MB 的库每启动一次就重下一遍），
                    // 交给启动阶段 ClientBoot.ApplyPendingUpdates 继续尝试落地即可。
                    // 3.0.0.198-C141：光看尺寸会被"同尺寸的坏文件"骗过去，有旁证就必须核对 MD5；
                    // 没有旁证的老文件按原逻辑放行一次，避免把正常待落地的文件判成差异。
                    bool pending = false;
                    try
                    {
                        FileInfo ni = new FileInfo(full + ".new");
                        if (ni.Exists && ni.Length == item.Size)
                        {
                            string sig = full + ".new.md5";
                            if (System.IO.File.Exists(sig))
                            {
                                string expect = "";
                                try { expect = System.IO.File.ReadAllText(sig).Trim(); } catch { }
                                pending = expect.Length > 0 &&
                                          string.Equals(expect, item.Hash, StringComparison.OrdinalIgnoreCase);
                            }
                            else
                            {
                                pending = true;
                            }
                        }
                    }
                    catch { }

                    if (pending)
                    {
                        sameCount++;
                        continue;
                    }

                    keys.Add(item.Key);
                    diff += item.Size;
                    continue;
                }

                // 大小一致：小文件再算一次 MD5，大文件（地图、音乐包）只认大小，否则一次比对要读 7.7 GB
                if (string.IsNullOrEmpty(item.Hash) || fi.Length > Md5SizeLimit)
                {
                    sameCount++;
                    continue;
                }

                string local;
                long ticks = fi.LastWriteTimeUtc.Ticks;

                CacheEntry cached;
                if (cache.TryGetValue(item.Key, out cached) && cached.Size == fi.Length && cached.Ticks == ticks)
                {
                    // 大小和修改时间都没变过：直接复用上次算好的 MD5，省掉这次读盘
                    local = cached.Hash;
                    cacheHits++;

                    // 命中项也要带回写列表，否则下一轮缓存里就没有它了，会退化成每次全量重算
                    fresh[item.Key] = cached;
                }
                else
                {
                    try { local = CalcFileMD5(full); }
                    catch
                    {
                        keys.Add(item.Key);
                        diff += item.Size;
                        continue;
                    }

                    CacheEntry ne = new CacheEntry();
                    ne.Size = fi.Length;
                    ne.Ticks = ticks;
                    ne.Hash = local;
                    fresh[item.Key] = ne;
                }

                if (string.Equals(local, item.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    sameCount++;
                    continue;
                }

                keys.Add(item.Key);
                diff += item.Size;
            }

            diffBytes = diff;
            same = sameCount;
            skipped = skipCount;

            LastCacheHits = cacheHits;
            SaveCache(dir, fresh);
        }

        private static void Compare(List<ClientUpgradeItem> list)
        {
            List<string> keys = new List<string>();

            try
            {
                long diffBytes;
                int same, skipped;

                CompareFiles(Dir, list, keys, out diffBytes, out same, out skipped,
                    delegate (int pct, string st) { Percent = pct; Stage = st; });

                DiffCount = keys.Count;
                DiffBytes = diffBytes;

                Log("比对结束：清单 " + list.Count + " 项，一致 " + same + "，差异 " + keys.Count +
                    "，差异总量 " + Format(diffBytes) + "，跳过 " + skipped +
                    "，末尾 MD5 命中缓存 " + LastCacheHits + " 项");

                // 交回 UI 线程：后续要么直接下全量包，要么走增量队列（里面会用到 WinForms 定时器）
                ApplyOnUI(keys, diffBytes, same, skipped);
            }
            catch (Exception ex)
            {
                Running = false;
                Stage = "比对失败";
                Detail = ex.Message;
                Log("比对异常：" + ex);
            }
        }

        private static void ApplyOnUI(List<string> keys, long diffBytes, int same, int skipped)
        {
            Action apply = delegate ()
            {
                try
                {
                    Running = false;
                    Percent = 100;

                    if (diffBytes > FullPackThreshold || keys.Count > FullPackFileLimit)
                    {
                        UpdateProgressForm.HideSafe();

                        Stage = "差异 " + keys.Count + " 个文件 / " + Format(diffBytes) + "，超过阈值";
                        Detail = "需要下载完整客户端（2 个分卷，约 2.4 GB）。";

                        string ask = "客户端与服务端的差异比较大：\n\n" +
                                     "差异文件 " + keys.Count + " 个，" + Format(diffBytes) + "\n\n" +
                                     "这种情况逐个补齐不划算，需要下载完整客户端（2 个分卷，约 2.4 GB）。\n" +
                                     "下载完成后会自动解压并重启客户端。\n\n" +
                                     "现在开始下载吗？";

                        if (MessageBox.Show(ask, "789传奇3 — 客户端更新",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                                MessageBoxDefaultButton.Button1) != DialogResult.Yes)
                        {
                            Stage = "差异过大，已暂缓";
                            Detail = "可在「设置 → 游戏 → 全量对比更新」里重试。";
                            Log("用户在确认框中暂缓下载整包");
                            return;
                        }

                        Log("用户确认，转入整包分卷下载");
                        FullClient.RunManual();
                        return;
                    }

                    if (keys.Count == 0)
                    {
                        UpdateProgressForm.HideSafe();
                        Stage = "客户端与服务器完全一致";
                        Detail = "共比对完成，没有需要更新的文件。";
                        return;
                    }

                    CEnvir.PendingTotalBytes = diffBytes;

                    // 先把“要补多少”讲清楚：几个文件、共多大，再开始传
                    UpdateProgressForm.Update(
                        "需要补齐 " + keys.Count + " 个文件，共 " + Format(diffBytes),
                        keys[0],
                        0);

                    Stage = "差异 " + keys.Count + " 个文件 / " + Format(diffBytes) + "，开始更新…";
                    Detail = keys.Count + " 个文件将从服务器逐个下载，完成后自动重启。";

                    CEnvir.PendingKeys = keys.ToArray();
                    CEnvir.PendingCount = keys.Count;
                    CEnvir.PendingIndex = 0;
                    CEnvir.PendingHashes = LastHashes;

                    CEnvir.ContinueUpgrade();
                }
                catch (Exception ex)
                {
                    Stage = "启动更新失败";
                    Detail = ex.Message;
                    Log("启动更新异常：" + ex);
                }
            };

            try
            {
                if (CEnvir.Target != null && !CEnvir.Target.IsDisposed)
                    CEnvir.Target.BeginInvoke(apply);
                else
                    apply();
            }
            catch (Exception ex)
            {
                Log("切回主线程失败，直接执行：" + ex.Message);
                apply();
            }
        }

        /// <summary>流式计算 MD5（小写 hex），与服务端 Functions.CalcMD5 输出格式一致</summary>
        private static string CalcFileMD5(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024))
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] hash = md5.ComputeHash(fs);

                System.Text.StringBuilder sb = new System.Text.StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));

                return sb.ToString();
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
                File.AppendAllText(Path.Combine(Dir ?? AppDomain.CurrentDomain.BaseDirectory, LogName),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
