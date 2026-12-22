using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Library;
using Zircon.Server.Models;
using Zircon.Server.Models.Monsters;

namespace Server.Envir
{
    /// <summary>
    /// 2.2.2 L：节日活动后台开关 + 立即执行 / 定时调度。
    /// 三个活动：复活节(Easter) / 万圣节(Halloween) / 圣诞节(Christmas)，相互独立，可单开、可组合、可同开。
    /// ini 语义不变：[System] 段只有 End（*EventEnd）三键，没有 Start；开始时间旁挂 datas/EventSchedule.json，不往 ini 硬塞 Start 键。
    /// 时间基准统一 SEnvir.Now（Time.Now 单调 Unspecified），不做 Utc/本地转换，无 8 小时偏移。
    /// 运行时直接赋值 Config.*EventEnd；MonsterObject 刷怪几率、Map 地图事件窗口每次判定读 Config，无缓存副本。
    /// </summary>
    public static class EventManager
    {
        private const string IniPath = "./datas/Server.ini";
        private const string SchedulePath = "./datas/EventSchedule.json";
        private static readonly object IniLock = new object();

        public sealed class ScheduleEntry
        {
            public bool Enabled { get; set; }
            public string Start { get; set; } = "";
            public string End { get; set; } = "";
            public string UpdatedBy { get; set; } = "";
            public string UpdatedAt { get; set; } = "";
        }

        public sealed class EventView
        {
            public string Key { get; set; } = "";
            public string Name { get; set; } = "";
            public string StartText { get; set; } = "";
            public string EndText { get; set; } = "";
            /// <summary>当前是否处于生效中（Active）。</summary>
            public bool Enabled { get; set; }
            /// <summary>Active 生效中 / Pending 待定时启动 / Closed 已关闭。</summary>
            public string State { get; set; } = "Closed";
            public string Note { get; set; } = "";
        }

        private static Dictionary<string, ScheduleEntry> _schedule = new Dictionary<string, ScheduleEntry>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;

        private static string DisplayName(string kind) => kind switch
        {
            "Easter" => "复活节",
            "Halloween" => "万圣节",
            "Christmas" => "圣诞节",
            _ => kind
        };

        private static string IniKey(string kind) => kind switch
        {
            "Easter" => "EasterEventEnd",
            "Halloween" => "HalloweenEventEnd",
            "Christmas" => "ChristmasEventEnd",
            _ => ""
        };

        private static DateTime CurrentEnd(string kind) => kind switch
        {
            "Easter" => Config.EasterEventEnd,
            "Halloween" => Config.HalloweenEventEnd,
            "Christmas" => Config.ChristmasEventEnd,
            _ => DateTime.MinValue
        };

        private static void SetCurrentEnd(string kind, DateTime end)
        {
            switch (kind)
            {
                case "Easter": Config.EasterEventEnd = end; break;
                case "Halloween": Config.HalloweenEventEnd = end; break;
                case "Christmas": Config.ChristmasEventEnd = end; break;
            }
        }

        private static string FormatEvent(DateTime dt) =>
            dt.ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture);

        private static bool TryParse(string s, out DateTime dt) =>
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);

        // ---------------- 持久化 ----------------

        private static void LoadSchedule()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (File.Exists(SchedulePath))
                {
                    var json = File.ReadAllText(SchedulePath);
                    var dict = JsonSerializer.Deserialize<Dictionary<string, ScheduleEntry>>(json,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (dict != null) _schedule = dict;
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[EVENT] 读取 EventSchedule.json 失败（退回 ini End 判定）：{ex.Message}");
                _schedule = new Dictionary<string, ScheduleEntry>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static void SaveSchedule()
        {
            try
            {
                var json = JsonSerializer.Serialize(_schedule, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SchedulePath, json);
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[EVENT] 写入 EventSchedule.json 失败：{ex.Message}");
            }
        }

        /// <summary>服务端启动后恢复：json 存在按 Start/End 区间恢复；json 缺失退回 ini End 判定。</summary>
        public static void Init()
        {
            LoadSchedule();
            // 注意：Init 在 EnvirLoop 给 SEnvir.Now 赋值之前调用，此时 Now 仍是 MinValue；
            // 直接 AddMinutes(-1) 会 DateTime 溢出。兜底改用 Time.Now（UtcNow + 秒表），与运行时同基准。
            var now = SEnvir.Now == DateTime.MinValue ? Time.Now : SEnvir.Now;
            foreach (var kind in new[] { "Easter", "Halloween", "Christmas" })
            {
                try
                {
                    if (!_schedule.TryGetValue(kind, out var entry) || entry == null) continue;

                    bool hasStart = TryParse(entry.Start, out var start);
                    bool hasEnd = TryParse(entry.End, out var end);
                    if (!hasEnd) continue;

                    if (now > end)
                    {
                        // 已过结束时间：视为已结束，End 置过去，不复活。
                        SetCurrentEnd(kind, now.AddMinutes(-1));
                        entry.Enabled = false;
                        continue;
                    }

                    if (hasStart && now < start)
                    {
                        // 定时待启动：Config.End 暂置过去，避免到点前提前刷怪；到点由 Tick 激活。
                        SetCurrentEnd(kind, now.AddMinutes(-1));
                        entry.Enabled = false;
                        continue;
                    }

                    // now ∈ [start, end]：恢复为已开启。
                    SetCurrentEnd(kind, end);
                    entry.Enabled = true;
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[EVENT] 恢复 {DisplayName(kind)} 状态异常：{ex.Message}");
                }
            }
            SaveSchedule();
        }

        // ---------------- 视图 ----------------

        public static List<EventView> GetAll()
        {
            LoadSchedule();
            var now = SEnvir.Now;
            var list = new List<EventView>();

            var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Easter"] = "影响刷怪几率（EasterEventChance）：怪物出生时按几率判定为复活节活动怪；End 在未来即生效，不受地图窗口限制。",
                ["Halloween"] = "除 End 外还需赶上地图 HalloweenEventTime 窗口（滚动 1 小时冷却）；窗口未到时已启用但暂不刷万圣怪。",
                ["Christmas"] = "除 End 外还需赶上地图 ChristmasEventTime 窗口（滚动 20 分钟冷却）；窗口未到时已启用但暂不刷圣诞怪。"
            };

            foreach (var kind in new[] { "Easter", "Halloween", "Christmas" })
            {
                var end = CurrentEnd(kind);
                string startText = "";
                string state = "Closed";
                bool enabled = now < end;

                if (_schedule.TryGetValue(kind, out var entry) && entry != null)
                {
                    if (TryParse(entry.Start, out var start)) startText = FormatEvent(start);
                    if (TryParse(entry.End, out var esched) && now > esched)
                    {
                        enabled = false; state = "Closed";
                    }
                    else if (TryParse(entry.Start, out var s) && now < s)
                    {
                        enabled = false; state = "Pending";
                    }
                    else if (enabled) state = "Active";
                }
                else
                {
                    state = enabled ? "Active" : "Closed";
                }

                list.Add(new EventView
                {
                    Key = kind,
                    Name = DisplayName(kind),
                    StartText = startText,
                    EndText = FormatEvent(end),
                    Enabled = enabled,
                    State = state,
                    Note = notes[kind]
                });
            }
            return list;
        }

        // ---------------- 操作 ----------------

        /// <summary>立即开始/关闭：开始时间置服务器真实 now（差 0 秒），当场激活，1 秒内生效。</summary>
        public static (bool Ok, string Message) Immediate(string kind, bool enabled, string by)
        {
            if (!IsKnown(kind)) return (false, "未知活动类型");
            var sw = Stopwatch.StartNew();
            var now = SEnvir.Now;

            try
            {
                if (enabled)
                {
                    var end = now.AddYears(1);
                    Activate(kind, now, end, "后台-立即", by, sw);
                }
                else
                {
                    Deactivate(kind, now, "后台-立即", by, sw);
                }
                return (true, $"{DisplayName(kind)}已{(enabled ? "开启" : "关闭")}，{sw.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                Rollback(kind);
                SEnvir.Log($"[EVENT] {DisplayName(kind)} 切换失败，已回滚：{ex.Message}");
                return (false, $"切换失败，已回滚：{ex.Message}");
            }
        }

        /// <summary>设定起止时间并注册：开始时间在未来则定时待启动，到点由 Tick 自动激活；区间已到则当场激活。</summary>
        public static (bool Ok, string Message) Schedule(string kind, string startText, string endText, string by)
        {
            if (!IsKnown(kind)) return (false, "未知活动类型");
            if (!TryParse(startText, out var start)) return (false, "开始时间格式无效（MM/dd/yyyy HH:mm:ss）");
            if (!TryParse(endText, out var end)) return (false, "结束时间格式无效（MM/dd/yyyy HH:mm:ss）");
            if (start > end) return (false, "开始时间不能晚于结束时间");

            var now = SEnvir.Now;
            try
            {
                var entry = GetOrCreate(kind);
                entry.Start = FormatEvent(start);
                entry.End = FormatEvent(end);
                entry.UpdatedBy = by;
                entry.UpdatedAt = FormatEvent(now);

                if (now >= start && now <= end)
                {
                    var sw = Stopwatch.StartNew();
                    Activate(kind, start, end, "后台-设定", by, sw);
                }
                else if (now < start)
                {
                    // 定时待启动：Config.End 暂置过去，不提前生效；ini End 也保持过去，到点再写。
                    SetCurrentEnd(kind, now.AddMinutes(-1));
                    entry.Enabled = false;
                    SaveSchedule();
                    SEnvir.Log($"[EVENT] {DisplayName(kind)}活动 已排程（来源：后台-定时，开始 {FormatEvent(start)}，结束 {FormatEvent(end)}）");
                    Broadcast($"{DisplayName(kind)}活动已排程，将于 {FormatEvent(start)} 自动开启");
                }
                else
                {
                    Deactivate(kind, now, "后台-设定", by, null);
                }
                return (true, "排程已保存");
            }
            catch (Exception ex)
            {
                Rollback(kind);
                SEnvir.Log($"[EVENT] {DisplayName(kind)} 排程失败，已回滚：{ex.Message}");
                return (false, $"切换失败，已回滚：{ex.Message}");
            }
        }

        /// <summary>主循环每帧调用：到期的待启动活动自动激活并公告。</summary>
        public static void Tick()
        {
            LoadSchedule();
            var now = SEnvir.Now;
            foreach (var kind in new[] { "Easter", "Halloween", "Christmas" })
            {
                try
                {
                    if (!_schedule.TryGetValue(kind, out var entry) || entry == null || entry.Enabled) continue;
                    if (!TryParse(entry.Start, out var start) || !TryParse(entry.End, out var end)) continue;
                    if (now < start || now > end) continue;

                    var sw = Stopwatch.StartNew();
                    Activate(kind, start, end, "后台-定时", entry.UpdatedBy, sw);
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[EVENT] {DisplayName(kind)} 定时激活异常：{ex.Message}");
                }
            }
        }

        // ---------------- 内部 ----------------

        private static bool IsKnown(string kind) =>
            kind == "Easter" || kind == "Halloween" || kind == "Christmas";

        private static ScheduleEntry GetOrCreate(string kind)
        {
            LoadSchedule();
            if (!_schedule.TryGetValue(kind, out var entry) || entry == null)
            {
                entry = new ScheduleEntry();
                _schedule[kind] = entry;
            }
            return entry;
        }

        private static void Activate(string kind, DateTime start, DateTime end, string source, string by, Stopwatch sw)
        {
            var prevEnd = CurrentEnd(kind);
            try
            {
                lock (IniLock)
                {
                    SetCurrentEnd(kind, end);
                    WriteIniKey(IniKey(kind), end);
                }

                var entry = GetOrCreate(kind);
                entry.Enabled = true;
                entry.Start = FormatEvent(start);
                entry.End = FormatEvent(end);
                entry.UpdatedBy = by;
                entry.UpdatedAt = FormatEvent(SEnvir.Now);
                SaveSchedule();

                sw?.Stop();
                var ms = sw?.ElapsedMilliseconds ?? 0;
                Broadcast($"{DisplayName(kind)}活动 已开启");
                SEnvir.Log($"[EVENT] {DisplayName(kind)}活动 已开启（来源：{source}，生效 {ms}ms）");
            }
            catch
            {
                SetCurrentEnd(kind, prevEnd);
                throw;
            }
        }

        private static void Deactivate(string kind, DateTime now, string source, string by, Stopwatch sw)
        {
            var past = now.AddMinutes(-1);
            lock (IniLock)
            {
                SetCurrentEnd(kind, past);
                WriteIniKey(IniKey(kind), past);
            }

            var (npc, mob, item) = Cleanup(kind);

            var entry = GetOrCreate(kind);
            entry.Enabled = false;
            entry.End = FormatEvent(past);
            entry.UpdatedBy = by;
            entry.UpdatedAt = FormatEvent(now);
            SaveSchedule();

            sw?.Stop();
            var ms = sw?.ElapsedMilliseconds ?? 0;
            Broadcast($"{DisplayName(kind)}活动 已关闭");
            SEnvir.Log($"[EVENT] {DisplayName(kind)}活动 已{(source == "后台-设定" ? "关闭" : "关闭")}（来源：{source}，生效 {ms}ms）" +
                       $"（清理 NPC {npc}、怪 {mob}、地面物品 {item}）");
        }

        private static void Rollback(string kind)
        {
            try
            {
                LoadSchedule();
                if (_schedule.TryGetValue(kind, out var entry) && entry != null && TryParse(entry.End, out var end))
                    SetCurrentEnd(kind, end);
            }
            catch { /* 回滚失败仅记录 */ }
        }

        /// <summary>关闭活动时只清理该活动生成物（对应标记的活动怪物）；未打活动标记的 NPC/地面物品/普通怪一律不动。返回 (NPC, 怪, 地面物品) 计数。</summary>
        private static (int Npc, int Mob, int Item) Cleanup(string kind)
        {
            int npc = 0, mob = 0, item = 0;
            foreach (var map in SEnvir.Maps.Values)
            {
                if (map?.Objects == null) continue;
                var targets = map.Objects.OfType<MonsterObject>()
                    .Where(m => kind switch
                    {
                        "Easter" => m.EasterEventMob,
                        "Halloween" => m.HalloweenEventMob || m is HalloweenMonster,
                        "Christmas" => m.ChristmasEventMob || m is ChristmasMonster,
                        _ => false
                    })
                    .ToList();

                foreach (var m in targets)
                {
                    try
                    {
                        map.RemoveObject(m);
                        SEnvir.ActiveObjects.Remove(m);
                        mob++;
                    }
                    catch (Exception ex)
                    {
                        SEnvir.Log($"[EVENT] 清理 {kind} 怪物异常：{ex.Message}");
                    }
                }
            }
            // 本版本活动 NPC / 活动地面物品无独立标记来源，不做无差别清理，计数为 0（避免误删玩家物品）。
            return (npc, mob, item);
        }

        private static void Broadcast(string text)
        {
            try
            {
                foreach (var p in SEnvir.Players)
                {
                    p?.Connection?.ReceiveChat(text, MessageType.Announcement);
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[EVENT] 活动公告发送异常：{ex.Message}");
            }
        }

        /// <summary>按行改写 ini 指定 [System] 键，保留注释、空行与其它键顺序；先做带时间戳备份。</summary>
        private static void WriteIniKey(string key, DateTime end)
        {
            List<string> lines = File.Exists(IniPath)
                ? File.ReadAllLines(IniPath).ToList()
                : new List<string>();

            if (File.Exists(IniPath))
            {
                var bak = IniPath + $".bak-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Copy(IniPath, bak, true);
            }

            int sysStart = lines.FindIndex(l => l.Trim().Equals("[System]", StringComparison.OrdinalIgnoreCase));
            if (sysStart < 0)
            {
                lines.Add("");
                lines.Add("[System]");
                sysStart = lines.Count - 1;
            }

            int sysEnd = lines.Count;
            for (int i = sysStart + 1; i < lines.Count; i++)
            {
                if (lines[i].Trim().StartsWith("[")) { sysEnd = i; break; }
            }

            int keyIdx = -1;
            for (int i = sysStart + 1; i < sysEnd; i++)
            {
                if (lines[i].Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    keyIdx = i;
                    break;
                }
            }

            string entry = $"{key}={FormatEvent(end)}";
            if (keyIdx >= 0) lines[keyIdx] = entry;
            else lines.Insert(sysEnd, entry);

            File.WriteAllLines(IniPath, lines);
        }
    }
}
