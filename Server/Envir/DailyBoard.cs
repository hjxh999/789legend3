using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Server.Envir
{
    /// <summary>
    /// 每日公告板奖励：每个城镇的公告板都能点，但同一账号每天只能领一次 200 商城币。
    /// 领取记录单独存 datas/DailyBoard.json，不改数据库结构（避免动 MirDB 的二进制 schema）。
    /// </summary>
    public static class DailyBoard
    {
        /// <summary>每日奖励的商城币数量。</summary>
        public const int RewardGameGold = 200;

        private static readonly string FilePath = "./datas/DailyBoard.json";
        private static readonly object Sync = new object();
        private static Dictionary<string, string> _claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            try
            {
                if (!File.Exists(FilePath)) return;

                string json = File.ReadAllText(FilePath);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                    _claims = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[公告板] 读取 DailyBoard.json 失败：{ex.Message}");
            }
        }

        private static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                File.WriteAllText(FilePath, JsonSerializer.Serialize(_claims, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[公告板] 写入 DailyBoard.json 失败：{ex.Message}");
            }
        }

        private static string Today()
        {
            var now = SEnvir.Now == DateTime.MinValue ? DateTime.Now : SEnvir.Now;
            return now.ToString("yyyy-MM-dd");
        }

        /// <summary>该账号今天是否已经领过（只读判断，不写盘）。</summary>
        public static bool HasClaimed(string accountKey)
        {
            if (string.IsNullOrEmpty(accountKey)) return true;

            lock (Sync)
            {
                EnsureLoaded();
                return _claims.TryGetValue(accountKey, out string day) && day == Today();
            }
        }

        /// <summary>尝试领取，成功返回 true 并落盘；当天已领返回 false。</summary>
        public static bool TryClaim(string accountKey)
        {
            return TryClaim(accountKey, "login");
        }

        /// <summary>按用途分开判重（login=每日登录，boss=每日首杀大 BOSS），互不影响。</summary>
        public static bool TryClaim(string accountKey, string kind)
        {
            if (string.IsNullOrEmpty(accountKey)) return false;
            if (string.IsNullOrEmpty(kind)) kind = "login";

            lock (Sync)
            {
                EnsureLoaded();

                string today = Today();
                string key = kind + ":" + accountKey;
                if (_claims.TryGetValue(key, out string day) && day == today) return false;

                _claims[key] = today;

                // 只保留当天的记录，避免文件随账号数无限增长
                var stale = new List<string>();
                foreach (var kv in _claims)
                    if (kv.Value != today) stale.Add(kv.Key);
                foreach (string k in stale) _claims.Remove(k);

                Save();
                return true;
            }
        }
    }
}
