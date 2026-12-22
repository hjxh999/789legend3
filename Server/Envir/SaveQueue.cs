using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MirDB;

namespace Server.Envir
{
    /// <summary>
    /// 2.2.2 E：后台保存异步队列。
    /// handler 只做内存更新 + 入队并立即返回；落库在单例后台线程串行执行，
    /// 300ms 防抖合并（窗口期内多次入队只真正落库一次，同秒连点 5 次只落 1 次）。
    /// 库层 MirDB 为反射全量序列化、不支持增量，因此落库仍为全量 Session.Save(true)；
    /// 但已不在请求线程 / tick 主循环内同步等待 IO，保存期间游戏客户端不掉线、不卡帧。
    /// </summary>
    public sealed class SaveQueue
    {
        public static readonly SaveQueue Instance = new SaveQueue();

        private readonly object _lock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly List<string> _pending = new List<string>();
        private Thread? _worker;
        private volatile bool _stopping;
        private readonly TimeSpan _debounce = TimeSpan.FromMilliseconds(300);

        public int PendingCount
        {
            get { lock (_lock) return _pending.Count; }
        }

        private SaveQueue() { }

        public void Start()
        {
            lock (_lock)
            {
                if (_worker != null) return;
                _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "SaveQueue" };
                _worker.Start();
            }
        }

        /// <summary>入队一次保存请求；tag 用于日志（物品 / 配置 / 密码重置 / 假人换装等）。</summary>
        public void Enqueue(string tag)
        {
            lock (_lock)
            {
                _pending.Add(tag);
            }

            SEnvir.Log($"[SAVE] {tag} 已入队（积压 {PendingCount}）");
            _signal.Set();
        }

        /// <summary>关停前落盘所有积压，保证重启后改动仍在。</summary>
        public void Flush()
        {
            _stopping = true;
            _signal.Set();
            _worker?.Join(2000);

            int left;
            lock (_lock)
            {
                left = _pending.Count;
                if (left > 0) _pending.Clear();
            }

            // 兜底：worker 未写完的剩余批次，在当前线程同步落盘一次。
            if (left > 0)
            {
                var sw = Stopwatch.StartNew();
                SEnvir.QueueFlushSave();
                sw.Stop();
                SEnvir.Log($"[SAVE] 关停兜底批次 {left} 条 落库完成 {sw.ElapsedMilliseconds}ms");
            }
        }

        /// <summary>2.2.2 K：后台“立即保存全部”手动触发。不停止后台线程；排空积压后同步落库一次，返回本次落库条数与耗时。</summary>
        public (int Count, long Ms) FlushNow()
        {
            int drained;
            lock (_lock)
            {
                drained = _pending.Count;
                _pending.Clear();
            }

            var sw = Stopwatch.StartNew();
            try
            {
                SEnvir.QueueFlushSave();
                sw.Stop();
                SEnvir.Log($"[SAVE] 手动强制落库完成 {drained} 项，耗时 {sw.ElapsedMilliseconds}ms");
                return (drained, sw.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                sw.Stop();
                SEnvir.Log($"[SAVE] 手动强制落库异常 {sw.ElapsedMilliseconds}ms: {ex.Message}");
                return (drained, sw.ElapsedMilliseconds);
            }
        }

        private void WorkerLoop()
        {
            while (!_stopping)
            {
                _signal.WaitOne(Timeout.Infinite);
                if (_stopping) break;

                // 防抖：窗口期内连续入队合并成一批。
                Thread.Sleep(_debounce);

                List<string> batch;
                lock (_lock)
                {
                    if (_pending.Count == 0) continue;
                    batch = new List<string>(_pending);
                    _pending.Clear();
                }

                var sw = Stopwatch.StartNew();
                try
                {
                    SEnvir.QueueFlushSave();

                    sw.Stop();
                    SEnvir.Log($"[SAVE] 批次 {batch.Count} 条 落库完成 {sw.ElapsedMilliseconds}ms（标签: {string.Join(", ", batch)}）");
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    SEnvir.Log($"[SAVE] 批次 {batch.Count} 条 落库异常 {sw.ElapsedMilliseconds}ms: {ex.Message}");
                }
            }
        }
    }
}
