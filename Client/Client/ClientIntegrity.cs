using System;
using System.Collections.Generic;
using System.IO;

namespace Client
{
    /// <summary>
    /// 客户端资源完整性自检。
    ///
    /// 背景：在线更新只认 ClientFiles.txt 里登记的少数几个文件（Launcher.exe、Library.dll、
    /// 几个 Data/*.Zl）。Map 与 Data 下另外 1300 多个资源文件从来不在校验范围内，
    /// 所以一旦它们缺失、被截断、或解压没跑完，更新程序永远发现不了——
    /// 表现出来就是"能登录、能聊天、能看见别人，但自己的人物只转身不走"。
    ///
    /// 这里把 1335 项权威基线（由一台确认正常的机器生成）编译进程序，启动时逐项比对
    /// "是否存在 + 大小是否一致"。只做 FileInfo.Length，不读内容，1300 多项几十毫秒完成。
    /// </summary>
    internal static class ClientIntegrity
    {
        public const string LogName = "integrity.txt";

        /// <summary>单次最多记录多少条明细，避免日志爆炸</summary>
        private const int MaxDetails = 40;

        public sealed class Report
        {
            public int Total;
            public int Missing;
            public int SizeMismatch;
            public readonly List<string> Details = new List<string>();

            public bool Broken { get { return Missing > 0 || SizeMismatch > 0; } }

            public int BadCount { get { return Missing + SizeMismatch; } }

            public string Summary()
            {
                if (Total == 0) return "基线清单为空，已跳过校验。";
                if (!Broken) return "客户端资源完整（" + Total + " 项全部通过）。";
                return "共校验 " + Total + " 项，发现 " + BadCount + " 个文件异常（缺失 " +
                       Missing + " 个，大小不符 " + SizeMismatch + " 个）。";
            }
        }

        /// <summary>按编译进程序的基线，逐个比对 dir 下的资源文件</summary>
        public static Report Verify(string dir)
        {
            Report r = new Report();

            if (string.IsNullOrEmpty(dir)) return r;

            string baseline = ClientManifest.MapAndData;
            if (string.IsNullOrEmpty(baseline)) return r;

            string[] lines = baseline.Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;

                int bar = line.LastIndexOf('|');
                if (bar <= 0) continue;

                string rel = line.Substring(0, bar);
                long expect;
                if (!long.TryParse(line.Substring(bar + 1), out expect)) continue;

                r.Total++;

                string full;
                try { full = Path.Combine(dir, rel); }
                catch { continue; }

                FileInfo fi;
                try { fi = new FileInfo(full); }
                catch { continue; }

                if (!fi.Exists)
                {
                    r.Missing++;
                    if (r.Details.Count < MaxDetails) r.Details.Add("[缺失] " + rel);
                    continue;
                }

                if (fi.Length != expect)
                {
                    r.SizeMismatch++;
                    if (r.Details.Count < MaxDetails)
                        r.Details.Add("[大小不符] " + rel + "  应为 " + expect + "，实际 " + fi.Length);
                }
            }

            return r;
        }

        /// <summary>把校验结果写 integrity.txt，便于用户直接把文件发回来取证</summary>
        public static void LogReport(string dir, Report r)
        {
            if (r == null) return;

            try
            {
                List<string> outLines = new List<string>();
                outLines.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + r.Summary());
                outLines.AddRange(r.Details);
                if (r.BadCount > MaxDetails) outLines.Add("...（异常过多，仅列出前 " + MaxDetails + " 条）");

                File.WriteAllLines(Path.Combine(dir, LogName), outLines.ToArray());
            }
            catch { }
        }
    }
}
