using System;
using System.IO;

namespace Client
{
    /// <summary>
    /// 临时诊断记录器（只在排查"人物不能动"时使用，不改变任何游戏逻辑）。
    /// 全部写 BaseDirectory\movelog.txt，限流避免刷爆磁盘。
    /// </summary>
    internal static class Diag
    {
        private const string FileName = "movelog.txt";

        // ！ ③ 挂机诊断/自愈日志：单独一个文件，带体积轮转，避免长时间挂机把日志堆成几百 MB
        private const string HangFileName = "hanglog.txt";
        private const long HangFileMaxBytes = 2 * 1024 * 1024;

        // C290（审查项 A-01/A-02）：movelog.txt 原来完全没有轮转，移动/输入日志会无限累积；
        // 挂机 10 小时能堆到几十 MB。这里给它也加体积上限。
        private const long MoveFileMaxBytes = 1024 * 1024;
        private static DateTime _lastMoveRotate = DateTime.MinValue;

        private static readonly object _sync = new object();
        private static DateTime _lastClick = DateTime.MinValue;
        private static DateTime _lastAct = DateTime.MinValue;
        private static DateTime _lastNext = DateTime.MinValue;
        private static DateTime _lastInput = DateTime.MinValue;
        private static DateTime _lastHang = DateTime.MinValue;

        public static void W(string tag, string msg)
        {
            try
            {
                lock (_sync)
                {
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

                    // 每 5 秒最多检查一次体积，避免每条日志都去拿 FileInfo
                    DateTime now = DateTime.Now;
                    if ((now - _lastMoveRotate).TotalMilliseconds > 5000)
                    {
                        _lastMoveRotate = now;
                        RotateIfTooLarge(path, "movelog.1.txt", MoveFileMaxBytes);
                    }

                    File.AppendAllText(
                        path,
                        now.ToString("MM-dd HH:mm:ss.fff") + " [" + tag + "] " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        /// <summary>鼠标左键落到移动分支时调用（离散事件，150ms 限流）</summary>
        public static void Click(string msg)
        {
            DateTime n = DateTime.Now;
            if ((n - _lastClick).TotalMilliseconds < 150) return;
            _lastClick = n;
            W("CLICK", msg);
        }

        /// <summary>AttemptAction 入口（自动寻路会高频调用，150ms 限流）</summary>
        public static void Act(string msg)
        {
            DateTime n = DateTime.Now;
            if ((n - _lastAct).TotalMilliseconds < 150) return;
            _lastAct = n;
            W("ACT", msg);
        }

        /// <summary>DoNextAction（MoveFrame=false 时会每帧调用，200ms 限流）</summary>
        public static void Next(string msg)
        {
            DateTime n = DateTime.Now;
            if ((n - _lastNext).TotalMilliseconds < 200) return;
            _lastNext = n;
            W("NEXT", msg);
        }

        /// <summary>ProcessInput 第一道门（是否根本没进到移动分支）</summary>
        public static void Input(string msg)
        {
            DateTime n = DateTime.Now;
            if ((n - _lastInput).TotalMilliseconds < 500) return;
            _lastInput = n;
            W("INPUT", msg);
        }

        /// <summary>
        /// ！ ③ 挂机事件日志（脱困 / 兜底 / 60 秒心跳自愈）。
        /// 只记录离散事件，调用点本身已限流，这里再兜一道 200ms 防止异常刷屏。
        /// 文件超过 2 MB 自动滚动成 hanglog.1.txt。
        /// </summary>
        public static void Hang(string msg)
        {
            DateTime n = DateTime.Now;
            if ((n - _lastHang).TotalMilliseconds < 200) return;
            _lastHang = n;

            HangCore(msg);
        }

        /// <summary>
        /// 3.0.0.106-C07：关键决策日志，不限流。
        /// 200ms 限流会把"自身卡点 → 区域放弃 → 主动离开"这种同一帧连发的关键结论整条吞掉，
        /// 排查时只看到计数在涨、看不到为什么没走开。这类每次挂机只出现几次的结论一律不过滤。
        /// </summary>
        public static void HangForce(string msg)
        {
            _lastHang = DateTime.Now;
            HangCore(msg);
        }

        /// <summary>
        /// 3.0.0.161-C85：帧耗时诊断。只统计、不改逻辑，每 2 秒往 perf.txt 落一行。
        /// 目的：确认"跑动轻微卡顿"到底是「每帧整屏重绘」吃掉的，还是别处。
        /// </summary>
        internal static class Perf
        {
            private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
            private const string PerfFileName = "perf.txt";

            private static double _nextFlushMs = 2000;

            private static int _frames, _framesMoving;
            private static double _updateMs, _renderMs;
            private static double _updateMax, _renderMax;
            private static double _intMs, _intMax, _intMin = 1e9;
            private static int _intOver20, _intOver30;

            private static int _clearN, _clearNMov;
            private static double _clearMs, _clearMsMov;
            private static double _clearMax, _clearMaxMov;
            private static long _vertsSum, _quadsSum;

            private static readonly object _sync2 = new object();

            /// <summary>
            /// 3.0.0.162-C86：默认关闭，避免线上长期挂机写盘。
            /// 需要采数据时在客户端目录放一个空的 perf.on 文件（重启客户端生效）。
            /// </summary>
            private static bool _enabled, _enabledChecked;

            private static bool Enabled
            {
                get
                {
                    if (!_enabledChecked)
                    {
                        _enabledChecked = true;
                        try
                        {
                            _enabled = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "perf.on"));
                        }
                        catch { }
                    }
                    return _enabled;
                }
            }

            public static void Frame(double updateMs, double renderMs, bool moving)
            {
                if (!Enabled) return;

                lock (_sync2)
                {
                    _frames++;
                    if (moving) _framesMoving++;

                    _updateMs += updateMs;
                    _renderMs += renderMs;
                    if (updateMs > _updateMax) _updateMax = updateMs;
                    if (renderMs > _renderMax) _renderMax = renderMs;

                    if (Clock.Elapsed.TotalMilliseconds < _nextFlushMs) return;
                    _nextFlushMs = Clock.Elapsed.TotalMilliseconds + 2000;
                    Flush();
                }
            }

            /// <summary>3.0.0.162-C86：帧间隔统计（intervalMs = 本帧起点 - 上帧起点）</summary>
            public static void Interval(double intervalMs)
            {
                if (!Enabled) return;

                lock (_sync2)
                {
                    _intMs += intervalMs;
                    if (intervalMs > _intMax) _intMax = intervalMs;
                    if (intervalMs < _intMin) _intMin = intervalMs;
                    if (intervalMs > 20) _intOver20++;
                    if (intervalMs > 30) _intOver30++;
                }
            }

            public static void Clear(double ms, bool moving, int quads)
            {
                if (!Enabled) return;

                lock (_sync2)
                {
                    _clearN++;
                    _clearMs += ms;
                    if (ms > _clearMax) _clearMax = ms;
                    _quadsSum += quads;

                    if (moving)
                    {
                        _clearNMov++;
                        _clearMsMov += ms;
                        if (ms > _clearMaxMov) _clearMaxMov = ms;
                    }
                }
            }

            private static void Flush()
            {
                try
                {
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PerfFileName);

                    // 挂机长时间运行时不能无限增长：超过 512KB 就重开
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > 512*1024)
                            File.Delete(path);
                    }
                    catch { }

                    string line;

                    if (_frames == 0)
                        line = DateTime.Now.ToString("HH:mm:ss.fff") + "  frames=0（本窗口无帧）";
                    else
                        line = string.Format(
                            "{0}  frames={1} moving={2} | update avg={3:F2} max={4:F2} | render avg={5:F2} max={6:F2} | clear N={7} avg={8:F2} max={9:F2} quads/clear={10:F0} | clear(moving) N={11} avg={12:F2} max={13:F2} | interval avg={14:F2} min={15:F2} max={16:F2} >20ms={17} >30ms={18}",
                            DateTime.Now.ToString("HH:mm:ss.fff"),
                            _frames, _framesMoving,
                            _updateMs / _frames, _updateMax,
                            _renderMs / _frames, _renderMax,
                            _clearN, _clearN == 0 ? 0 : _clearMs / _clearN, _clearMax,
                            _clearN == 0 ? 0 : (double) _quadsSum / _clearN,
                            _clearNMov, _clearNMov == 0 ? 0 : _clearMsMov / _clearNMov, _clearMaxMov,
                            _frames == 0 ? 0 : _intMs / _frames,
                            _intMin > 1e8 ? 0 : _intMin, _intMax, _intOver20, _intOver30);

                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PerfFileName), line + Environment.NewLine);
                }
                catch { }

                _frames = 0; _framesMoving = 0;
                _updateMs = 0; _renderMs = 0; _updateMax = 0; _renderMax = 0;
                _clearN = 0; _clearNMov = 0; _clearMs = 0; _clearMsMov = 0;
                _clearMax = 0; _clearMaxMov = 0; _quadsSum = 0;
                _intMs = 0; _intMax = 0; _intMin = 1e9; _intOver20 = 0; _intOver30 = 0;
            }
        }

        private static void HangCore(string msg)
        {
            try
            {
                lock (_sync)
                {
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HangFileName);

                    RotateIfTooLarge(path, "hanglog.1.txt", HangFileMaxBytes);

                    File.AppendAllText(path, DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + " " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        /// <summary>
        /// C290（审查项 A-01）：真正的轮转 —— 把现役文件「移走」，不是「复制」。
        /// 旧实现 File.Copy 不截断，文件一旦超过阈值，之后每写一条日志都要整份复制一遍
        /// （挂机卡点时 HangForce 最高 1 条/秒 = 2MB/s 写盘，而且发生在 UI 线程上）。
        /// </summary>
        private static void RotateIfTooLarge(string path, string backupName, long maxBytes)
        {
            try
            {
                if (!File.Exists(path)) return;
                if (new FileInfo(path).Length <= maxBytes) return;

                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir)) return;

                // net48 的 File.Move 没有 overwrite 重载，先删旧备份再移
                string target = Path.Combine(dir, backupName);
                if (File.Exists(target)) File.Delete(target);
                File.Move(path, target);
            }
            catch { }
        }
    }
}
