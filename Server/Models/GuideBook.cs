using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Library.SystemModels;
using Server.Envir;
using S = Library.Network.ServerPackets;

namespace Zircon.Server.Models
{
    /// <summary>
    /// 新手指引（C215）。文案存于 ./datas/Database/新手指引.txt，服务端启动后首次访问即载入，文件改动后自动重载。
    /// 文案格式：# 章节 / ## 分组 / ### 条目（条目下的普通行是正文），文件开头到第一个 # 之前是欢迎语。
    /// 对话框正文仍由客户端按 [文字:按钮ID] 解析，所以分页/搜索全部在服务端拼好文本下发。
    /// </summary>
    public static class GuideBook
    {
        public const string GuideName = "新手指引";

        private const string GuideFile = "./datas/Database/新手指引.txt";
        private const int KeyHome = 9001;
        private const int KeyBack = 9002;
        private const int KeyPrayerRebellion = 9003;

        // C216：全地图总览（运行时从 MapInfoList 生成，不写进 txt）
        private const int MapSectionKey = 40000;      // 地图总览首页
        private const int MapPageBase = 41000;        // 41000 + 分类*100 + 页码
        private const int MapEntryBase = 100000;      // 100000 + 地图 Index
        private const int MapPageSize = 30;

        private static readonly string[] MapCategories =
        {
            "城池村镇", "洞穴宫殿", "野外原野", "海岛特殊", "其他地域"
        };

        private sealed class RouteStep
        {
            public string Name = string.Empty;   // 相邻地图名
            public string Way = string.Empty;    // 进入方式（省界门 / 洞口 / 下层入口…）
            public string Cond = string.Empty;   // 通过条件（需某物品 / 需先清怪）
        }

        private sealed class MapEntry
        {
            public int Index;
            public string Name = string.Empty;
            public string FileName = string.Empty;
            public int Min;
            public int Max;
            public int Category;
            public int MonsterMin;
            public int MonsterMax;
            public readonly List<string> Npcs = new List<string>();
            // C217：可达性（运行时从连接点与 NPC 传送页推导，不写死文案）
            public readonly List<RouteStep> Ins = new List<RouteStep>();    // 从这些图能走进本图
            public readonly List<RouteStep> Outs = new List<RouteStep>();   // 从本图能走去哪儿
            public readonly List<string> TpNpcs = new List<string>();       // 能把玩家送到本图的 NPC
            public readonly List<string> Family = new List<string>();       // 同片区（名字前两字相同的姊妹图）
            public int TpStoneCount;                                        // 其中城镇「传送石」的处数
            public bool GmOnly;
        }

        private static List<MapEntry> _maps;
        private static int _mapStampCount = -1;
        private static DateTime _mapStampTime = DateTime.MinValue;

        public sealed class Node
        {
            public int Key;
            public int ParentKey;
            public int Depth;
            public string Name = string.Empty;
            public readonly StringBuilder Body = new StringBuilder();
            public readonly List<Node> Children = new List<Node>();
        }

        private static DateTime _stamp = DateTime.MinValue;
        private static string _welcome = string.Empty;
        private static readonly List<Node> _sections = new List<Node>();
        private static readonly Dictionary<int, Node> _index = new Dictionary<int, Node>();
        private static string _error = string.Empty;

        #region 载入

        private static void EnsureLoaded()
        {
            try
            {
                DateTime stamp = File.Exists(GuideFile) ? File.GetLastWriteTime(GuideFile) : DateTime.MinValue;

                if (stamp == _stamp && _index.Count > 0)
                    return;

                Parse();

                _stamp = stamp;
            }
            catch (Exception ex)
            {
                _error = ex.Message;
            }
        }

        private static void Parse()
        {
            _welcome = string.Empty;
            _sections.Clear();
            _index.Clear();
            _error = string.Empty;

            if (!File.Exists(GuideFile))
            {
                _welcome = "（未找到指引文本 datas/Database/新手指引.txt）";
                return;
            }

            string[] lines = File.ReadAllLines(GuideFile, Encoding.UTF8);

            Node section = null;
            Node group = null;
            Node entry = null;

            StringBuilder welcome = new StringBuilder();

            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();

                if (line.StartsWith("### "))
                {
                    Node node = new Node { Name = line.Substring(4).Trim(), Depth = 3 };

                    if (group == null)
                    {
                        if (section == null)
                        {
                            section = new Node { Name = "其他", Depth = 1 };
                            _sections.Add(section);
                        }

                        group = new Node { Name = "其他", Depth = 2 };
                        section.Children.Add(group);
                    }

                    group.Children.Add(node);
                    entry = node;
                    continue;
                }

                if (line.StartsWith("## "))
                {
                    Node node = new Node { Name = line.Substring(3).Trim(), Depth = 2 };

                    if (section == null)
                    {
                        section = new Node { Name = "其他", Depth = 1 };
                        _sections.Add(section);
                    }

                    section.Children.Add(node);
                    group = node;
                    entry = null;
                    continue;
                }

                if (line.StartsWith("# "))
                {
                    section = new Node { Name = line.Substring(2).Trim(), Depth = 1 };
                    _sections.Add(section);
                    group = null;
                    entry = null;
                    continue;
                }

                if (entry != null)
                {
                    if (entry.Body.Length > 0)
                        entry.Body.Append('\n');

                    entry.Body.Append(line);
                }
                else if (section == null)
                {
                    if (welcome.Length > 0)
                        welcome.Append('\n');

                    welcome.Append(line);
                }
            }

            _welcome = welcome.ToString().Trim();

            // 分配稳定按钮 ID：章节 1000+，分组 2000+，条目 3000+
            int g = 0, e = 0;

            for (int i = 0; i < _sections.Count; i++)
            {
                Node sec = _sections[i];
                sec.Key = 1000 + i;
                sec.ParentKey = KeyHome;
                _index[sec.Key] = sec;

                foreach (Node grp in sec.Children)
                {
                    grp.Key = 2000 + g++;
                    grp.ParentKey = sec.Key;
                    _index[grp.Key] = grp;

                    foreach (Node en in grp.Children)
                    {
                        en.Key = 3000 + e++;
                        en.ParentKey = grp.Key;
                        _index[en.Key] = en;
                    }
                }
            }
        }

        #endregion

        #region 渲染

        public static string Home()
        {
            EnsureLoaded();

            StringBuilder sb = new StringBuilder();

            sb.Append("◆ 新手指引\n");

            if (!string.IsNullOrEmpty(_welcome))
                sb.Append('\n').Append(_welcome).Append('\n');

            if (!string.IsNullOrEmpty(_error))
                sb.Append("\n（指引载入出错：").Append(_error).Append("）\n");

            sb.Append("\n◆ 目录\n");

            for (int i = 0; i < _sections.Count; i++)
            {
                sb.Append(' ').Append("├─ ").Append('[').Append(_sections[i].Name).Append(':').Append(_sections[i].Key).Append("]\n");
            }

            // C216：全地图总览固定排在目录最后一项
            sb.Append(" └─ [地图总览（全部地图索引）:").Append(MapSectionKey).Append("]\n");

            sb.Append("\n聊天框下方的搜索框可以直接输入地图名，比如「比奇」「义马林」「神宫」。\n");
            sb.Append("[祈祷天地反转:").Append(KeyPrayerRebellion).Append("]\n");
            sb.Append("[离开:0]");

            return sb.ToString();
        }

        public static string Show(int key)
        {
            EnsureLoaded();

            if (key == MapSectionKey)
                return MapHome();

            if (key >= MapEntryBase)
            {
                EnsureMaps();

                if (_maps == null) return MapHome();

                foreach (MapEntry entry in _maps)
                    if (entry.Index == key - MapEntryBase) return RenderMapEntry(entry);

                return MapHome();
            }

            if (key >= MapPageBase && key < MapEntryBase)
            {
                int offset = key - MapPageBase;

                return RenderMapCategory(offset / 100, offset % 100);
            }

            Node node;

            if (key == KeyHome || !_index.TryGetValue(key, out node))
                return Home();

            if (node.Depth == 1)
                return RenderSection(node);

            if (node.Depth == 2)
                return RenderGroup(node);

            return RenderEntry(node);
        }

        private static string BreadCrumb(int key)
        {
            Node node;
            List<string> names = new List<string>();

            if (!_index.TryGetValue(key, out node))
                return string.Empty;

            while (node != null)
            {
                names.Insert(0, node.Name);
                _index.TryGetValue(node.ParentKey, out node);
            }

            return string.Join(" › ", names);
        }

        private static string RenderSection(Node section)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append("◆ ").Append(BreadCrumb(section.Key)).Append('\n');
            sb.Append("\n选择要查看的分组：\n");

            for (int i = 0; i < section.Children.Count; i++)
            {
                Node grp = section.Children[i];
                bool last = i == section.Children.Count - 1;

                sb.Append(' ').Append(last ? "└─ " : "├─ ").Append('[').Append(grp.Name).Append(':').Append(grp.Key).Append("]\n");
            }

            sb.Append("\n[回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        private static string RenderGroup(Node group)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append("◆ ").Append(BreadCrumb(group.Key)).Append('\n');
            sb.Append("\n");

            int count = group.Children.Count;

            for (int i = 0; i < count; i++)
            {
                Node en = group.Children[i];
                bool last = i == count - 1;

                sb.Append(last ? " └─ " : " ├─ ").Append('[').Append(en.Name).Append(':').Append(en.Key).Append("]\n");
            }

            sb.Append("\n[返回上级:").Append(KeyBack).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        private static string RenderEntry(Node entry)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append("◆ ").Append(BreadCrumb(entry.Key)).Append('\n');
            sb.Append('\n');

            string body = entry.Body.ToString().Trim();

            if (body.Length == 0)
                body = "（此条目暂无正文，可在 新手指引.txt 里补充）";

            sb.Append(body);
            sb.Append("\n\n[返回上级:").Append(KeyBack).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        public static string Search(string query)
        {
            EnsureLoaded();

            query = (query ?? string.Empty).Trim();

            if (query.Length == 0)
                return Home();

            List<Node> hits = new List<Node>();

            foreach (Node en in _index.Values.Where(x => x.Depth == 3))
            {
                if (en.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    en.Body.ToString().IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    hits.Add(en);
            }

            // 章节/分组名也能搜到，直接给分组页
            List<Node> groupHits = _index.Values
                .Where(x => x.Depth < 3 && x.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(x => x.Depth)
                .ToList();

            // C216：地图库先搜 —— 玩家找后期图基本靠图名，命中就直接进详情
            EnsureMaps();

            List<MapEntry> mapHits = new List<MapEntry>();

            if (_maps != null)
            {
                foreach (MapEntry entry in _maps)
                {
                    if (entry.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    mapHits.Add(entry);
                }

                // 完全同名的排最前，其次名字短的（"义马林东部"优于"义马林东部废墟"）
                mapHits.Sort((a, b) =>
                {
                    int ea = a.Name == query ? 0 : 1;
                    int eb = b.Name == query ? 0 : 1;

                    if (ea != eb) return ea - eb;

                    return a.Name.Length.CompareTo(b.Name.Length);
                });
            }

            int textHitCount = hits.Count + groupHits.Count;

            if (mapHits.Count > 0 && textHitCount == 0)
                return SearchMaps(mapHits, query, 0);

            StringBuilder sb = new StringBuilder();

            sb.Append("◆ 搜索：").Append(query).Append('\n');

            if (mapHits.Count == 0 && textHitCount == 0)
            {
                sb.Append("\n没有找到相关的地图或指引。\n换个关键词试试，比如「比奇」「义马林」「神殿」「精炼」。\n");
                sb.Append("\n[地图总览:").Append(MapSectionKey).Append("] [回到目录:").Append(KeyHome).Append("]");
                return sb.ToString();
            }

            sb.Append('\n');

            int shown = 0;

            foreach (MapEntry entry in mapHits)
            {
                if (shown++ >= 20) break;
                sb.Append(" ├─ [").Append(entry.Name).Append("（").Append(MapCategories[entry.Category]).Append("·地图）:").Append(MapEntryBase + entry.Index).Append("]\n");
            }

            foreach (Node grp in groupHits)
            {
                if (shown++ >= 20) break;
                sb.Append(" ├─ [").Append(grp.Name).Append(" （").Append(grp.Depth == 1 ? "章节" : "分组").Append("）:").Append(grp.Key).Append("]\n");
            }

            foreach (Node en in hits)
            {
                if (shown++ >= 20) break;

                Node parent;
                string groupName = _index.TryGetValue(en.ParentKey, out parent) ? parent.Name : string.Empty;

                sb.Append(" ├─ [").Append(en.Name).Append(" （").Append(groupName).Append("）:").Append(en.Key).Append("]\n");
            }

            if (mapHits.Count + textHitCount > 20)
                sb.Append(" （还有更多结果，请输入更精确的关键词）\n");

            sb.Append("\n[地图总览:").Append(MapSectionKey).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        #endregion

        #region 地图总览（C216：运行时从地图库生成，覆盖全部地图）

        /// <summary>每 2 分钟或地图数量变化时重建一次，避免玩家看到过期目录。</summary>
        private static void EnsureMaps()
        {
            try
            {
                if (SEnvir.MapInfoList == null) return;

                int count = SEnvir.MapInfoList.Count;

                if (_maps != null && count == _mapStampCount && (DateTime.Now - _mapStampTime).TotalSeconds < 120)
                    return;

                List<MapEntry> list = new List<MapEntry>();
                Dictionary<int, MapEntry> byIndex = new Dictionary<int, MapEntry>();

                foreach (MapInfo mi in SEnvir.MapInfoList.Binding)
                {
                    if (mi == null || string.IsNullOrWhiteSpace(mi.Description)) continue;

                    MapEntry entry = new MapEntry
                    {
                        Index = mi.Index,
                        Name = mi.Description.Trim(),
                        FileName = mi.FileName ?? string.Empty,
                        Min = mi.MinimumLevel,
                        Max = mi.MaximumLevel,
                        Category = ClassifyMap(mi.Description),
                    };

                    list.Add(entry);
                    byIndex[mi.Index] = entry;
                }

                if (SEnvir.NPCInfoList != null)
                {
                    foreach (NPCInfo npc in SEnvir.NPCInfoList.Binding)
                    {
                        if (npc == null || npc.Region == null || npc.Region.Map == null) continue;
                        if (string.IsNullOrWhiteSpace(npc.NPCName)) continue;

                        MapEntry entry;
                        if (!byIndex.TryGetValue(npc.Region.Map.Index, out entry)) continue;
                        if (entry.Npcs.Contains(npc.NPCName)) continue;

                        entry.Npcs.Add(npc.NPCName);
                    }
                }

                // 怪物等级区间：玩家判断"这张图我现在能不能去"最直接的依据（比进图门槛准）
                if (SEnvir.RespawnInfoList != null)
                {
                    foreach (RespawnInfo respawn in SEnvir.RespawnInfoList.Binding)
                    {
                        if (respawn == null || respawn.Monster == null || respawn.Region == null || respawn.Region.Map == null) continue;

                        MapEntry entry;
                        if (!byIndex.TryGetValue(respawn.Region.Map.Index, out entry)) continue;

                        int level = respawn.Monster.Level;

                        if (level <= 0) continue;

                        if (entry.MonsterMin == 0 || level < entry.MonsterMin) entry.MonsterMin = level;
                        if (level > entry.MonsterMax) entry.MonsterMax = level;
                    }
                }

                list.Sort((a, b) => a.Index.CompareTo(b.Index));

                // C217：入边/出边 —— 直接读地图连接点（MovementInfo），不再靠死文案
                if (SEnvir.MovementInfoList != null)
                {
                    foreach (MovementInfo mv in SEnvir.MovementInfoList.Binding)
                    {
                        if (mv == null || mv.SourceRegion == null || mv.DestinationRegion == null) continue;
                        if (mv.SourceRegion.Map == null || mv.DestinationRegion.Map == null) continue;
                        if (mv.SourceRegion.Map.Index == mv.DestinationRegion.Map.Index) continue;

                        MapEntry se, de;
                        if (!byIndex.TryGetValue(mv.SourceRegion.Map.Index, out se)) continue;
                        if (!byIndex.TryGetValue(mv.DestinationRegion.Map.Index, out de)) continue;
                        if (se.Name == de.Name) continue;   // 同名分图（城内 0_000/0_001…）之间不算路线

                        string way = IconName(mv.Icon);
                        string cond = ConditionText(mv);

                        AddStep(de.Ins, se.Name, way, cond);
                        AddStep(se.Outs, de.Name, way, cond);
                    }
                }

                // C217：传送 —— 从 NPC 的对话页往下扒 Teleport 动作，找出"谁能把玩家送到本图"
                if (SEnvir.NPCInfoList != null)
                {
                    Dictionary<int, HashSet<int>> memo = new Dictionary<int, HashSet<int>>();

                    foreach (NPCInfo npc in SEnvir.NPCInfoList.Binding)
                    {
                        if (npc == null || npc.EntryPage == null) continue;
                        if (string.IsNullOrWhiteSpace(npc.NPCName)) continue;

                        HashSet<int> dests = CollectTeleports(npc.EntryPage, 0, memo, new HashSet<int>());
                        if (dests.Count == 0) continue;

                        string label = CleanNpcName(npc.NPCName);
                        bool stone = label.IndexOf("传送石", StringComparison.Ordinal) >= 0;

                        foreach (int mapIndex in dests)
                        {
                            MapEntry entry;
                            if (!byIndex.TryGetValue(mapIndex, out entry)) continue;

                            if (stone) entry.TpStoneCount++;
                            else if (!entry.TpNpcs.Contains(label)) entry.TpNpcs.Add(label);
                        }
                    }
                }

                foreach (MapEntry entry in list)
                {
                    string upName = entry.Name.ToUpperInvariant();
                    string upFile = entry.FileName.ToUpperInvariant();

                    if (upName.IndexOf("GM", StringComparison.Ordinal) >= 0 || upFile.StartsWith("GM", StringComparison.Ordinal))
                        entry.GmOnly = true;
                }

                // 同一名字的重复分图（城内 0_000/0_001…）合并显示，只留第一个
                List<MapEntry> dedup = new List<MapEntry>();
                HashSet<string> names = new HashSet<string>();

                foreach (MapEntry entry in list)
                {
                    string key = entry.Name + "|" + entry.Category;

                    if (!names.Add(key)) continue;

                    dedup.Add(entry);
                }

                _maps = dedup;
                _mapStampCount = count;
                _mapStampTime = DateTime.Now;

                // 同片区：名字前两字相同的姊妹图（义马林X部 / 比奇X / 潘夜X…），方便玩家理解地图群
                Dictionary<string, List<string>> families = new Dictionary<string, List<string>>();

                foreach (MapEntry entry in _maps)
                {
                    string key = entry.Name.Length >= 2 ? entry.Name.Substring(0, 2) : entry.Name;

                    if (!families.ContainsKey(key)) families[key] = new List<string>();

                    families[key].Add(entry.Name);
                }

                foreach (MapEntry entry in _maps)
                {
                    string key = entry.Name.Length >= 2 ? entry.Name.Substring(0, 2) : entry.Name;
                    List<string> siblings = families[key];

                    if (siblings.Count < 3) continue;

                    foreach (string s in siblings)
                        entry.Family.Add(s);
                }
            }
            catch
            {
            }
        }

        private static void AddStep(List<RouteStep> list, string name, string way, string cond)
        {
            foreach (RouteStep s in list)
                if (s.Name == name && s.Way == way) return;

            list.Add(new RouteStep { Name = name, Way = way, Cond = cond });
        }

        private static string IconName(Library.MapIcon icon)
        {
            switch (icon)
            {
                case Library.MapIcon.Province: return "省界门";
                case Library.MapIcon.Cave: return "洞口";
                case Library.MapIcon.Down: return "下层入口";
                case Library.MapIcon.Up: return "上层入口";
                case Library.MapIcon.Building: return "建筑门";
                case Library.MapIcon.Exit: return "出口";
                default: return "通道";
            }
        }

        private static string ConditionText(MovementInfo mv)
        {
            if (mv.NeedItem != null && !string.IsNullOrWhiteSpace(mv.NeedItem.ItemName))
                return "，需" + mv.NeedItem.ItemName;

            if (mv.NeedSpawn != null && mv.NeedSpawn.Monster != null && !string.IsNullOrWhiteSpace(mv.NeedSpawn.Monster.MonsterName))
                return "，需先清掉" + mv.NeedSpawn.Monster.MonsterName;

            return string.Empty;
        }

        private static string CleanNpcName(string name)
        {
            StringBuilder sb = new StringBuilder();

            foreach (char ch in name.Trim())
            {
                if (ch == '『' || ch == '』' || ch == '「' || ch == '」' || ch == '_' || ch == '【' || ch == '】') continue;
                sb.Append(ch);
            }

            string s = sb.ToString().Trim();

            return s.Length == 0 ? name.Trim() : s;
        }

        /// <summary>页面自身及子页面里的 Teleport 目标图（带缓存，深度限 4 层，防环）。</summary>
        private static HashSet<int> CollectTeleports(NPCPage page, int depth, Dictionary<int, HashSet<int>> memo, HashSet<int> stack)
        {
            HashSet<int> cached;

            if (memo.TryGetValue(page.Index, out cached)) return cached;

            HashSet<int> set = new HashSet<int>();

            if (depth < 4 && stack.Add(page.Index))
            {
                try
                {
                    if (page.Actions != null)
                    {
                        foreach (NPCAction a in page.Actions)
                        {
                            if (a == null || a.ActionType != NPCActionType.Teleport) continue;
                            if (a.MapParameter1 == null) continue;

                            set.Add(a.MapParameter1.Index);
                        }
                    }

                    if (page.Buttons != null)
                    {
                        foreach (NPCButton b in page.Buttons)
                        {
                            if (b == null || b.DestinationPage == null) continue;

                            set.UnionWith(CollectTeleports(b.DestinationPage, depth + 1, memo, stack));
                        }
                    }
                }
                finally
                {
                    stack.Remove(page.Index);
                }
            }

            memo[page.Index] = set;

            return set;
        }

        private static int ClassifyMap(string name)
        {
            if (name.IndexOf("洞", StringComparison.Ordinal) >= 0
                || name.IndexOf("窟", StringComparison.Ordinal) >= 0
                || name.IndexOf("殿", StringComparison.Ordinal) >= 0
                || name.IndexOf("宫", StringComparison.Ordinal) >= 0
                || name.IndexOf("塔", StringComparison.Ordinal) >= 0
                || name.IndexOf("墓", StringComparison.Ordinal) >= 0
                || name.IndexOf("陵", StringComparison.Ordinal) >= 0
                || name.IndexOf("庙", StringComparison.Ordinal) >= 0
                || name.IndexOf("祠", StringComparison.Ordinal) >= 0
                || name.IndexOf("地牢", StringComparison.Ordinal) >= 0
                || name.IndexOf("迷宫", StringComparison.Ordinal) >= 0
                || name.IndexOf("地监", StringComparison.Ordinal) >= 0
                || name.IndexOf("遗址", StringComparison.Ordinal) >= 0
                || name.IndexOf("炼狱", StringComparison.Ordinal) >= 0)
                return 1;

            if (name.IndexOf("城", StringComparison.Ordinal) >= 0
                || name.IndexOf("镇", StringComparison.Ordinal) >= 0
                || name.IndexOf("村", StringComparison.Ordinal) >= 0
                || name.IndexOf("县", StringComparison.Ordinal) >= 0
                || name.IndexOf("道馆", StringComparison.Ordinal) >= 0
                || name.IndexOf("乐园", StringComparison.Ordinal) >= 0)
                return 0;

            if (name.IndexOf("林", StringComparison.Ordinal) >= 0
                || name.IndexOf("原", StringComparison.Ordinal) >= 0
                || name.IndexOf("野", StringComparison.Ordinal) >= 0
                || name.IndexOf("谷", StringComparison.Ordinal) >= 0
                || name.IndexOf("坡", StringComparison.Ordinal) >= 0
                || name.IndexOf("漠", StringComparison.Ordinal) >= 0
                || name.IndexOf("沙", StringComparison.Ordinal) >= 0
                || name.IndexOf("滩", StringComparison.Ordinal) >= 0
                || name.IndexOf("岭", StringComparison.Ordinal) >= 0
                || name.IndexOf("山", StringComparison.Ordinal) >= 0
                || name.IndexOf("沼", StringComparison.Ordinal) >= 0
                || name.IndexOf("荒", StringComparison.Ordinal) >= 0
                || name.IndexOf("桥", StringComparison.Ordinal) >= 0
                || name.IndexOf("路", StringComparison.Ordinal) >= 0)
                return 2;

            if (name.IndexOf("岛", StringComparison.Ordinal) >= 0
                || name.IndexOf("海", StringComparison.Ordinal) >= 0
                || name.IndexOf("船", StringComparison.Ordinal) >= 0
                || name.IndexOf("舰", StringComparison.Ordinal) >= 0
                || name.IndexOf("湖", StringComparison.Ordinal) >= 0)
                return 3;

            return 4;
        }

        private static int CountCategory(int cat)
        {
            if (_maps == null) return 0;

            int n = 0;

            foreach (MapEntry entry in _maps)
                if (entry.Category == cat) n++;

            return n;
        }

        private static List<MapEntry> CategoryMaps(int cat)
        {
            List<MapEntry> list = new List<MapEntry>();

            if (_maps == null) return list;

            foreach (MapEntry entry in _maps)
                if (entry.Category == cat) list.Add(entry);

            return list;
        }

        /// <summary>地图总览首页：分类入口。</summary>
        public static string MapHome()
        {
            EnsureMaps();

            StringBuilder sb = new StringBuilder();

            sb.Append("◆ 地图总览\n\n");
            sb.Append("这里收录本服全部 ").Append(_maps == null ? 0 : _maps.Count).Append(" 张地图，按地域归类，后期地图也在里面。\n");
            sb.Append("找图不用翻目录：在下面搜索框直接打图名，比如「义马林」「雪域」「神宫」。\n\n");

            for (int i = 0; i < MapCategories.Length; i++)
            {
                bool last = i == MapCategories.Length - 1;

                sb.Append(' ').Append(last ? "└─ " : "├─ ")
                    .Append('[').Append(MapCategories[i])
                    .Append("（").Append(CountCategory(i)).Append(" 张）")
                    .Append(':').Append(MapPageBase + i * 100).Append("]\n");
            }

            sb.Append("\n[回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        /// <summary>某个分类的一页：每页 MapPageSize 张，底部带翻页。</summary>
        private static string RenderMapCategory(int cat, int page)
        {
            EnsureMaps();

            if (cat < 0 || cat >= MapCategories.Length) return MapHome();

            List<MapEntry> list = CategoryMaps(cat);
            int total = list.Count;
            int pages = Math.Max(1, (total + MapPageSize - 1) / MapPageSize);

            if (page < 0) page = 0;
            if (page >= pages) page = pages - 1;

            StringBuilder sb = new StringBuilder();

            sb.Append("◆ 地图总览 › ").Append(MapCategories[cat]);
            sb.Append("（共 ").Append(total).Append(" 张，第 ").Append(page + 1).Append('/').Append(pages).Append(" 页）\n\n");

            int start = page * MapPageSize;
            int end = Math.Min(total, start + MapPageSize);

            if (total == 0)
                sb.Append(" 这个分类下暂时没有地图。\n");

            for (int i = start; i < end; i++)
            {
                MapEntry entry = list[i];
                bool last = i == end - 1;

                sb.Append(' ').Append(last ? "└─ " : "├─ ")
                    .Append('[').Append(entry.Name)
                    .Append(':').Append(MapEntryBase + entry.Index).Append("]\n");
            }

            sb.Append('\n');

            if (page > 0)
                sb.Append('[').Append("上一页:").Append(MapPageBase + cat * 100 + page - 1).Append("] ");

            if (page < pages - 1)
                sb.Append('[').Append("下一页:").Append(MapPageBase + cat * 100 + page + 1).Append("] ");

            sb.Append("[地图总览:").Append(MapSectionKey).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        /// <summary>单张地图的详情页：文件、等级门槛、NPC、人工说明（txt 里同名条目）。</summary>
        private static string RenderMapEntry(MapEntry entry)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append("◆ 地图总览 › ").Append(MapCategories[entry.Category]).Append(" › ").Append(entry.Name).Append('\n');
            sb.Append('\n');

            sb.Append("地图文件：").Append(string.IsNullOrEmpty(entry.FileName) ? "—" : entry.FileName).Append('\n');

            if (entry.Min > 0 && entry.Max > 0)
                sb.Append("等级要求：").Append(entry.Min).Append(" ~ ").Append(entry.Max).Append(" 级\n");
            else if (entry.Min > 0)
                sb.Append("等级要求：").Append(entry.Min).Append(" 级以上\n");
            else if (entry.Max > 0)
                sb.Append("等级要求：").Append(entry.Max).Append(" 级以下\n");
            else
                sb.Append("等级要求：无限制\n");

            if (entry.MonsterMin > 0)
            {
                sb.Append("怪物等级：");

                if (entry.MonsterMax > entry.MonsterMin)
                    sb.Append(entry.MonsterMin).Append(" ~ ").Append(entry.MonsterMax).Append(" 级（按刷新怪判定难度）\n");
                else
                    sb.Append(entry.MonsterMin).Append(" 级（按刷新怪判定难度）\n");
            }
            else
            {
                sb.Append("怪物等级：此图无常规刷怪（可能是城镇、过场或特殊场景）\n");
            }

            if (entry.Npcs.Count == 0)
            {
                sb.Append("地图 NPC：无\n");
            }
            else
            {
                sb.Append("地图 NPC（").Append(entry.Npcs.Count).Append("）：\n");

                for (int i = 0; i < entry.Npcs.Count; i++)
                {
                    if (i >= 8)
                    {
                        sb.Append("  · 另有 ").Append(entry.Npcs.Count - 8).Append(" 个 NPC（页面上只列前 8 个）\n");
                        break;
                    }

                    sb.Append("  · ").Append(entry.Npcs[i]).Append('\n');
                }
            }

            // txt 里有同名条目就把人工说明接上来，自动索引 + 人工讲解两不误
            EnsureLoaded();

            Node note = _index.Values.FirstOrDefault(x => x.Depth == 3 && x.Name == entry.Name);

            if (note != null && note.Body.Length > 0)
            {
                sb.Append("\n说明：\n").Append(note.Body.ToString().Trim()).Append('\n');
            }

            if (entry.Family.Count > 0)
            {
                sb.Append("\n同片区：");

                int famShown = 0;

                foreach (string sibling in entry.Family)
                {
                    if (famShown++ >= 8) { sb.Append(" 等 ").Append(entry.Family.Count).Append(" 张"); break; }

                    if (famShown > 1) sb.Append('、');

                    if (sibling == entry.Name) sb.Append('【').Append(sibling).Append('】');
                    else sb.Append(sibling);
                }

                sb.Append('\n');
            }

            AppendRoute(sb, entry);

            sb.Append("\n[返回分类:").Append(MapPageBase + entry.Category * 100).Append("] [地图总览:").Append(MapSectionKey).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        /// <summary>
        /// C217：怎么去 —— 上一级地图（可多条）、从本图能去哪儿、传送石/指定 NPC、不开放提示。
        /// 全部来自库里的连接点与 NPC 对话页，任何一条没有就不写，避免"GM 地图也能传送"这种假话。
        /// </summary>
        private static void AppendRoute(StringBuilder sb, MapEntry entry)
        {
            sb.Append("\n怎么去：\n");

            if (entry.GmOnly)
            {
                sb.Append(" ⚠ GM 专用地图，不对玩家开放。\n");
                return;
            }

            bool shop = entry.Name.EndsWith("店", StringComparison.Ordinal);

            // 门是双向的（雪域小镇 ↔ 北部路/比奇城…），两边名字完全一样就只列一次，别让玩家读两遍
            bool bothWays = entry.Ins.Count > 0 && entry.Outs.Count > 0 && SameNeighbours(entry.Ins, entry.Outs);

            if (bothWays)
            {
                sb.Append(" 相连地图（门是双向的，走过去可原路返回）：\n");
                AppendStepsByWay(sb, entry.Ins);
            }
            else
            {
                if (entry.Ins.Count > 0)
                {
                    sb.Append(" 上一级地图（从这些图的门可以走进本图）：\n");
                    AppendStepsByWay(sb, entry.Ins);
                }

                if (entry.Outs.Count > 0)
                {
                    sb.Append(" 从本图可以前往：\n");
                    AppendStepsByWay(sb, entry.Outs);
                }
            }

            if (entry.TpStoneCount > 0)
                sb.Append(" 传送：城镇的【传送石】—（").Append(entry.TpStoneCount).Append(" 处，选本图即可直达）\n");

            if (entry.TpNpcs.Count > 0)
            {
                sb.Append(" 传送：指定 NPC —");

                int shown = 0;

                foreach (string npc in entry.TpNpcs)
                {
                    if (shown++ >= 4) { sb.Append(" 等 ").Append(entry.TpNpcs.Count).Append(" 个"); break; }

                    if (shown > 1) sb.Append('、');
                    sb.Append('【').Append(npc).Append('】');
                }

                sb.Append('\n');
            }

            if (shop && entry.Ins.Count == 0)
                sb.Append(" 本图是城内店铺，在所属城镇里直接走进去。\n");
            else if (entry.Ins.Count == 0 && entry.TpStoneCount == 0 && entry.TpNpcs.Count == 0)
                sb.Append(" ⚠ 本图没有配置入口，正常玩法走不进来（只能由 GM 传送）。\n");
        }

        private static bool SameNeighbours(List<RouteStep> a, List<RouteStep> b)
        {
            if (a.Count == 0 || b.Count == 0) return false;

            HashSet<string> na = new HashSet<string>();
            HashSet<string> nb = new HashSet<string>();

            foreach (RouteStep s in a) na.Add(s.Name);
            foreach (RouteStep s in b) nb.Add(s.Name);

            return na.Count == nb.Count && na.SetEquals(nb);
        }

        /// <summary>按门的类型合并成一行，避免"上一级 + 可前往"各列 8 行把对话框撑爆。</summary>
        private static void AppendStepsByWay(StringBuilder sb, List<RouteStep> steps)
        {
            List<string> order = new List<string>();
            Dictionary<string, List<string>> groups = new Dictionary<string, List<string>>();

            foreach (RouteStep s in steps)
            {
                string way = string.IsNullOrEmpty(s.Way) ? "通道" : s.Way;

                if (!groups.ContainsKey(way))
                {
                    groups[way] = new List<string>();
                    order.Add(way);
                }

                string label = s.Name;

                if (!string.IsNullOrEmpty(s.Cond)) label = label + s.Cond;

                groups[way].Add(label);
            }

            foreach (string way in order)
            {
                List<string> names = groups[way];

                sb.Append(" · ").Append(way).Append('：');

                int shown = 0;

                foreach (string n in names)
                {
                    if (shown++ >= 8) { sb.Append(" 等 ").Append(names.Count).Append(" 个"); break; }

                    if (shown > 1) sb.Append('、');
                    sb.Append(n);
                }

                sb.Append('\n');
            }
        }

        private static void AppendSteps(StringBuilder sb, List<RouteStep> steps)
        {
            int shown = 0;

            foreach (RouteStep s in steps)
            {
                if (shown++ >= 8) { sb.Append(" · 另有 ").Append(steps.Count - 8).Append(" 个入口\n"); break; }

                sb.Append(" · ").Append(s.Name);

                if (!string.IsNullOrEmpty(s.Way)) sb.Append("（").Append(s.Way).Append('）');
                if (!string.IsNullOrEmpty(s.Cond)) sb.Append(s.Cond);

                sb.Append('\n');
            }
        }

        /// <summary>地图搜索：返回命中列表（最多 20 条）。</summary>
        private static string SearchMaps(List<MapEntry> hits, string query, int textHits)
        {
            StringBuilder sb = new StringBuilder();

            if (hits.Count == 1)
            {
                sb.Append(RenderMapEntry(hits[0]));
                sb.Append("\n\n（搜索「").Append(query).Append("」命中 1 张地图）");
                return sb.ToString();
            }

            sb.Append("◆ 地图搜索：").Append(query).Append("（命中 ").Append(hits.Count).Append(" 张）\n\n");

            int shown = 0;

            foreach (MapEntry entry in hits)
            {
                if (shown >= 20) break;

                sb.Append(" ├─ [").Append(entry.Name).Append("（").Append(MapCategories[entry.Category]).Append("）:").Append(MapEntryBase + entry.Index).Append("]\n");
                shown++;
            }

            if (hits.Count > 20)
                sb.Append(" （还有更多，请输入更精确的图名）\n");

            if (textHits == 0)
                sb.Append("\n[地图总览:").Append(MapSectionKey).Append("] [回到目录:").Append(KeyHome).Append("]");

            return sb.ToString();
        }

        #endregion

        #region 交互

        public static void Send(PlayerObject ob, string text)
        {
            // 指引页统一在底部补一个「关闭」（按钮 ID 0 由客户端直接关窗），
            // 不然玩家看完地图页只能按 ESC 才退得出去。
            if (text != null && text.IndexOf(":0]", StringComparison.Ordinal) < 0)
                text = text + "\n[关闭:0]";

            ob.Enqueue(new S.GuideText { Text = text });
        }

        public static bool IsGuidePage(NPCPage page)
        {
            return page != null && page.Description == GuideName;
        }

        public static void Open(PlayerObject ob)
        {
            ob.GuideKey = 0;
            Send(ob, Home());
        }

        public static void HandleButton(PlayerObject ob, int buttonId)
        {
            EnsureLoaded();

            if (buttonId == KeyHome)
            {
                ob.GuideKey = 0;
                Send(ob, Home());
                return;
            }

            if (buttonId == KeyPrayerRebellion)
            {
                ob.PrayerRebellion();
                Send(ob, Home());
                return;
            }

            if (buttonId == KeyBack)
            {
                Node node;
                int target;

                if (ob.GuideKey >= MapEntryBase && _maps != null)
                {
                    // 地图条目没有父节点：退回它所在的分类第一页
                    target = MapPageBase;

                    foreach (MapEntry entry in _maps)
                    {
                        if (entry.Index != ob.GuideKey - MapEntryBase) continue;
                        target = MapPageBase + entry.Category * 100;
                        break;
                    }
                }
                else if (ob.GuideKey >= MapPageBase && ob.GuideKey < MapEntryBase)
                {
                    target = MapSectionKey;
                }
                else
                {
                    target = _index.TryGetValue(ob.GuideKey, out node) ? node.ParentKey : KeyHome;
                }

                ob.GuideKey = target;
                Send(ob, Show(target));
                return;
            }

            if (buttonId >= MapEntryBase || buttonId == MapSectionKey || (buttonId >= MapPageBase && buttonId < MapEntryBase))
            {
                ob.GuideKey = buttonId;
                Send(ob, Show(buttonId));
                return;
            }

            if (!_index.ContainsKey(buttonId))
                return;

            ob.GuideKey = buttonId;
            Send(ob, Show(buttonId));
        }

        public static void HandleSearch(PlayerObject ob, string query)
        {
            EnsureLoaded();

            ob.GuideKey = 0;
            Send(ob, Search(query));
        }

        #endregion
    }
}


