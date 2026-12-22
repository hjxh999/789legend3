using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Server.Web.Services
{
    /// <summary>一条后台操作审计记录</summary>
    public class AuditRecord
    {
        public string Time { get; set; } = "";
        public string User { get; set; } = "";
        public string Ip { get; set; } = "";
        public string Action { get; set; } = "";
        public string Target { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    /// <summary>
    /// 后台操作审计：把「谁、什么时候、对什么、做了什么」追加到 datas/Logs/AdminAudit.log。
    ///
    /// 刻意不落数据库：后台改动本身是内存态，靠「保存并生效」才写 System.db；
    /// 审计另走独立文件，既不碰库结构，也不会因为库写失败而丢记录。
    /// 每行一条 JSON，方便以后按字段筛选。
    /// </summary>
    public class AuditService
    {
        private static readonly object SyncRoot = new object();

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            // 不转义中文，日志要能直接读
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>单次读取上限，超大日志只读尾部，避免把内存吃满</summary>
        private const long MaxReadBytes = 8L * 1024 * 1024;

        private readonly string _filePath;

        public AuditService(string rootPath)
        {
            string path;
            try
            {
                var dir = Path.Combine(rootPath, "datas", "Logs");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, "AdminAudit.log");
            }
            catch
            {
                path = Path.Combine(AppContext.BaseDirectory, "AdminAudit.log");
            }
            _filePath = path;
        }

        public string FilePath => _filePath;

        /// <summary>
        /// 写一条审计。任何异常都被吞掉——审计失败绝不能让业务操作失败。
        /// </summary>
        public void Write(HttpContext? context, string action, string target, string detail = "")
        {
            try
            {
                var record = new AuditRecord
                {
                    Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    User = context?.User?.Identity?.Name ?? "-",
                    Ip = context?.Connection?.RemoteIpAddress?.ToString() ?? "-",
                    Action = action ?? "",
                    Target = target ?? "",
                    Detail = detail ?? ""
                };

                var line = JsonSerializer.Serialize(record, JsonOpts);
                lock (SyncRoot)
                {
                    File.AppendAllText(_filePath, line + "\n", Encoding.UTF8);
                }
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>读取最近 max 条（新→旧），keyword 对所有字段做不区分大小写的包含匹配。</summary>
        public List<AuditRecord> ReadRecent(int max, string? keyword, out int totalScanned)
        {
            totalScanned = 0;
            var result = new List<AuditRecord>();
            if (max <= 0 || !File.Exists(_filePath)) return result;

            var lines = new List<string>();

            lock (SyncRoot)
            {
                try
                {
                    using var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

                    if (fs.Length > MaxReadBytes)
                    {
                        fs.Seek(fs.Length - MaxReadBytes, SeekOrigin.Begin);
                    }

                    // 是否从文件中间开始读（此时首行可能被截断）
                    var skipFirst = fs.Position > 0;

                    using var reader = new StreamReader(fs, Encoding.UTF8);
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (skipFirst)
                        {
                            // 从中间截断时第一行可能不完整，丢掉
                            skipFirst = false;
                            continue;
                        }
                        if (line.Length > 0) lines.Add(line);
                    }
                }
                catch
                {
                    return result;
                }
            }

            var kw = keyword?.Trim();
            totalScanned = lines.Count;

            for (int i = lines.Count - 1; i >= 0 && result.Count < max; i--)
            {
                var raw = lines[i];
                if (!string.IsNullOrEmpty(kw) &&
                    raw.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                AuditRecord? record = null;
                try { record = JsonSerializer.Deserialize<AuditRecord>(raw); } catch { }
                result.Add(record ?? new AuditRecord { Detail = raw });
            }

            return result;
        }

        public long FileSize()
        {
            try { return File.Exists(_filePath) ? new FileInfo(_filePath).Length : 0; }
            catch { return 0; }
        }

        /// <summary>审计动作名（页面筛选下拉用）</summary>
        public static readonly string[] ActionNames =
        {
            "账户-封禁", "账户-解封", "账户-改元宝", "账户-改权限", "账户-重置密码",
            "账户-批量封禁", "账户-批量解封",
            "玩家-踢下线", "玩家-召唤",
            "系统-保存玩家数据", "系统-保存系统数据", "系统-垃圾回收",
            "系统-踢出所有玩家", "系统-重启服务器", "系统-修改配置",
            "全局-保存并生效"
        };
    }
}
