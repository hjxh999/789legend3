using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Server.Envir;

namespace Server
{
    // 临时诊断/修库工具：不启动服务器，只读写 datas/Database 里的 System.db + Users.db
    public static class DumpTool
    {
        public static void Run(string root, string mode)
        {
            try
            {
                RunCore(root, mode);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[DUMP][FATAL] " + ex);
                Console.Out.Flush();
            }
        }

        private static void RunCore(string root, string mode)
        {
            root = root.TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            string backup = Path.Combine(root, "backup");

            Session session = new Session(SessionMode.Both, root, backup);

            var sets = session.GetCollection<SetInfo>().Binding;
            var itemInfos = session.GetCollection<ItemInfo>().Binding;
            var characters = session.GetCollection<CharacterInfo>().Binding;
            var accounts = session.GetCollection<AccountInfo>().Binding;

            Console.WriteLine($"[INFO] root={root} mode={mode} sets={sets.Count} items={itemInfos.Count} chars={characters.Count} accts={accounts.Count}");
            foreach (var a in accounts)
                Console.WriteLine($"[ACCT] {a.EMailAddress} identify={a.Identify} pwLen={a.Password?.Length ?? 0} realLen={a.RealPassword?.Length ?? 0}");
            foreach (var c in characters)
                Console.WriteLine($"[CHAR] {c.CharacterName} account={(c.Account == null ? "-" : c.Account.EMailAddress)} deleted={c.Deleted} lvl={c.Level} rebirth={c.Rebirth}");

            // ---------- 婚姻戒指审计：列出带 Marriage 标志的物品与槽位 ----------
            if (mode == "marr")
            {
                int marked = 0, married = 0;
                foreach (CharacterInfo c in characters.Where(x => !x.Deleted).OrderBy(x => x.CharacterName))
                {
                    if (c.Partner != null) married++;
                    var rings = c.Items.Where(x => x != null && (x.Flags & UserItemFlags.Marriage) == UserItemFlags.Marriage).ToList();
                    if (rings.Count == 0 && c.Partner == null) continue;
                    Console.WriteLine($"[MARR] char={c.CharacterName} lvl={c.Level} partner={(c.Partner == null ? "-" : c.Partner.CharacterName)} marked={rings.Count}");
                    foreach (UserItem it in rings)
                    {
                        marked++;
                        Console.WriteLine($"        item={it.Info?.ItemName ?? "?"} idx={it.Info?.Index ?? -1} slot={it.Slot} count={it.Count} flags={it.Flags}");
                    }
                }
                Console.WriteLine($"[MARR] 已婚角色={married} 带婚姻标志物品={marked}");
                return;
            }

            // ---------- C217 指引页离线预览：把库塞进 SEnvir 后直接调 GuideBook ----------
            if (mode == "guide")
            {
                SEnvir.MapInfoList = session.GetCollection<MapInfo>();
                SEnvir.NPCInfoList = session.GetCollection<NPCInfo>();
                SEnvir.RespawnInfoList = session.GetCollection<RespawnInfo>();
                SEnvir.MovementInfoList = session.GetCollection<MovementInfo>();

                string[] probes = { "GM地图", "义马林东部", "雪域小镇", "比奇县", "沙漠土城", "伏龙幻境", "潘夜神殿1层", "武器店" };

                foreach (string p in probes)
                {
                    var found = SEnvir.MapInfoList.Binding.Where(x => x.Description == p).ToList();
                    if (found.Count == 0) { Console.WriteLine($"\n---------- {p} : NOT FOUND ----------"); continue; }

                    foreach (MapInfo mi in found.Take(1))
                    {
                        Console.WriteLine($"\n---------- {p} (idx={mi.Index}) ----------");
                        Console.WriteLine(Zircon.Server.Models.GuideBook.Show(100000 + mi.Index));
                    }
                }

                Console.WriteLine("\n---------- SEARCH 义马林 ----------");
                Console.WriteLine(Zircon.Server.Models.GuideBook.Search("义马林"));
                return;
            }

            // ---------- C217 地图可达性导出：连接点 + NPC 传送 + 地图有效性 ----------
            if (mode == "mapguide")
            {
                var maps = session.GetCollection<MapInfo>().Binding;
                var mvs = session.GetCollection<MovementInfo>().Binding;
                var pages = session.GetCollection<NPCPage>().Binding;
                var npcs = session.GetCollection<NPCInfo>().Binding;

                Console.WriteLine($"[MAPGUIDE] maps={maps.Count} movements={mvs.Count} pages={pages.Count} npcs={npcs.Count}");

                foreach (MapInfo mi in maps.OrderBy(x => x.Index))
                    Console.WriteLine($"MG|{mi.Index}|{mi.Description}|{mi.FileName}|{mi.MinimumLevel}|{mi.MaximumLevel}|valid={mi.Valid}|rt={mi.AllowRT}|tt={mi.AllowTT}");

                foreach (MovementInfo mv in mvs)
                {
                    string srcMap = mv.SourceRegion?.Map?.Description ?? "<nomap>";
                    string dstMap = mv.DestinationRegion?.Map?.Description ?? "<nomap>";
                    string spawnName = mv.NeedSpawn == null ? "-" : (mv.NeedSpawn.Monster?.MonsterName ?? "?");
                    Console.WriteLine($"MV|{srcMap}|{mv.SourceRegion?.ServerDescription}|{dstMap}|{mv.DestinationRegion?.ServerDescription}|need={mv.NeedItem?.ItemName ?? "-"}|spawn={spawnName}|icon={mv.Icon}|class={mv.RequiredClass}|effect={mv.Effect}");
                }

                var npcNames = new Dictionary<int, List<string>>();
                foreach (NPCInfo n in npcs)
                {
                    Console.WriteLine($"NP|{n.NPCName}|{n.Region?.Map?.Description ?? "?"}|{n.EntryPage?.Index ?? -1}|{n.EntryPage?.Description ?? "-"}");
                    if (n.EntryPage == null) continue;
                    if (!npcNames.ContainsKey(n.EntryPage.Index)) npcNames[n.EntryPage.Index] = new List<string>();
                    npcNames[n.EntryPage.Index].Add((n.NPCName ?? "?") + "@" + (n.Region?.Map?.Description ?? "?"));
                }
                foreach (NPCPage p in pages)
                {
                    var dests = p.Buttons.Where(b => b.DestinationPage != null).Select(b => b.DestinationPage.Index.ToString()).ToList();
                    Console.WriteLine($"PG|{p.Index}|{p.Description}|{string.Join(",", dests)}");
                }
                foreach (NPCPage p in pages)
                {
                    foreach (NPCAction a in p.Actions)
                    {
                        if (a.ActionType != NPCActionType.Teleport) continue;
                        Console.WriteLine($"TP|{a.MapParameter1?.Description ?? "<null>"}|{p.Index}|{p.Description}|{(npcNames.ContainsKey(p.Index) ? string.Join(",", npcNames[p.Index]) : "-")}|int1={a.IntParameter1}|int2={a.IntParameter2}");
                    }
                }
                return;
            }

            // ---------- NPC/页面导出：找马商等入口（只读） ----------
            if (mode == "npclist")
            {
                var npcs2 = session.GetCollection<NPCInfo>().Binding;
                var pages2 = session.GetCollection<NPCPage>().Binding;

                Console.WriteLine($"[NPC] npcs={npcs2.Count} pages={pages2.Count}");

                foreach (NPCInfo n in npcs2)
                {
                    string nm = n.NPCName ?? "";
                    string pgDesc = n.EntryPage?.Description ?? "-";
                    string mapDesc = n.Region?.Map?.Description ?? "?";
                    string filter = Environment.GetEnvironmentVariable("ZIRCON_NPCFILTER") ?? "马";

                    if (filter == "*")
                    {
                        Console.WriteLine($"NP {n.Index} | {nm} | {mapDesc} | page={n.EntryPage?.Index ?? -1} | {pgDesc}");
                        continue;
                    }

                    bool horseish = string.IsNullOrEmpty(filter) || nm.Contains(filter) || pgDesc.Contains(filter) || mapDesc.Contains(filter);
                    if (!horseish) continue;

                    Console.WriteLine($"\n=== NPC {n.Index} {nm} map={mapDesc} page={n.EntryPage?.Index ?? -1} {pgDesc} ===");
                    NPCPage p = n.EntryPage;
                    int depth = 0;
                    DumpPage(p, 0);
                }

                void DumpPage(NPCPage p, int depth)
                {
                    if (p == null || depth > 3) return;
                    string pad = new string(' ', depth * 2);
                    Console.WriteLine($"{pad}PG {p.Index} | {p.Description} | dialog={p.DialogType} | buttons={p.Buttons.Count} | goods={p.Goods.Count} | checks={p.Checks.Count} | actions={p.Actions.Count}");
                    if (!string.IsNullOrEmpty(p.Say))
                        Console.WriteLine($"{pad}SAY: {p.Say.Replace("\n", " / ")}");
                    foreach (var c in p.Checks)
                        Console.WriteLine($"{pad}CHK {c.CheckType} {c.Operator} i1={c.IntParameter1} i2={c.IntParameter2} item={c.ItemParameter1?.ItemName ?? "-"}");
                    foreach (var a in p.Actions)
                        Console.WriteLine($"{pad}ACT {a.ActionType} i1={a.IntParameter1} i2={a.IntParameter2} s1={a.StringParameter1 ?? "-"} item={a.ItemParameter1?.ItemName ?? "-"} map={a.MapParameter1?.Description ?? "-"}");
                    foreach (var g in p.Goods)
                        Console.WriteLine($"{pad}GOOD {g.Item?.ItemName} price={g.Item?.Price} rate={g.Rate} cost={g.Cost}");
                    foreach (var b in p.Buttons)
                        Console.WriteLine($"{pad}BTN {b.ButtonID} -> {b.DestinationPage?.Index.ToString() ?? "-"}");
                    if (depth < 3)
                    {
                        foreach (var b2 in p.Buttons)
                        {
                            if (b2.DestinationPage != null && b2.DestinationPage != p)
                                DumpPage(b2.DestinationPage, depth + 1);
                        }
                    }
                }

                return;
            }

            // ---------- C289 师徒系统：比奇城拜师 NPC 落点诊断 / 创建 ----------
            if (mode == "masternpc")
            {
                var mapsM = session.GetCollection<MapInfo>().Binding;
                var regionsM = session.GetCollection<MapRegion>().Binding;
                var regionColM = session.GetCollection<MapRegion>();
                var npcsM = session.GetCollection<NPCInfo>().Binding;
                var npcColM = session.GetCollection<NPCInfo>();
                var pagesM = session.GetCollection<NPCPage>().Binding;

                var mapM = mapsM.FirstOrDefault(x => (x.Description ?? "").Contains("比奇城"));

                if (mapM == null)
                {
                    Console.WriteLine("[MNPC] 找不到「比奇城」地图");
                    return;
                }

                Console.WriteLine($"[MNPC] map={mapM.Index} {mapM.Description} file={mapM.FileName}");

                int PointIndex(MapRegion r)
                {
                    if (r == null) return -1;
                    if (r.PointRegion != null && r.PointRegion.Length > 0) return r.PointRegion[0].X * 10000 + r.PointRegion[0].Y;
                    if (r.BitRegion == null) return -1;
                    for (int i = 0; i < r.BitRegion.Length; i++)
                        if (r.BitRegion[i]) return i;
                    return -1;
                }

                foreach (var n in npcsM.Where(x => x.Region?.Map == mapM))
                {
                    Console.WriteLine($"NPC {n.Index} | {n.NPCName} | img={n.Image} | bit={PointIndex(n.Region)} | region={n.Region?.Index} {n.Region?.Description}");
                }

                Console.WriteLine("[MNPC] 该图区域：");

                foreach (var r in regionsM.Where(x => x.Map == mapM))
                {
                    Console.WriteLine($"REG {r.Index} | {r.Description} | bits={(r.BitRegion?.Length ?? 0)} | firstBit={PointIndex(r)} | size={r.Size}");
                }

                if (Environment.GetEnvironmentVariable("ZIRCON_MNPC_POS") == null)
                {
                    Console.WriteLine("[MNPC] 未设置 ZIRCON_MNPC_POS=x,y，仅诊断，不写库");
                    return;
                }

                string[] parts = Environment.GetEnvironmentVariable("ZIRCON_MNPC_POS").Split(',');
                int px = int.Parse(parts[0].Trim());
                int py = int.Parse(parts[1].Trim());

                const string NPC_NAME = "『师徒殿堂』_云申";
                const string REGION_DESC = "师徒殿堂";

                NPCInfo existNpc = npcsM.FirstOrDefault(x => (x.NPCName ?? "").Contains("师徒殿堂"));

                NPCPage pageM = pagesM.FirstOrDefault(x => (x.Description ?? "") == "师徒殿堂");

                if (pageM == null)
                {
                    pageM = session.GetCollection<NPCPage>().CreateNewObject();
                    pageM.Description = "师徒殿堂";
                }

                pageM.DialogType = NPCDialogType.MasterApprentice;
                pageM.Say =
                    "师徒殿堂\n\n" +
                    "拜师：徒弟在这里输入师傅的名字，师傅也在这里输入徒弟的名字，双方都输入后即结为师徒。\n" +
                    "收徒：任意职业转生 7 转以上即可收徒，最多 5 个徒弟，每收一徒得 500 声望。\n" +
                    "师徒技能：徒弟拜师后可在这里从师傅 6 级以上的技能里挑 3 个作为专属技能，永久 1 级，按 X 查看。\n\n" +
                    "各位请先在右侧输入框里写下对方的名字。";

                MapRegion regM = regionsM.FirstOrDefault(x => x.Map == mapM && x.Description == REGION_DESC);

                if (regM == null)
                {
                    regM = regionColM.CreateNewObject();
                    regM.Map = mapM;
                    regM.Description = REGION_DESC;
                }

                regM.PointRegion = new[] { new Point(px, py) };
                regM.Size = 1;

                if (existNpc == null)
                {
                    NPCInfo npcM = npcColM.CreateNewObject();
                    npcM.NPCName = NPC_NAME;
                    npcM.Image = 10;
                    npcM.Region = regM;
                    npcM.EntryPage = pageM;

                    Console.WriteLine($"[MNPC] 已创建 NPC {npcM.Index} {NPC_NAME} @ {px},{py} page={pageM.Index}");
                }
                else
                {
                    existNpc.Region = regM;
                    existNpc.EntryPage = pageM;
                    existNpc.NPCName = NPC_NAME;
                    Console.WriteLine($"[MNPC] 已更新 NPC {existNpc.Index} {NPC_NAME} @ {px},{py} page={pageM.Index}");
                }

                session.Save(true);
                Console.WriteLine("[MNPC] 已保存 System.db");
                return;
            }

            // ---------- C287 武器工艺：升级页排版重做 + 一键自动换取（写库） ----------
            if (mode == "wcupgrade")
            {
                var pagesW = session.GetCollection<NPCPage>().Binding;
                var pageColW = session.GetCollection<NPCPage>();
                var btnColW = session.GetCollection<NPCButton>();
                var actColW = session.GetCollection<NPCAction>();

                NPCPage mainW = pagesW.FirstOrDefault(x => x.Index == 267);
                NPCPage upW = pagesW.FirstOrDefault(x => x.Index == 269);

                if (mainW == null || upW == null)
                {
                    Console.WriteLine("[WCUP] 找不到 267/269 页");
                    return;
                }

                const string AUTO_DESC = "Weapon Craft - Auto Upgrade";

                NPCPage autoW = pagesW.FirstOrDefault(x => x.Description == AUTO_DESC);

                if (autoW == null)
                {
                    autoW = pageColW.CreateNewObject();
                    autoW.Description = AUTO_DESC;
                }

                autoW.DialogType = NPCDialogType.None;
                autoW.Say = "一键自动换取\n\n把背包里能升的材料一路升到最高级：\n球 → 饰品 → 立方体，六种颜色全做。\n每升一级消耗同色材料 100 个 + 10 万金币。\n\n[返回武器工艺:1]   [回到升级页:999]";

                if (!autoW.Actions.Any(a => a.ActionType == NPCActionType.AutoUpgradeMaterials))
                {
                    NPCAction actW = actColW.CreateNewObject();
                    actW.Page = autoW;
                    actW.ActionType = NPCActionType.AutoUpgradeMaterials;
                    autoW.Actions.Add(actW);
                }

                void SetBtn(NPCPage page, int id, NPCPage dest)
                {
                    NPCButton b = page.Buttons.FirstOrDefault(x => x.ButtonID == id);
                    if (b == null)
                    {
                        b = btnColW.CreateNewObject();
                        b.Page = page;
                        b.ButtonID = id;
                        page.Buttons.Add(b);
                    }
                    b.DestinationPage = dest;
                }

                SetBtn(autoW, 1, mainW);
                SetBtn(autoW, 999, upW);

                var btnMap = new Dictionary<int, int>
                {
                    { 20, 274 }, { 21, 275 }, { 30, 276 }, { 31, 277 }, { 40, 278 }, { 41, 279 },
                    { 50, 280 }, { 51, 281 }, { 60, 282 }, { 61, 283 }, { 70, 284 }, { 71, 285 },
                    { 1, 267 }, { 80, autoW.Index },
                };

                foreach (var kv in btnMap)
                {
                    NPCPage dest = pagesW.FirstOrDefault(x => x.Index == kv.Value);
                    if (dest == null)
                    {
                        Console.WriteLine($"[WCUP] 目标页 {kv.Value} 不存在，跳过按钮 {kv.Key}");
                        continue;
                    }
                    SetBtn(upW, kv.Key, dest);
                }

                for (int i = upW.Buttons.Count - 1; i >= 0; i--)
                {
                    if (!btnMap.ContainsKey(upW.Buttons[i].ButtonID))
                        upW.Buttons[i].Delete();
                }

                upW.Say =
                    "升级需要同色材料 x100 和 100000 金币\n\n" +
                    "[黄球→黄饰品:20]    [黄饰品→黄立方:21]\n" +
                    "[蓝球→蓝饰品:30]    [蓝饰品→蓝立方:31]\n" +
                    "[红球→红饰品:40]    [红饰品→红立方:41]\n" +
                    "\n" +
                    "[紫球→紫饰品:50]    [紫饰品→紫立方:51]\n" +
                    "[绿球→绿饰品:60]    [绿饰品→绿立方:61]\n" +
                    "[灰球→灰饰品:70]    [灰饰品→灰立方:71]\n" +
                    "\n" +
                    "[一键自动换取:80]\n" +
                    "\n" +
                    "[返回:1]   [离开:0]";

                session.Save(true);

                Console.WriteLine($"[WCUP] 完成：269 页已重排（按钮 {upW.Buttons.Count} 个），一键页 Index={autoW.Index}");
                return;
            }

            // ---------- C287 清理角色身上指向已删魔法的无效技能条目（写库） ----------
            if (mode == "purgeinvalidmagic")
            {
                SEnvir.MagicInfoList = session.GetCollection<MagicInfo>();

                int totalRemoved = 0;
                int charsTouched = 0;

                foreach (CharacterInfo c in characters)
                {
                    int removed = 0;

                    for (int i = c.Magics.Count - 1; i >= 0; i--)
                    {
                        UserMagic m = c.Magics[i];
                        if (m == null) continue;
                        if (m.Info != null) continue;

                        Console.WriteLine($"[MAGIC] {c.CharacterName} 删除无效技能条目（Info 为空）Level={m.Level}");
                        m.Delete();
                        removed++;
                    }

                    if (removed > 0)
                    {
                        charsTouched++;
                        totalRemoved += removed;
                    }
                }

                session.Save(true);

                Console.WriteLine($"[MAGIC] 清理完成：角色 {charsTouched} 个，删除条目 {totalRemoved} 条");
                return;
            }

            // ---------- C224 金狮坐骑：马商页新增 5,000 元宝购买入口（写库） ----------
            if (mode == "goldlion")
            {
                const int PRICE = 5000;
                const string PAGE_A_DESC = "金狮坐骑-购买开始";
                const string PAGE_B_DESC = "金狮坐骑-购买";

                var pages3 = session.GetCollection<NPCPage>().Binding;
                var pageCol = session.GetCollection<NPCPage>();
                var btnCol = session.GetCollection<NPCButton>();
                var chkCol = session.GetCollection<NPCCheck>();
                var actCol = session.GetCollection<NPCAction>();

                NPCPage host1 = pages3.FirstOrDefault(x => x.Index == 119);
                NPCPage host2 = pages3.FirstOrDefault(x => x.Index == 459);
                if (host1 == null || host2 == null) { Console.WriteLine("[LION] 找不到马商主页 119/459"); return; }

                NPCPage pgA = pages3.FirstOrDefault(x => x.Description == PAGE_A_DESC);
                if (pgA == null)
                {
                    pgA = pageCol.CreateNewObject();
                    pgA.Description = PAGE_A_DESC;
                }
                pgA.DialogType = NPCDialogType.None;
                pgA.Say = "金狮坐骑\n\n全身金光缠绕的稀世坐骑，跑动时金光会向前投射。\n移动速度：最快档（普通坐骑的 0.50 倍移动间隔）\n属性：舒适 +8、背包 +250、攻击/魔法/道术 +30、防御/魔防 +30\n\n价格：5,000 元宝。\n\n[确认购买:1]\n[返回:2]\n[离开:0]";

                NPCPage pgB = pages3.FirstOrDefault(x => x.Description == PAGE_B_DESC);
                if (pgB == null)
                {
                    pgB = pageCol.CreateNewObject();
                    pgB.Description = PAGE_B_DESC;
                }
                pgB.DialogType = NPCDialogType.None;
                pgB.Say = "购买成功！金狮已认你为主。";

                // A 页按钮：确认 / 返回
                if (!pgA.Buttons.Any(b => b.ButtonID == 1))
                {
                    NPCButton b1 = btnCol.CreateNewObject();
                    b1.Page = pgA; b1.ButtonID = 1; b1.DestinationPage = pgB; pgA.Buttons.Add(b1);
                }
                if (!pgA.Buttons.Any(b => b.ButtonID == 2))
                {
                    NPCButton b2 = btnCol.CreateNewObject();
                    b2.Page = pgA; b2.ButtonID = 2; b2.DestinationPage = host1; pgA.Buttons.Add(b2);
                }

                // B 页：元宝检查 + 已拥有检查 + 扣元宝 + 换坐骑
                if (!pgB.Checks.Any(c => c.CheckType == NPCCheckType.GameGold))
                {
                    NPCCheck c1 = chkCol.CreateNewObject();
                    c1.Page = pgB; c1.CheckType = NPCCheckType.GameGold; c1.Operator = Operator.GreaterThanOrEqual; c1.IntParameter1 = PRICE;
                    pgB.Checks.Add(c1);
                }
                if (!pgB.Checks.Any(c => c.CheckType == NPCCheckType.Horse))
                {
                    NPCCheck c2 = chkCol.CreateNewObject();
                    c2.Page = pgB; c2.CheckType = NPCCheckType.Horse; c2.Operator = Operator.NotEqual; c2.IntParameter1 = 10;
                    pgB.Checks.Add(c2);
                }
                if (!pgB.Actions.Any(a => a.ActionType == NPCActionType.TakeGamegold))
                {
                    NPCAction a1 = actCol.CreateNewObject();
                    a1.Page = pgB; a1.ActionType = NPCActionType.TakeGamegold; a1.IntParameter1 = PRICE;
                    pgB.Actions.Add(a1);
                }
                if (!pgB.Actions.Any(a => a.ActionType == NPCActionType.ChangeHorse))
                {
                    NPCAction a2 = actCol.CreateNewObject();
                    a2.Page = pgB; a2.ActionType = NPCActionType.ChangeHorse; a2.IntParameter1 = 10;
                    pgB.Actions.Add(a2);
                }

                // 主页挂入口按钮
                void Attach(NPCPage host, int btnId)
                {
                    if (!host.Buttons.Any(b => b.ButtonID == btnId))
                    {
                        NPCButton b = btnCol.CreateNewObject();
                        b.Page = host; b.ButtonID = btnId; b.DestinationPage = pgA; host.Buttons.Add(b);
                    }
                    string marker = $"[金狮坐骑:{btnId}]";
                    if (!host.Say.Contains(marker))
                    {
                        host.Say = host.Say.TrimEnd() + "\n\n" + marker + " - 5,000 元宝（速度/属性顶配）";
                    }
                }

                Attach(host1, 6);
                Attach(host2, 4);

                session.Save(true);
                Console.WriteLine($"[LION] saved A={pgA.Index} B={pgB.Index} host119btns={host1.Buttons.Count} host459btns={host2.Buttons.Count}");

                Session s8 = new Session(SessionMode.Both, root, backup);
                var p8 = s8.GetCollection<NPCPage>().Binding;
                foreach (var pg in p8.Where(x => x.Description == PAGE_A_DESC || x.Description == PAGE_B_DESC))
                {
                    Console.WriteLine($"[LION] REOPEN {pg.Index} {pg.Description} btns={pg.Buttons.Count} chks={pg.Checks.Count} acts={pg.Actions.Count}");
                    foreach (var b in pg.Buttons) Console.WriteLine($"  BTN {b.ButtonID} -> {b.DestinationPage?.Index}");
                    foreach (var c in pg.Checks) Console.WriteLine($"  CHK {c.CheckType} {c.Operator} {c.IntParameter1}");
                    foreach (var a in pg.Actions) Console.WriteLine($"  ACT {a.ActionType} {a.IntParameter1}");
                }
                return;
            }

            // ---------- 义马林补齐：6 条双向门 + 五片刷怪（写库，需在副本库上跑） ----------
            if (mode == "patchyimalin")
            {
                var maps = session.GetCollection<MapInfo>().Binding;
                var regionCol = session.GetCollection<MapRegion>();
                var mvCol = session.GetCollection<MovementInfo>();
                var respCol = session.GetCollection<RespawnInfo>();
                var monsters = session.GetCollection<MonsterInfo>().Binding;

                MapInfo MapOf(string name)
                {
                    MapInfo mi = maps.FirstOrDefault(x => x.Description == name);
                    if (mi == null) throw new Exception("地图不存在: " + name);
                    return mi;
                }

                Dictionary<string, List<Point>> points = new Dictionary<string, List<Point>>();
                foreach (string line in File.ReadAllLines(@"D:\doubao\t\yimalin\points.txt"))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] kv = line.Split('=');
                    string[] arr = kv[1].Split(',');
                    List<Point> list = new List<Point>();
                    for (int i = 0; i + 1 < arr.Length; i += 2)
                        list.Add(new Point(int.Parse(arr[i]), int.Parse(arr[i + 1])));
                    points[kv[0]] = list;
                }

                MapRegion MakeRegion(MapInfo mi, string desc, List<Point> pts)
                {
                    MapRegion r = regionCol.CreateNewObject();
                    r.Map = mi;
                    r.Description = desc;
                    r.PointRegion = pts.ToArray();
                    r.Size = pts.Count;
                    Console.WriteLine($"[PATCH] region {mi.Description} \"{desc}\" n={pts.Count} bbox={pts.Min(p => p.X)},{pts.Min(p => p.Y)}-{pts.Max(p => p.X)},{pts.Max(p => p.Y)}");
                    return r;
                }

                MapRegion FindRegion(MapInfo mi, string desc)
                {
                    MapRegion r = mi.Regions.FirstOrDefault(x => x.Description == desc);
                    if (r == null) throw new Exception($"区域不存在: {mi.Description}/{desc}");
                    return r;
                }

                // 已有区域：东部「一层入口位置」= 雪域进来的落点
                MapRegion eIn = FindRegion(MapOf("义马林东部"), "一层入口位置");

                MapRegion townOut = MakeRegion(MapOf("雪域小镇"), "义马林东部入口", points["town_out"]);
                MapRegion townIn = MakeRegion(MapOf("雪域小镇"), "义马林东部入口位置", points["town_in"]);
                MapRegion eOut = MakeRegion(MapOf("义马林东部"), "雪域小镇入口", points["e_out"]);
                MapRegion sOut = MakeRegion(MapOf("义马林南部"), "义马林西南部入口", points["s_out"]);
                MapRegion s2In = MakeRegion(MapOf("义马林南部"), "义马林西南部入口位置", points["s2_in"]);
                MapRegion swIn = MakeRegion(MapOf("义马林西南部"), "义马林南部入口位置", points["sw_in"]);
                MapRegion swOut = MakeRegion(MapOf("义马林西南部"), "义马林南部入口", points["sw_out"]);
                MapRegion nwOut = MakeRegion(MapOf("义马林西北部"), "义马林东北部入口", points["nw_out"]);
                MapRegion nw2In = MakeRegion(MapOf("义马林西北部"), "义马林东北部入口位置", points["nw2_in"]);
                MapRegion neIn = MakeRegion(MapOf("义马林东北部"), "义马林西北部入口位置", points["ne_in"]);
                MapRegion neOut = MakeRegion(MapOf("义马林东北部"), "义马林西北部入口", points["ne_out"]);

                MovementInfo MakeMove(MapRegion src, MapRegion dst, MapIcon icon, string note)
                {
                    MovementInfo mv = mvCol.CreateNewObject();
                    mv.SourceRegion = src;
                    mv.DestinationRegion = dst;
                    mv.Icon = icon;
                    mv.RequiredClass = RequiredClass.All;
                    mv.Effect = MovementEffect.None;
                    Console.WriteLine($"[PATCH] move {src.Map.Description}/{src.Description} -> {dst.Map.Description}/{dst.Description} icon={icon} ({note})");
                    return mv;
                }

                MakeMove(townOut, eIn, MapIcon.Province, "雪域小镇 -> 义马林东部");
                MakeMove(eOut, townIn, MapIcon.Province, "义马林东部 -> 雪域小镇");
                MakeMove(sOut, swIn, MapIcon.Cave, "义马林南部 -> 义马林西南部");
                MakeMove(swOut, s2In, MapIcon.Cave, "义马林西南部 -> 义马林南部");
                MakeMove(nwOut, neIn, MapIcon.Cave, "义马林西北部 -> 义马林东北部");
                MakeMove(neOut, nw2In, MapIcon.Cave, "义马林东北部 -> 义马林西北部");

                // 西南部 / 东北部没有刷怪区：按整图可走格新建 BIT 区域（沿用 MapRegion.GetPoints 的 i=y*width+x 约定）
                BitArray WalkBits(string fileName, int width, int height)
                {
                    byte[] b = File.ReadAllBytes(Path.Combine(Config.MapPath, fileName + ".map"));
                    int w = (b[23] << 8) | b[22];
                    int h = (b[25] << 8) | b[24];
                    int off = 28 + w * h / 4 * 3;
                    BitArray ba = new BitArray(w * h);

                    for (int x = 0; x < w; x++)
                    {
                        int baseOff = off + x * h * 14;
                        for (int y = 0; y < h; y++)
                        {
                            byte f = b[baseOff + y * 14];
                            if ((f & 0x02) == 2 && (f & 0x01) == 1) ba[y * w + x] = true;
                        }
                    }
                    return ba;
                }

                MapRegion MakeWholeRegion(MapInfo mi)
                {
                    BitArray ba = WalkBits(mi.FileName, 0, 0);
                    MapRegion r = regionCol.CreateNewObject();
                    r.Map = mi;
                    r.Description = "整体刷怪区域";
                    r.BitRegion = ba;
                    r.Size = ba.Cast<bool>().Count(v => v);

                    int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                    // 用 GetPoints 的方式反算 bbox，确认与地图一致
                    foreach (Point p in r.GetPoints((int)Math.Sqrt(ba.Length)))
                    {
                        if (p.X < minX) minX = p.X;
                        if (p.Y < minY) minY = p.Y;
                        if (p.X > maxX) maxX = p.X;
                        if (p.Y > maxY) maxY = p.Y;
                    }
                    Console.WriteLine($"[PATCH] whole-region {mi.Description} n={r.Size} bbox={minX},{minY}-{maxX},{maxY}");
                    return r;
                }

                MapRegion swWhole = MakeWholeRegion(MapOf("义马林西南部"));
                MapRegion neWhole = MakeWholeRegion(MapOf("义马林东北部"));

                void AddRespawn(MapInfo mi, MapRegion region, string monsterName, int count, int delay)
                {
                    MonsterInfo m = monsters.FirstOrDefault(x => x.MonsterName == monsterName);
                    if (m == null) { Console.WriteLine($"[PATCH][WARN] 怪物不存在: {monsterName}"); return; }

                    RespawnInfo r = respCol.CreateNewObject();
                    r.Monster = m;
                    r.Region = region;
                    r.Count = count;
                    r.Delay = delay;
                    r.DropSet = 0;
                    r.EventSpawn = false;
                    r.Announce = false;
                    Console.WriteLine($"[PATCH] respawn {mi.Description}/{region.Description} {m.MonsterName} lv={m.Level} idx={m.Index} count={count}");
                }

                MapInfo east = MapOf("义马林东部"), south = MapOf("义马林南部");
                MapInfo swMap = MapOf("义马林西南部"), nwMap = MapOf("义马林西北部"), neMap = MapOf("义马林东北部");

                MapRegion eastWhole = FindRegion(east, "整体刷怪区域");
                MapRegion southWhole = FindRegion(south, "二层整体刷怪区域");
                MapRegion nwWhole = FindRegion(nwMap, "三层整体刷怪区域");

                // 第一层：60~68
                AddRespawn(east, eastWhole, "野象", 90, 1);
                AddRespawn(east, eastWhole, "老虎", 110, 1);
                AddRespawn(east, eastWhole, "野猴", 80, 1);
                AddRespawn(east, eastWhole, "变异迅猛蜥", 50, 1);

                // 第二层：68~80
                AddRespawn(south, southWhole, "诺玛骑兵", 80, 1);
                AddRespawn(south, southWhole, "诺玛斧兵", 80, 1);
                AddRespawn(south, southWhole, "变异刺骨蜥", 60, 1);
                AddRespawn(south, southWhole, "冰魂鬼卒", 40, 1);

                // 分支：85
                AddRespawn(swMap, swWhole, "剑客神徒", 70, 1);
                AddRespawn(swMap, swWhole, "烈火神徒", 70, 1);
                AddRespawn(swMap, swWhole, "沙漠蜥蜴", 60, 1);
                AddRespawn(swMap, swWhole, "双尾蝎子", 50, 1);

                // 第三层：88~105
                AddRespawn(nwMap, nwWhole, "火系士兵", 60, 1);
                AddRespawn(nwMap, nwWhole, "泰山战士", 70, 1);
                AddRespawn(nwMap, nwWhole, "义马林树精", 60, 1);
                AddRespawn(nwMap, nwWhole, "义马林马匪", 60, 1);

                // 最深分支：105~108 + BOSS
                AddRespawn(neMap, neWhole, "义马林变异猩猩", 70, 1);
                AddRespawn(neMap, neWhole, "义马林变异蝙蝠", 70, 1);
                AddRespawn(neMap, neWhole, "义马林变异僵尸王", 60, 1);
                AddRespawn(neMap, neWhole, "义马林变异腾妖", 60, 1);
                AddRespawn(neMap, neWhole, "义马林老板", 1, 180);

                Console.WriteLine($"[PATCH] regions total now={regionCol.Binding.Count} moves={mvCol.Binding.Count} respawns={respCol.Binding.Count}");
                session.Save(true);
                Console.WriteLine("[PATCH] saved");
                return;
            }

            // ---------- 义马林回程门（C220）：南部→东部、西北部→南部、额头族部落→西北部 原本是单向 ----------
            if (mode == "mvfix")
            {
                var maps = session.GetCollection<MapInfo>().Binding;
                var regionCol = session.GetCollection<MapRegion>();
                var mvCol = session.GetCollection<MovementInfo>();

                MapInfo MapOf(string name)
                {
                    MapInfo mi = maps.FirstOrDefault(x => x.Description == name);
                    if (mi == null) throw new Exception("地图不存在: " + name);
                    return mi;
                }

                Dictionary<string, List<Point>> points = new Dictionary<string, List<Point>>();
                foreach (string line in File.ReadAllLines(@"D:\doubao\t\yimalin\points2.txt"))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] kv = line.Split('=');
                    string[] arr = kv[1].Split(',');
                    List<Point> list = new List<Point>();
                    for (int i = 0; i + 1 < arr.Length; i += 2)
                        list.Add(new Point(int.Parse(arr[i]), int.Parse(arr[i + 1])));
                    points[kv[0]] = list;
                }

                MapRegion MakeRegion(MapInfo mi, string desc, List<Point> pts)
                {
                    if (mi.Regions.Any(x => x.Description == desc))
                        throw new Exception($"区域已存在（本库打过补丁了）: {mi.Description}/{desc}");

                    MapRegion r = regionCol.CreateNewObject();
                    r.Map = mi;
                    r.Description = desc;
                    r.PointRegion = pts.ToArray();
                    r.Size = pts.Count;
                    Console.WriteLine($"[FIX] region {mi.Description} \"{desc}\" n={pts.Count} bbox={pts.Min(p => p.X)},{pts.Min(p => p.Y)}-{pts.Max(p => p.X)},{pts.Max(p => p.Y)}");
                    return r;
                }

                MovementInfo MakeMove(MapRegion src, MapRegion dst, MapIcon icon, string note)
                {
                    MovementInfo mv = mvCol.CreateNewObject();
                    mv.SourceRegion = src;
                    mv.DestinationRegion = dst;
                    mv.Icon = icon;
                    mv.RequiredClass = RequiredClass.All;
                    mv.Effect = MovementEffect.None;
                    Console.WriteLine($"[FIX] move {src.Map.Description}/{src.Description} -> {dst.Map.Description}/{dst.Description} icon={icon} ({note})");
                    return mv;
                }

                MapInfo east = MapOf("义马林东部");
                MapInfo south = MapOf("义马林南部");
                MapInfo nw = MapOf("义马林西北部");
                MapInfo fh = MapOf("额头族部落");

                MapRegion sBackOut = MakeRegion(south, "义马林东部出口", points["s_back_out"]);
                MapRegion eBackIn = MakeRegion(east, "义马林二层入口位置", points["e_back_in"]);
                MapRegion nwBackOut = MakeRegion(nw, "义马林南部出口", points["nw_back_out"]);
                MapRegion s3BackIn = MakeRegion(south, "义马林三层入口位置", points["s3_back_in"]);
                MapRegion fhBackOut = MakeRegion(fh, "义马林西北部出口", points["fh_back_out"]);
                MapRegion nwFhIn = MakeRegion(nw, "额头族部落入口位置", points["nw_fh_in"]);

                MakeMove(sBackOut, eBackIn, MapIcon.Up, "义马林南部 -> 义马林东部（回程，上一层）");
                MakeMove(nwBackOut, s3BackIn, MapIcon.Up, "义马林西北部 -> 义马林南部（回程，上一层）");
                MakeMove(fhBackOut, nwFhIn, MapIcon.Up, "额头族部落 -> 义马林西北部（回程）");

                Console.WriteLine($"[FIX] regions total now={regionCol.Binding.Count} moves={mvCol.Binding.Count}");
                session.Save(true);
                Console.WriteLine("[FIX] saved");
                return;
            }

            // ---------- 义马林系怪物铺满五片（C221）：453~459 全部「义马林」怪在五片都刷 ----------
            if (mode == "spawnmix")
            {
                var maps = session.GetCollection<MapInfo>().Binding;
                var respCol = session.GetCollection<RespawnInfo>();
                var monsters = session.GetCollection<MonsterInfo>().Binding;

                MapInfo MapOf(string name)
                {
                    MapInfo mi = maps.FirstOrDefault(x => x.Description == name);
                    if (mi == null) throw new Exception("地图不存在: " + name);
                    return mi;
                }

                MapRegion RegOf(MapInfo mi, string desc)
                {
                    MapRegion r = mi.Regions.FirstOrDefault(x => x.Description == desc);
                    if (r == null) throw new Exception($"区域不存在: {mi.Description}/{desc}");
                    return r;
                }

                int added = 0;

                void AddSpawn(string mapName, string regionDesc, string monName, int count)
                {
                    MapInfo mi = MapOf(mapName);
                    MapRegion r = RegOf(mi, regionDesc);
                    MonsterInfo m = monsters.FirstOrDefault(x => x.MonsterName == monName);
                    if (m == null) { Console.WriteLine($"[SPAWN][WARN] 怪物不存在: {monName}"); return; }

                    if (respCol.Binding.Any(x => x.Region == r && x.Monster == m))
                    {
                        Console.WriteLine($"[SPAWN] skip 已有 {mapName}/{regionDesc} {monName}");
                        return;
                    }

                    RespawnInfo rs = respCol.CreateNewObject();
                    rs.Monster = m;
                    rs.Region = r;
                    rs.Count = count;
                    rs.Delay = 1;
                    rs.DropSet = 0;
                    rs.EventSpawn = false;
                    rs.Announce = false;
                    added++;
                    Console.WriteLine($"[SPAWN] {mapName}/{regionDesc} {monName} lv={m.Level} count={count}");
                }

                string[] jx = { "义马林树精", "义马林变异蝙蝠", "义马林变异猩猩", "义马林马匪", "义马林变异僵尸王", "义马林变异腾妖" };

                // 东部 60~68：义马林系作为稀有的高阶遭遇，各 5 只
                foreach (string m in jx) AddSpawn("义马林东部", "整体刷怪区域", m, 5);
                // 南部 68~80：各 8 只
                foreach (string m in jx) AddSpawn("义马林南部", "二层整体刷怪区域", m, 8);
                // 西南部 85：各 10 只
                foreach (string m in jx) AddSpawn("义马林西南部", "整体刷怪区域", m, 10);
                // 西北部 88~105：已有树精/马匪各 60，补变异四只 20
                AddSpawn("义马林西北部", "三层整体刷怪区域", "义马林变异蝙蝠", 20);
                AddSpawn("义马林西北部", "三层整体刷怪区域", "义马林变异猩猩", 20);
                AddSpawn("义马林西北部", "三层整体刷怪区域", "义马林变异僵尸王", 20);
                AddSpawn("义马林西北部", "三层整体刷怪区域", "义马林变异腾妖", 20);
                // 东北部 105：已有变异四只，补树精/马匪 30
                AddSpawn("义马林东北部", "整体刷怪区域", "义马林树精", 30);
                AddSpawn("义马林东北部", "整体刷怪区域", "义马林马匪", 30);

                Console.WriteLine($"[SPAWN] added={added} respawns total now={respCol.Binding.Count}");
                session.Save(true);
                Console.WriteLine("[SPAWN] saved");
                return;
            }

            // ---------- 掉落查询（C221）：按怪物名过滤打印 DropInfo 明细 + 全库 DropSet 使用统计 ----------
            if (mode == "drops")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                string pat = Environment.GetEnvironmentVariable("ZIRCON_DSPAT") ?? "义马林";
                string[] pats = pat.Split(',');

                foreach (MonsterInfo m in monsters.Where(x => x.MonsterName != null && pats.Any(p => x.MonsterName.Contains(p))).OrderBy(x => x.Index))
                {
                    IEnumerable<DropInfo> ds = m.Drops == null ? Enumerable.Empty<DropInfo>() : m.Drops.Where(d => d.Item != null);
                    Console.WriteLine($"## {m.Index}|{m.MonsterName}|lv={m.Level}|boss={m.IsBoss}|drops={ds.Count()}");
                    foreach (DropInfo d in ds.OrderBy(x => x.DropSet).ThenByDescending(x => x.Chance))
                        Console.WriteLine($"   {d.Item.ItemName}|chance=1/{d.Chance}|amount={d.Amount}|set={d.DropSet}|partOnly={d.PartOnly}|rarity={(int)d.Item.Rarity}|itemIdx={d.Item.Index}");
                }

                var all = monsters.SelectMany(m => m.Drops == null ? Enumerable.Empty<DropInfo>() : m.Drops.Where(d => d.Item != null));
                Console.WriteLine("[SET] ===== DropSet 使用统计（全库） =====");
                foreach (var g in all.GroupBy(x => x.DropSet).OrderBy(g => g.Key))
                    Console.WriteLine($"[SET] set={g.Key} entries={g.Count()} monsters={g.Select(x => x.Monster?.MonsterName).Distinct().Count()}");
                return;
            }

            // ---------- 物品清单（C221）：按类型过滤，给掉落设计挑选物品 ----------
            if (mode == "items")
            {
                var items = session.GetCollection<ItemInfo>().Binding;
                string tf = Environment.GetEnvironmentVariable("ZIRCON_ITYPE") ?? "";
                foreach (ItemInfo it in items.Where(x => x.ItemName != null && (tf.Length == 0 || x.ItemType.ToString() == tf)).OrderBy(x => x.ItemType).ThenByDescending(x => x.Price))
                    Console.WriteLine($"IT|{it.Index}|{it.ItemName}|{it.ItemType}|rar={(int)it.Rarity}|price={it.Price}|stack={it.StackSize}|img={it.Image}");
                return;
            }

            // ---------- 地图倍率（C222）：打印地图 DropRate/Exp/Gold 倍率，用于掉落反算 ----------
            if (mode == "maprates")
            {
                var maps = session.GetCollection<MapInfo>().Binding;
                string mp = Environment.GetEnvironmentVariable("ZIRCON_MPAT") ?? "义马林";
                string[] mps = mp.Split(',');
                foreach (MapInfo mi in maps.Where(x => x.Description != null && mps.Any(p => x.Description.Contains(p))).OrderBy(x => x.Index))
                    Console.WriteLine($"MR|{mi.Index}|{mi.Description}|drop={mi.DropRate}-{mi.MaxDropRate}|exp={mi.ExperienceRate}-{mi.MaxExperienceRate}|gold={mi.GoldRate}-{mi.MaxGoldRate}");
                Console.WriteLine($"[MR] 地图总数={maps.Count}；DropRate>0 的地图数={maps.Count(x => x.DropRate > 0 || x.MaxDropRate > 0)}");
                return;
            }

            // ---------- 250 级 BOSS 清点（C222）：确认「Boss掉落倍率」的实际影响面 ----------
            if (mode == "boss250")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                foreach (MonsterInfo m in monsters.Where(x => x.IsBoss && x.Level == 250).OrderBy(x => x.Index))
                    Console.WriteLine($"B250|{m.Index}|{m.MonsterName}|lv={m.Level}|drops={(m.Drops == null ? -1 : m.Drops.Count)}");
                Console.WriteLine($"[B250] 250级BOSS数={monsters.Count(x => x.IsBoss && x.Level == 250)}；全库怪={monsters.Count}");
                return;
            }

            // ---------- 义马林系怪掉落重做（C221）：按「见件时间」+ C183 高级物品口径重建 7 只怪的掉落 ----------
            if (mode == "dropfix")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropCol = session.GetCollection<DropInfo>();

                // C222：按线上真实倍率分层标定（不再一刀切 ×66）
                //  普通怪 buffRate = 1 + DropRate装备 / ×(1+5000/100=51) / 地图 DropRate(义马林五片均为 0) → 51 × 职业搭配(≤1.3) ≈ 66
                //  稀世(Elite) 物品另有 eliteCap=20 硬封顶：小怪 buffRate 恒 >20 → 实际倍率恒等于 20
                //  250 级 BOSS 走 Config.Boss掉落倍率=200(×3)，再叠玩家 DropRate（行会+观察者+攻城 ≈1.55）≈ ×4.7，取 6 覆盖装备/药水
                const int RateSmall = 66;
                const int CapElite = 20;
                const int RateBoss = 6;

                string[] jxMobs = { "义马林树精", "义马林变异蝙蝠", "义马林变异猩猩", "义马林马匪", "义马林变异僵尸王", "义马林变异腾妖" };

                // 六只 105 级怪共用的基础层（有效 1/N = 乘过 Rate 后的真实手感；N=1 为必掉）
                var basePlan = new (int itemIdx, int eff, int amount)[]
                {
                    (1,    1,      80000),   // 金币 8 万
                    (829,  60,     5),       // 初级碎片
                    (1870, 80,     6),       // 灵宝碎片
                    (1883, 150,    3),       // 无极铸文-地
                    (1884, 300,    3),       // 无极铸文-天
                    (828,  200,    4),       // 制炼石
                    (1209, 400,    1),       // 立方体包
                    (1630, 12000,  1),       // 完璧符（C182 普通档 18.8h/件）
                    (1146, 1500,   1),       // 赤红火精
                    (1210, 2000,   1),       // 翡翠火精
                    (1097, 400000, 1),       // 金盒（C183 普通档下限）
                    (1885, 400000, 1),       // 精金铁玉（C183 普通档下限）
                };

                // 每只怪的身份货：按名字/外形分配，不重复同一件
                var perMob = new Dictionary<string, (int itemIdx, int eff, int amount)[]>
                {
                    ["义马林树精"] = new[] { (1140, 6000, 1), (1141, 8000, 1), (1143, 9000, 1), (1446, 20000, 1) },
                    ["义马林变异蝙蝠"] = new[] { (1140, 6000, 1), (1144, 8000, 1), (1166, 30000, 1), (1168, 50000, 1), (1440, 80000, 1) },
                    ["义马林变异猩猩"] = new[] { (1139, 12000, 1), (1204, 30000, 1), (1189, 50000, 1), (1444, 80000, 1) },
                    ["义马林马匪"] = new[] { (1142, 8000, 1), (1153, 30000, 1), (1194, 50000, 1), (1441, 80000, 1) },
                    ["义马林变异僵尸王"] = new[] { (1598, 15000, 1), (1599, 15000, 1), (1725, 20000, 1), (1165, 50000, 1), (1443, 80000, 1) },
                    ["义马林变异腾妖"] = new[] { (1401, 40000, 1), (1402, 40000, 1), (1403, 40000, 1), (1404, 40000, 1), (1683, 20000, 1), (1445, 80000, 1) },
                };

                // 250 级 BOSS 义马林老板（5 分钟一只，约 12 只/小时）
                var bossPlan = new (int itemIdx, int eff, int amount)[]
                {
                    (1,    1,     300000),   // 金币 30 万
                    (141,  1,     15),       // 急救丸（特）
                    (151,  1,     15),       // 清心丸（特）
                    (1870, 100,   10),       // 灵宝碎片
                    (829,  50,    10),       // 初级碎片
                    (828,  40,    6),        // 制炼石
                    (1883, 40,    4),        // 无极铸文-地
                    (1884, 100,   3),        // 无极铸文-天
                    (1209, 60,    1),        // 立方体包
                    (1630, 5000,  2),        // 完璧符
                    (1146, 100,   1),        // 赤红火精
                    (1210, 120,   1),        // 翡翠火精
                    (1885, 1500,  1),        // 精金铁玉
                    (1097, 2000,  1),        // 金盒
                    (1871, 800,   1),        // 奥丁之子
                    (1401, 1500,  1), (1402, 1500, 1), (1403, 1500, 1), (1404, 1500, 1),  // 雪域四武器
                    (1194, 600,   1), (1190, 600, 1), (1195, 600, 1), (1189, 600, 1),        // 圣系列四靴
                    (1163, 600,   1), (1164, 600, 1), (1165, 600, 1), (1166, 600, 1),        // 圣系列四项链
                    (1598, 600,   1), (1599, 600, 1), (1683, 600, 1), (1721, 600, 1), (1725, 600, 1), (1726, 600, 1),  // 仙/魔
                    (1440, 1500,  1), (1441, 1500, 1), (1442, 1500, 1), (1443, 1500, 1), (1444, 1500, 1), (1445, 1500, 1), // 神之套+伏羲境
                    (1212, 1500,  1),        // 天之盾
                    (1204, 800,   1), (1205, 800, 1),   // 踏天头盔/靴
                    (1148, 1200,  1), (1867, 1200, 1), (1866, 1200, 1), (1868, 1200, 1), (1869, 1200, 1),  // 法宝
                    (299,  600,   1), (300, 600, 1), (302, 600, 1), (303, 600, 1), (304, 600, 1), (305, 600, 1),  // 特戒
                    (1084, 400,   1), (1085, 400, 1), (1086, 400, 1), (1087, 400, 1),   // 技能书
                };

                // 1) 清空 7 只怪的旧掉落（含 Item 为空的脏行）
                string[] targets = jxMobs.Concat(new[] { "义马林老板" }).ToArray();
                int removed = 0;
                foreach (string mn in targets)
                {
                    MonsterInfo m = monsters.FirstOrDefault(x => x.MonsterName == mn);
                    if (m == null) { Console.WriteLine($"[DROP][WARN] 怪不存在: {mn}"); continue; }
                    foreach (DropInfo d in m.Drops.ToList()) { d.Delete(); removed++; }
                    Console.WriteLine($"[DROP] 清空 {mn} 旧掉落 {m.Drops.Count} 条剩余");
                }

                // 2) 重建
                int added = 0, miss = 0;
                void AddDrop(string mobName, int itemIdx, int eff, int amount, bool boss)
                {
                    MonsterInfo m = monsters.FirstOrDefault(x => x.MonsterName == mobName);
                    if (m == null) { Console.WriteLine($"[DROP][MISS] 怪不存在 {mobName}"); miss++; return; }
                    ItemInfo it = itemInfos.FirstOrDefault(x => x.Index == itemIdx);
                    if (it == null) { Console.WriteLine($"[DROP][MISS] 物品 idx={itemIdx} 不存在"); miss++; return; }
                    int rate = boss ? RateBoss : (it.Rarity == Rarity.Elite ? CapElite : RateSmall);
                    DropInfo d = dropCol.CreateNewObject();
                    d.Item = it;
                    d.Monster = m;
                    m.Drops.Add(d);
                    d.Chance = eff <= 1 ? 1 : eff * rate;
                    d.Amount = amount;
                    d.DropSet = 0;
                    d.PartOnly = false;
                    d.EasterEvent = false;
                    Console.WriteLine($"[DROP] {mobName} | {it.ItemName} | rar={(int)it.Rarity} | eff=1/{eff} ×{rate} → 1/{d.Chance}");
                    added++;
                }

                foreach (string mn in jxMobs)
                {
                    foreach (var p in basePlan) AddDrop(mn, p.itemIdx, p.eff, p.amount, false);
                    foreach (var p in perMob[mn]) AddDrop(mn, p.itemIdx, p.eff, p.amount, false);
                }
                foreach (var p in bossPlan) AddDrop("义马林老板", p.itemIdx, p.eff, p.amount, true);

                Console.WriteLine($"[DROP] removed={removed} added={added} miss={miss}");
                session.Save(true);
                Console.WriteLine("[DROP] saved");

                Session s5 = new Session(SessionMode.Both, root, backup);
                var ms5 = s5.GetCollection<MonsterInfo>().Binding;
                foreach (string mn in targets)
                {
                    MonsterInfo mm = ms5.FirstOrDefault(x => x.MonsterName == mn);
                    Console.WriteLine($"[DROP] REOPEN {mn} drops={(mm?.Drops == null ? -1 : mm.Drops.Count(x => x.Item != null))}");
                }
                Console.WriteLine("[DROP] done");
                return;
            }

            // ---------- NPC 商店页清单（C223）：给「背包扩展券」找售卖入口 ----------
            if (mode == "goods")
            {
                var pages = session.GetCollection<NPCPage>().Binding;
                var npcs = session.GetCollection<NPCInfo>().Binding;
                var allGoods = session.GetCollection<NPCGood>().Binding;

                string gf = Environment.GetEnvironmentVariable("ZIRCON_GOODSF") ?? "";
                Console.WriteLine($"[GOODS] total goods={allGoods.Count} pages={pages.Count}");

                foreach (NPCGood g in allGoods.Take(15))
                    Console.WriteLine($"[G] idx={g.Index} page={(g.Page == null ? "NULL" : g.Page.Index.ToString())} item={(g.Item == null ? "NULL" : g.Item.ItemName)} rate={g.Rate}");

                foreach (var grp in allGoods.Where(g => g.Page != null).GroupBy(g => g.Page.Index).OrderBy(g => g.Key))
                {
                    Console.WriteLine($"[PAGE] {grp.Key} n={grp.Count()} items={string.Join(",", grp.Select(g => g.Item == null ? "?" : g.Item.ItemName).Take(12))}");
                }

                // 商店子页归属：哪个 NPC 的哪个按钮跳到该页
                string wantPg = Environment.GetEnvironmentVariable("ZIRCON_PAGEOWNERS") ?? "";
                if (wantPg.Length > 0)
                {
                    int[] want = wantPg.Split(',').Select(x => int.Parse(x.Trim())).ToArray();
                    foreach (NPCPage pg in pages)
                    {
                        if (pg.Buttons == null) continue;
                        foreach (NPCButton b in pg.Buttons)
                        {
                            if (b.DestinationPage == null || !want.Contains(b.DestinationPage.Index)) continue;
                            List<string> owners = npcs.Where(x => x.EntryPage == pg && x.NPCName != null).Select(x => x.NPCName).ToList();
                            Console.WriteLine($"[OWNER] dest={b.DestinationPage.Index} fromPage={pg.Index} btn={b.ButtonID} npcs={string.Join("/", owners)}");
                        }
                    }
                    // 直接挂在入口页的情况
                    foreach (NPCPage pg in pages.Where(p => want.Contains(p.Index)))
                    {
                        List<string> owners = npcs.Where(x => x.EntryPage == pg && x.NPCName != null).Select(x => x.NPCName).ToList();
                        Console.WriteLine($"[OWNER-DIRECT] page={pg.Index} npcs={string.Join("/", owners)}");
                    }
                }

                foreach (NPCPage pg in pages.OrderBy(x => x.Index))
                {
                    List<string> owners = npcs.Where(x => x.EntryPage == pg && x.NPCName != null).Select(x => x.NPCName).ToList();

                    if (owners.Count == 0) continue;
                    if (gf.Length > 0 && !owners.Any(n => n.Contains(gf))) continue;

                    List<NPCGood> gs = allGoods.Where(g => g.Page == pg).ToList();

                    Console.WriteLine($"PG|{pg.Index}|npcs={string.Join("/", owners)}|goods={gs.Count}|items={string.Join(",", gs.Take(8).Select(g => g.Item == null ? "?" : g.Item.ItemName))}");
                }
                return;
            }

            // ---------- 新建「背包扩展券」并挂到杂货铺（C223） ----------
            if (mode == "bagticket")
            {
                const string TICKET_NAME = "背包扩展券";
                const int TICKET_PRICE = 200000;

                var itemInfos2 = session.GetCollection<ItemInfo>().Binding;
                var itemCol = session.GetCollection<ItemInfo>();
                var pages = session.GetCollection<NPCPage>().Binding;
                var npcs = session.GetCollection<NPCInfo>().Binding;

                ItemInfo ticket = itemInfos2.FirstOrDefault(x => x.ItemName == TICKET_NAME);
                bool created = false;

                if (ticket == null)
                {
                    ticket = itemCol.CreateNewObject();
                    ticket.ItemName = TICKET_NAME;
                    created = true;
                }

                ItemInfo cityScroll = itemInfos2.FirstOrDefault(x => x.ItemName == "回城卷");

                ticket.ItemType = ItemType.Consumable;
                ticket.Shape = 30;
                ticket.Effect = ItemEffect.None;
                ticket.Image = cityScroll?.Image ?? ticket.Image;
                ticket.Price = TICKET_PRICE;
                ticket.SellRate = 0.1M;
                ticket.Weight = 0;
                ticket.StackSize = 1;
                ticket.Rarity = Rarity.Common;
                ticket.CanSell = true;
                ticket.CanStore = true;
                ticket.CanTrade = true;
                ticket.CanDrop = true;
                ticket.CanDeathDrop = false;
                ticket.CanAutoPot = false;
                ticket.Description = "使用后角色背包增加 7 格，49 格起最多扩到 63 格（7×9）。达到上限后使用不会消耗。";

                Console.WriteLine($"[BAG] item={(created ? "create" : "exists")} idx={ticket.Index} name={ticket.ItemName} shape={ticket.Shape} price={ticket.Price} image={ticket.Image}");

                string pgEnv = Environment.GetEnvironmentVariable("ZIRCON_BAGPAGES") ?? "";
                List<NPCPage> targets;

                if (pgEnv.Length > 0)
                {
                    int[] idxs = pgEnv.Split(',').Select(x => int.Parse(x.Trim())).ToArray();
                    targets = pages.Where(x => idxs.Contains(x.Index)).ToList();
                }
                else
                {
                    // 默认：所有卖「回城卷」的商店页（=城镇杂货商/药店）
                    targets = pages.Where(x => x.Goods != null && x.Goods.Any(g => g.Item != null && g.Item.ItemName == "回城卷")).ToList();
                }

                var goodCol = session.GetCollection<NPCGood>();

                foreach (NPCPage pg in targets)
                {
                    if (pg.Goods.Any(g => g.Item == ticket))
                    {
                        Console.WriteLine($"[BAG] page {pg.Index} 已有该商品，跳过");
                        continue;
                    }

                    NPCGood good = goodCol.CreateNewObject();
                    good.Page = pg;
                    good.Item = ticket;
                    good.Rate = 1M;
                    pg.Goods.Add(good);

                    string owner = string.Join("/", npcs.Where(x => x.EntryPage == pg && x.NPCName != null).Select(x => x.NPCName));

                    Console.WriteLine($"[BAG] page {pg.Index} 上架 → {owner} cost={good.Cost}");
                }

                session.Save(true);
                Console.WriteLine("[BAG] saved");

                Session s6 = new Session(SessionMode.Both, root, backup);
                var its6 = s6.GetCollection<ItemInfo>().Binding;
                var gs6 = s6.GetCollection<NPCGood>().Binding;
                ItemInfo t6 = its6.FirstOrDefault(x => x.ItemName == TICKET_NAME);
                List<NPCGood> tg6 = gs6.Where(g => g.Item != null && g.Item.ItemName == TICKET_NAME).ToList();
                Console.WriteLine($"[BAG] REOPEN idx={t6?.Index} price={t6?.Price} shape={t6?.Shape} image={t6?.Image} goods={tg6.Count} onPages={string.Join(",", tg6.Select(g => g.Page == null ? "NULL" : g.Page.Index.ToString()))}");
                return;
            }


            // ---------- 背包扩展券改到元宝商城（C223 修订） ----------
            if (mode == "bagstore")
            {
                const string TICKET_NAME = "背包扩展券";

                var itemInfos3 = session.GetCollection<ItemInfo>().Binding;
                var goods3 = session.GetCollection<NPCGood>().Binding;
                var store3 = session.GetCollection<StoreInfo>().Binding;
                var storeCol = session.GetCollection<StoreInfo>();
                var goodCol = session.GetCollection<NPCGood>();

                ItemInfo tk = itemInfos3.FirstOrDefault(x => x.ItemName == TICKET_NAME);
                if (tk == null) { Console.WriteLine("[STORE] 找不到背包扩展券，先跑 bagticket"); return; }

                int keyImg = 0;
                string keyImgEnv = Environment.GetEnvironmentVariable("ZIRCON_KEYIMG") ?? "";
                if (keyImgEnv.Length > 0) keyImg = int.Parse(keyImgEnv);
                if (keyImg <= 0)
                {
                    ItemInfo keyItem = itemInfos3.Where(x => x.ItemName != null && (x.ItemName.Contains("钥匙") || x.ItemName.Contains("锁匙")) && x.Image > 0)
                                                  .OrderBy(x => x.ItemName.Length).FirstOrDefault();
                    if (keyItem != null)
                    {
                        keyImg = keyItem.Image;
                        Console.WriteLine($"[STORE] 钥匙图标取自 {keyItem.ItemName} idx={keyItem.Index} img={keyImg}");
                    }
                }
                if (keyImg > 0) tk.Image = keyImg;

                int storePrice = 200;
                string priceEnv = Environment.GetEnvironmentVariable("ZIRCON_STOREPRICE") ?? "";
                if (priceEnv.Length > 0) storePrice = int.Parse(priceEnv);

                tk.ItemType = ItemType.Consumable;
                tk.Shape = 30;
                tk.Effect = ItemEffect.None;
                tk.Price = 0;
                tk.SellRate = 0;
                tk.Weight = 0;
                tk.StackSize = 1;
                tk.Rarity = Rarity.Common;
                tk.CanSell = false;
                tk.CanStore = true;
                tk.CanTrade = false;
                tk.CanDrop = false;
                tk.CanDeathDrop = false;
                tk.CanAutoPot = false;
                tk.Description = $"元宝商城出售（{storePrice} 元宝）。使用后角色背包增加 7 格，49 格起最多扩到 63 格（7×9）。达到上限后使用不会消耗。";

                int removed = 0;
                foreach (NPCGood g in goods3.Where(g => g.Item == tk).ToList())
                {
                    Console.WriteLine($"[STORE] 下架杂货页 {g.Page?.Index} 的商品 good={g.Index}");
                    goodCol.Binding.Remove(g);
                    removed++;
                }

                Console.WriteLine($"[STORE] 现有商城条目={store3.Count}");
                foreach (StoreInfo ex in store3.Where(x => x.Item != null).OrderBy(x => x.Price).Take(12))
                    Console.WriteLine($"[STORE] 参考 {ex.Item.ItemName} 元宝={ex.Price} 猎金={ex.HuntGoldPrice} 上架={ex.Available} filter={ex.Filter}");

                StoreInfo si = store3.FirstOrDefault(x => x.Item == tk);
                if (si == null) si = storeCol.CreateNewObject();
                si.Item = tk;
                si.Price = storePrice;
                si.HuntGoldPrice = 0;
                si.Filter = "功能, 消耗品";
                si.Available = true;
                si.Duration = 0;

                session.Save(true);
                Console.WriteLine($"[STORE] saved 下架={removed} 商城价={storePrice} 元宝 img={tk.Image}");

                Session s7 = new Session(SessionMode.Both, root, backup);
                var st7 = s7.GetCollection<StoreInfo>().Binding;
                var gd7 = s7.GetCollection<NPCGood>().Binding;
                var it7 = s7.GetCollection<ItemInfo>().Binding.FirstOrDefault(x => x.ItemName == TICKET_NAME);
                StoreInfo si7 = st7.FirstOrDefault(x => x.Item != null && x.Item.ItemName == TICKET_NAME);
                Console.WriteLine($"[STORE] REOPEN idx={it7?.Index} img={it7?.Image} price={it7?.Price} canSell={it7?.CanSell} storeIdx={si7?.Index} storePrice={si7?.Price} avail={si7?.Available} goodsLeft={gd7.Count(g => g.Item == it7)}");
                return;
            }

            if (mode == "mobinfo")
            {
                var respawns = session.GetCollection<RespawnInfo>().Binding;
                var monsters = session.GetCollection<MonsterInfo>().Binding;

                Console.WriteLine($"[MOB] respawns={respawns.Count} monsters={monsters.Count}");

                foreach (RespawnInfo r in respawns.OrderBy(x => x.Region?.Map?.Description))
                {
                    string mapName = r.Region?.Map?.Description ?? "<nomap>";
                    if (!mapName.Contains("义马林") && !mapName.Contains("雪域") && !mapName.Contains("额头")) continue;

                    Console.WriteLine($"RS|{mapName}|{r.Region?.Description}|{r.Monster?.MonsterName}|lv={r.Monster?.Level}|count={r.Count}|delay={r.Delay}|drop={r.DropSet}|evt={r.EventSpawn}|idx={r.Index}");
                }

                // 义马林一带可能用到的怪：按等级 40~200 列出，供设计梯度
                Console.WriteLine("[MOBLIST]");
                foreach (MonsterInfo m in monsters.Where(x => x.Level >= 40 && x.Level <= 200).OrderBy(x => x.Level))
                {
                    string tags = "";
                    if (m.IsBoss) tags += "BOSS ";
                    Console.WriteLine($"M|{m.Index}|{m.MonsterName}|lv={m.Level}|{tags}");
                }
                return;
            }

            // ---------- 安全区/绑定点诊断：新角色「生成角色失败」时查这里 ----------
            if (mode == "safezone")
            {
                var szs = session.GetCollection<SafeZoneInfo>().Binding;
                var maps = session.GetCollection<MapInfo>().Binding;
                Console.WriteLine($"[SZ] SafeZoneInfo count={szs.Count}");
                foreach (SafeZoneInfo sz in szs)
                {
                    MapRegion reg = sz.Region;
                    MapRegion bind = sz.BindRegion;
                    int vbp = sz.ValidBindPoints == null ? -1 : sz.ValidBindPoints.Count;
                    int bindPts = bind == null ? -1 : (bind.PointList == null ? -1 : bind.PointList.Count);
                    Console.WriteLine($"[SZ] idx={sz.Index} start={sz.StartClass} red={sz.RedZone} | Region=\"{reg?.Description ?? "-"}\"@{(reg?.Map?.Description ?? "-")} | BindRegion=\"{bind?.Description ?? "-"}\"@{(bind?.Map?.Description ?? "-")} | ValidBindPoints={vbp} | BindRegion.PointList={bindPts}");
                    if (bind != null && bind.Map != null)
                        Console.WriteLine($"      bindMap={bind.Map.Description} file={bind.Map.FileName} MinLv={bind.Map.MinimumLevel} MaxLv={bind.Map.MaximumLevel}");
                }
                Console.WriteLine("[SZ] ---- 地图等级门槛 ----");
                foreach (MapInfo m in maps)
                    Console.WriteLine($"[MAP] {m.Description} file={m.FileName} MinLv={m.MinimumLevel} MaxLv={m.MaximumLevel} regions={(m.Regions == null ? -1 : m.Regions.Count)}");
                return;
            }

            // ---------- 出生点可落性诊断：出生区点数 / bbox / 被 NPC 12 格覆盖比例 ----------
            if (mode == "spawnapply")
            {
                string planPath = Environment.GetEnvironmentVariable("ZIRCON_PLAN");
                bool dryRun = Environment.GetEnvironmentVariable("ZIRCON_DRYRUN") == "1";
                if (string.IsNullOrWhiteSpace(planPath) || !File.Exists(planPath))
                    throw new Exception("缺少刷新计划文件（环境变量 ZIRCON_PLAN）");

                var mapsApply = session.GetCollection<MapInfo>().Binding;
                var monstersApply = session.GetCollection<MonsterInfo>().Binding;
                var respCol = session.GetCollection<RespawnInfo>();

                int RegionScore(MapRegion r)
                {
                    if (r == null) return 0;
                    int n = r.PointRegion == null ? 0 : r.PointRegion.Length;
                    if (n > 0) return n;
                    if (r.BitRegion == null) return 0;
                    int c = 0;
                    foreach (bool b in r.BitRegion) if (b) c++;
                    return c / 1000;
                }

                bool showRegions = Environment.GetEnvironmentVariable("ZIRCON_SHOWREGIONS") == "1";

                string[] badKeys = { "door", "landing", "入口", "传送", "落点", "安全区", "safe", "gomap", "回城", "出生" };
                string[] goodKeys = { "刷怪", "whole map", "monster", "spawn", "荒野", "field" };

                MapRegion PickRegion(MapInfo m, string hint, Func<MapRegion, int> score)
                {
                    var all = m.Regions.Where(x => x != null && score(x) > 0).ToList();
                    if (all.Count == 0) return null;

                    if (!string.IsNullOrEmpty(hint))
                    {
                        MapRegion hit = all.Where(x => (x.Description ?? "").IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                                           .OrderByDescending(score).FirstOrDefault();
                        if (hit != null) return hit;
                        Console.WriteLine("[PLAN] 区域关键字未命中，自动挑选: " + hint);
                    }

                    var clean = all.Where(x => !badKeys.Any(k => (x.Description ?? "").ToLower().Contains(k))).ToList();
                    if (clean.Count == 0) clean = all;

                    var good = clean.Where(x => goodKeys.Any(k => (x.Description ?? "").ToLower().Contains(k))).ToList();
                    return (good.Count > 0 ? good : clean).OrderByDescending(score).First();
                }

                int made = 0, skipped = 0;
                foreach (string raw in File.ReadAllLines(planPath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string[] parts = line.Split(new[] { ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 3) { Console.WriteLine("[PLAN] 格式错误: " + line); skipped++; continue; }

                    int monIdx, count;
                    if (!int.TryParse(parts[0].Trim(), out monIdx) || !int.TryParse(parts[2].Trim(), out count))
                    { Console.WriteLine("[PLAN] 数字解析失败: " + line); skipped++; continue; }
                    string mapKey = parts[1].Trim().Trim('"');

                    int mapIdx;
                    MapInfo map = int.TryParse(mapKey, out mapIdx)
                        ? mapsApply.FirstOrDefault(x => x.Index == mapIdx)
                        : mapsApply.FirstOrDefault(x => x.Description != null && x.Description.Trim() == mapKey);
                    if (map == null)
                    {
                        Console.WriteLine("[PLAN] 跳过（无此地图）: " + mapKey + "  [库内地图数=" + mapsApply.Count + "]");
                        skipped++; continue;
                    }
                    MonsterInfo mi = monstersApply.FirstOrDefault(x => x.Index == monIdx);
                    if (mi == null) { Console.WriteLine("[PLAN] 跳过（无此怪物）: idx=" + monIdx); skipped++; continue; }

                    if (respCol.Binding.Any(x => x.Monster == mi && x.Region != null && x.Region.Map == map))
                    { Console.WriteLine("[PLAN] 已存在，跳过: " + mi.MonsterName + " @ " + map.Description); skipped++; continue; }

                    var refRow = respCol.Binding.FirstOrDefault(x => x.Region != null && x.Region.Map == map && x.Delay > 0);
                    int delay = refRow != null ? refRow.Delay : 10;
                    if (parts.Length >= 4)
                    {
                        int d;
                        if (int.TryParse(parts[3].Trim(), out d) && d > 0) delay = d;
                    }
                    string regionHint = parts.Length >= 5 ? parts[4].Trim().Trim('"') : "";

                    if (showRegions)
                    {
                        Console.WriteLine("[PLAN] ---- " + map.Description + " 的区域 ----");
                        foreach (MapRegion rr in map.Regions.Where(x => x != null).OrderByDescending(RegionScore))
                            Console.WriteLine(string.Format("         score={0,-6} \"{1}\"", RegionScore(rr), rr.Description));
                    }

                    MapRegion region = PickRegion(map, regionHint, RegionScore);
                    if (region == null) { Console.WriteLine("[PLAN] 跳过（地图无可用区域）: " + map.Description); skipped++; continue; }

                    Console.WriteLine(string.Format("[PLAN] {0} {1}(idx={2},lv{3}) @ {4}(idx={5}) 区域=\"{6}\" 量={7} 间隔={8}分{9}",
                        dryRun ? "预览" : "创建", mi.MonsterName, mi.Index, mi.Level, map.Description, map.Index,
                        region.Description, count, delay, mi.Drops == null ? "" : ",drops=" + mi.Drops.Count));

                    if (dryRun) continue;

                    RespawnInfo ri = respCol.CreateNewObject();
                    ri.Monster = mi;
                    ri.Region = region;
                    ri.Count = count;
                    ri.Delay = delay;
                    ri.EventSpawn = false;
                    ri.Announce = false;
                    ri.EasterEventChance = 0;
                    made++;
                }

                if (!dryRun && made > 0)
                {
                    session.Save(true);
                    Console.WriteLine("[PLAN] 已保存 System.db，新建 " + made + " 条，跳过 " + skipped + " 条");
                }
                else
                {
                    Console.WriteLine("[PLAN] 预览结束：待建 " + made + " 条（预览模式下不计数），跳过 " + skipped + " 条，未写库");
                }
                return;
            }

            if (mode == "spawncheck")
            {
                Config.MapPath = Path.Combine(root, "Map") + Path.DirectorySeparatorChar;
                var szs2 = session.GetCollection<SafeZoneInfo>().Binding;
                var npcs = session.GetCollection<NPCInfo>().Binding;

                int MapW(MapInfo mi)
                {
                    string f = Path.Combine(Config.MapPath, mi.FileName + ".map");
                    if (!File.Exists(f)) return 0;
                    byte[] b = File.ReadAllBytes(f);
                    return (b[23] << 8) | b[22];
                }

                List<Point> Pts(MapRegion r, int w)
                {
                    var l = new List<Point>();
                    if (r == null) return l;
                    if (r.BitRegion != null && w > 0)
                    {
                        for (int i = 0; i < r.BitRegion.Length; i++) if (r.BitRegion[i]) l.Add(new Point(i % w, i / w));
                    }
                    else if (r.PointRegion != null) l.AddRange(r.PointRegion);
                    return l;
                }

                foreach (SafeZoneInfo sz in szs2)
                {
                    MapRegion bind = sz.BindRegion;
                    if (bind == null || bind.Map == null) { Console.WriteLine($"[SC] idx={sz.Index} start={sz.StartClass} BindRegion=NULL"); continue; }
                    MapInfo mi = bind.Map;
                    int w = MapW(mi);
                    var pts = Pts(bind, w);
                    Console.WriteLine($"[SC] idx={sz.Index} start={sz.StartClass} map={mi.Description} file={mi.FileName} w={w} bindPts={pts.Count} MinLv={mi.MinimumLevel}");
                    if (pts.Count > 0)
                        Console.WriteLine($"     bbox={pts.Min(p => p.X)},{pts.Min(p => p.Y)}-{pts.Max(p => p.X)},{pts.Max(p => p.Y)}");

                    var mnpcs = npcs.Where(n => n.Region != null && n.Region.Map == mi).ToList();
                    Console.WriteLine($"     NPC={mnpcs.Count}");
                    var npcPts = new List<Point>();
                    foreach (NPCInfo n in mnpcs)
                    {
                        var np = Pts(n.Region, w);
                        npcPts.AddRange(np);
                        string bb = np.Count > 0 ? $"{np.Min(p => p.X)},{np.Min(p => p.Y)}-{np.Max(p => p.X)},{np.Max(p => p.Y)}" : "-";
                        Console.WriteLine($"       NPC \"{n.NPCName}\" region=\"{n.Region?.Description}\" pts={np.Count} bbox={bb}");
                    }
                    if (pts.Count > 0 && npcPts.Count > 0)
                    {
                        int blocked = 0;
                        foreach (Point p in pts)
                        {
                            foreach (Point q in npcPts)
                                if (Math.Abs(p.X - q.X) <= 12 && Math.Abs(p.Y - q.Y) <= 12) { blocked++; break; }
                        }
                        Console.WriteLine($"     >>> 出生点被 NPC 12 格覆盖: {blocked}/{pts.Count} ({(double)blocked * 100 / pts.Count:F1}%)");
                    }
                }
                return;
            }

            // ---------- 刷新审计：哪些怪一张地图都没有刷新 ----------
            if (mode == "spawnaudit")
            {
                var allMonsters = session.GetCollection<MonsterInfo>().Binding;
                var allRespawns = session.GetCollection<RespawnInfo>().Binding;

                Console.WriteLine($"[SA] monsters={allMonsters.Count} respawns={allRespawns.Count}");

                var map = new Dictionary<int, List<RespawnInfo>>();
                foreach (RespawnInfo r in allRespawns)
                {
                    int key = r.Monster == null ? -1 : r.Monster.Index;
                    if (!map.TryGetValue(key, out var lst)) { lst = new List<RespawnInfo>(); map[key] = lst; }
                    lst.Add(r);
                }
                if (map.TryGetValue(-1, out var orphan))
                    Console.WriteLine($"[SA][WARN] 指向空怪物的刷新条目={orphan.Count}");

                int hasSpawn = 0, noSpawn = 0;
                foreach (MonsterInfo m in allMonsters.OrderBy(x => x.Level).ThenBy(x => x.MonsterName))
                {
                    map.TryGetValue(m.Index, out var list);
                    int normal = list == null ? 0 : list.Count(x => !x.EventSpawn);
                    int evt = list == null ? 0 : list.Count(x => x.EventSpawn);
                    string maps = list == null ? "" : string.Join(";", list
                        .Where(x => x.Region != null && x.Region.Map != null)
                        .GroupBy(x => x.Region.Map.Description)
                        .Select(g => $"{g.Key}x{g.Sum(y => y.Count)}"));

                    if (normal == 0)
                    {
                        noSpawn++;
                        Console.WriteLine($"[ZERO] idx={m.Index} name=\"{m.MonsterName}\" lvl={m.Level} boss={(m.IsBoss ? 1 : 0)} ai={m.AI} flag={m.Flag} tame={(m.CanTame ? 1 : 0)} evt={evt} drops={(m.Drops == null ? 0 : m.Drops.Count)} quest={(m.QuestDetails == null ? 0 : m.QuestDetails.Count)}");
                    }
                    else
                    {
                        hasSpawn++;
                        Console.WriteLine($"[HAVE] name=\"{m.MonsterName}\" lvl={m.Level} boss={(m.IsBoss ? 1 : 0)} normal={normal} evt={evt} maps={maps}");
                    }
                }
                Console.WriteLine($"[SA] 有刷新={hasSpawn} 无刷新={noSpawn}");
                return;
            }

            // ---------- 地图刷怪总览：每张地图现有刷新条目与怪物等级分布 ----------
            if (mode == "spawnmap")
            {
                var allMonsters2 = session.GetCollection<MonsterInfo>().Binding;
                var allRespawns2 = session.GetCollection<RespawnInfo>().Binding;
                var map3 = new Dictionary<int, List<RespawnInfo>>();
                foreach (RespawnInfo r in allRespawns2)
                {
                    if (r.Monster == null) continue;
                    if (!map3.TryGetValue(r.Monster.Index, out var lst)) { lst = new List<RespawnInfo>(); map3[r.Monster.Index] = lst; }
                    lst.Add(r);
                }

                Console.WriteLine($"[SM] maps={session.GetCollection<MapInfo>().Binding.Count} respawns={allRespawns2.Count}");

                foreach (MapInfo mi in session.GetCollection<MapInfo>().Binding.OrderBy(x => x.Index))
                {
                    int regionCount = mi.Regions == null ? 0 : mi.Regions.Count;
                    var rs = allRespawns2.Where(x => x.Region != null && x.Region.Map != null && x.Region.Map.Index == mi.Index).ToList();
                    int total = rs.Sum(x => x.Count);
                    string detail = string.Join(";", rs.GroupBy(x => x.Monster)
                        .Where(g => g.Key != null)
                        .OrderBy(g => g.Key.Level)
                        .Select(g => $"{g.Key.MonsterName}(lv{g.Key.Level})x{g.Sum(y => y.Count)}"));
                    Console.WriteLine($"[MAP] idx={mi.Index} name=\"{mi.Description}\" file={mi.FileName} minLv={mi.MinimumLevel} regions={regionCount} entries={rs.Count} total={total} mons={detail}");
                }
                return;
            }

            // ---------- 区域导出：目标地图的所有 MapRegion（名/类型/点数/包围盒/样例点） ----------
            if (mode == "regiondump")
            {
                var targets = new[] { "雪域小镇", "义马林东部", "义马林南部", "义马林西南部", "义马林西北部", "义马林东北部", "额头族部落", "额头族森林地带" };
                var maps = session.GetCollection<MapInfo>().Binding;
                var regs = session.GetCollection<MapRegion>().Binding;

                foreach (string target in targets)
                {
                    MapInfo mi = maps.FirstOrDefault(x => x.Description == target);
                    if (mi == null) { Console.WriteLine($"[RG] {target} : NOT FOUND"); continue; }

                    int w = 0, h = 0;
                    string mapFile = Path.Combine(Config.MapPath, mi.FileName + ".map");
                    if (File.Exists(mapFile))
                    {
                        byte[] b = File.ReadAllBytes(mapFile);
                        w = (b[23] << 8) | b[22];
                        h = (b[25] << 8) | b[24];
                    }

                    Console.WriteLine($"[RG] {target} file={mi.FileName} size={w}x{h} regions={mi.Regions.Count}");

                    foreach (MapRegion r in mi.Regions)
                    {
                        int cnt = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                        List<Point> pts = new List<Point>();

                        if (r.BitRegion != null && w > 0)
                        {
                            for (int i = 0; i < r.BitRegion.Length; i++)
                            {
                                if (!r.BitRegion[i]) continue;
                                Point p = new Point(i % w, i / w);
                                cnt++; pts.Add(p);
                                if (p.X < minX) minX = p.X;
                                if (p.Y < minY) minY = p.Y;
                                if (p.X > maxX) maxX = p.X;
                                if (p.Y > maxY) maxY = p.Y;
                            }
                        }
                        else if (r.PointRegion != null)
                        {
                            foreach (Point p in r.PointRegion)
                            {
                                cnt++; pts.Add(p);
                                if (p.X < minX) minX = p.X;
                                if (p.Y < minY) minY = p.Y;
                                if (p.X > maxX) maxX = p.X;
                                if (p.Y > maxY) maxY = p.Y;
                            }
                        }

                        string samples = string.Join(";", pts.Where((p, i) => pts.Count <= 12 || i % Math.Max(1, pts.Count / 8) == 0).Take(8).Select(p => p.X + "," + p.Y));

                        Console.WriteLine($"    [{r.Index}] \"{r.Description}\" kind={(r.BitRegion != null ? "BIT" : "POINT")} n={cnt} bbox={minX},{minY}-{maxX},{maxY} size={r.Size} samples={samples}");
                    }
                }
                return;
            }

            // ---------- 器魄诊断：列出所有角色背包/槽里的器魄物品 ----------
            if (mode == "resave")
            {
                session.Save(true);
                Console.WriteLine("[RESAVE] done");
                return;
            }

            if (mode == "soul")
            {
                foreach (var c in characters)
                {
                    var souls = c.Items.Where(x => x.Slot < 0 || (x.Info != null && x.Info.ItemType.ToString().StartsWith("Gem"))).ToList();
                    if (souls.Count == 0) continue;
                    Console.WriteLine($"[SOUL] char={c.CharacterName} total={souls.Count}");
                    foreach (var it in souls)
                    {
                        string info = it.Info == null
                            ? "Info=NULL"
                            : $"idx={it.Info.Index} type={it.Info.ItemType} set={(it.Info.Set == null ? "-" : it.Info.Set.SetName)}";
                        int sum = 0;
                        if (it.Info != null)
                            foreach (var st in new[] { Stat.MaxDC, Stat.MaxMC, Stat.MaxSC, Stat.Health, Stat.Mana, Stat.MaxAC, Stat.MaxMR })
                                sum += it.Info.Stats[st];
                        Console.WriteLine($"    slot={it.Slot} count={it.Count} {info} statSum={sum}");
                    }
                }
                return;
            }

            // ---------- 0.6 伙伴等级表（背包格子/负重） ----------
            if (mode == "companion")
            {
                var lvls = session.GetCollection<CompanionLevelInfo>().Binding;
                Console.WriteLine($"[COMPLVL] total={lvls.Count}");
                foreach (var l in lvls.OrderBy(x => x.Level))
                    Console.WriteLine($"    lv={l.Level} space={l.InventorySpace} weight={l.InventoryWeight} maxExp={l.MaxExperience} maxHunger={l.MaxHunger}");
                return;
            }

            // ---------- 0.7 导出技能清单（2.2.1 假人职业技能核对用） ----------
            if (mode == "magics")
            {
                var magicInfos = session.GetCollection<MagicInfo>().Binding;
                Console.WriteLine($"[MAGICS] total={magicInfos.Count}");
                foreach (var m in magicInfos.OrderBy(x => x.Class).ThenBy(x => (int)x.Magic))
                {
                    Console.WriteLine($"    class={m.Class} magic={(int)m.Magic} {m.Name} need1={m.NeedLevel1} need2={m.NeedLevel2} need3={m.NeedLevel3} cost={m.BaseCost} lvlCost={m.LevelCost} mode={m.Mode} school={m.School} delay={m.Delay}");
                }
                return;
            }

            // ---------- 0.75 技能全字段导出（描述/图标核对用） ----------
            if (mode == "magicsfull")
            {
                var magicInfosAll = session.GetCollection<MagicInfo>().Binding;
                Console.WriteLine($"[MFULL] total={magicInfosAll.Count}");
                foreach (var m in magicInfosAll.OrderBy(x => (int)x.Magic))
                {
                    string desc = (m.Description ?? "").Replace("\r", "").Replace("\n", "\\n");
                    Console.WriteLine($"M|{(int)m.Magic}|{(int)m.Class}|{m.Name}|{m.School}|{m.Mode}|{m.NeedLevel1}/{m.NeedLevel2}/{m.NeedLevel3}|{m.BaseCost}|{m.Icon}|{desc}");
                }
                return;
            }

            // ---------- 0.76 技能描述/图标批量写入（TSV：magic \t icon \t description） ----------
            if (mode == "magicset")
            {
                string file = Environment.GetEnvironmentVariable("ZIRCON_MAGICFILE") ?? "";
                bool apply = Environment.GetEnvironmentVariable("ZIRCON_DBAPPLY") == "1";

                if (!File.Exists(file))
                {
                    Console.WriteLine("[MSET] 找不到文件 " + file);
                    return;
                }

                var magicInfosSet = session.GetCollection<MagicInfo>().Binding;
                int changed = 0;

                foreach (string raw in File.ReadAllLines(file, System.Text.Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("#")) continue;

                    string[] parts = raw.Split('\t');
                    if (parts.Length < 2) continue;

                    string key = parts[0].Trim();
                    int code;
                    int cls = -1;

                    if (key.Contains(":"))
                    {
                        string[] kp = key.Split(':');
                        if (!int.TryParse(kp[0], out code)) continue;
                        int.TryParse(kp[1], out cls);
                    }
                    else
                    {
                        if (!int.TryParse(key, out code)) continue;
                    }

                    MagicInfo m = magicInfosSet.FirstOrDefault(x => (int)x.Magic == code && (cls < 0 || (int)x.Class == cls));
                    if (m == null)
                    {
                        Console.WriteLine($"[MSET] 未找到 magic={code}");
                        continue;
                    }

                    int icon = -1;
                    if (parts[1].Trim().Length > 0)
                        int.TryParse(parts[1].Trim(), out icon);

                    // 两种行格式：
                    //   旧：magic[:class] \t icon \t desc
                    //   新：magic[:class] \t icon \t school \t desc   （school 只支持这几个字面值，空=保留）
                    string schoolText = null;
                    string desc;
                    if (parts.Length >= 4)
                    {
                        schoolText = parts[2].Trim();
                        desc = parts[3].Replace("\\n", "\n");
                    }
                    else
                    {
                        desc = parts.Length > 2 ? parts[2].Replace("\\n", "\n") : null;
                    }

                    MagicSchool? school = null;
                    if (!string.IsNullOrEmpty(schoolText))
                    {
                        if (Enum.TryParse(schoolText, true, out MagicSchool parsedSchool))
                            school = parsedSchool;
                        else
                        {
                            Console.WriteLine($"[MSET] magic={code} 未知 school={schoolText}，跳过该行");
                            continue;
                        }
                    }

                    Console.WriteLine($"[MSET] magic={code} {m.Name} icon={(icon < 0 ? "keep" : m.Icon + "->" + icon)} school={(school == null ? "keep" : m.School + "->" + school)} desc={(desc == null ? "keep" : "len=" + desc.Length)}");

                    if (!apply) continue;

                    if (icon >= 0) m.Icon = icon;
                    if (school.HasValue) m.School = school.Value;
                    if (desc != null) m.Description = desc;
                    changed++;
                }

                if (apply)
                {
                    session.Save(true);
                    Console.WriteLine($"[MSET] 已写入 {changed} 条");
                }
                else
                {
                    Console.WriteLine("[MSET] 试运行，设置 ZIRCON_DBAPPLY=1 才写入");
                }

                return;
            }

            // ---------- 0.7b 技能书盘点：技能 → 书 → 怪物掉落 / NPC 售卖 ----------
            if (mode == "books")
            {
                var magicInfos = session.GetCollection<MagicInfo>().Binding;
                var drops = session.GetCollection<DropInfo>().Binding;
                var npcs = session.GetCollection<NPCInfo>().Binding;
                var goods = session.GetCollection<NPCGood>().Binding;
                var rewards = session.GetCollection<QuestReward>().Binding;

                var books = itemInfos.Where(x => x.ItemType == ItemType.Book).ToList();
                Console.WriteLine($"[BOOKS] magics={magicInfos.Count} items={itemInfos.Count} books={books.Count} drops={drops.Count} npcs={npcs.Count} goods={goods.Count} rewards={rewards.Count}");

                foreach (var m in magicInfos.OrderBy(x => (int)x.Magic))
                {
                    int code = (int)m.Magic;
                    if (code == 0 || code >= 500) continue;

                    var mine = books.Where(x => x.Shape == m.Index).OrderBy(x => x.Index).ToList();
                    Console.WriteLine($"[SKILL] code={code} idx={m.Index} name={m.Name} class={m.Class} need1={m.NeedLevel1} need2={m.NeedLevel2} need3={m.NeedLevel3} bookCount={mine.Count}");

                    if (mine.Count == 0)
                    {
                        Console.WriteLine("    [NOBOOK]");
                        continue;
                    }

                    foreach (var b in mine)
                    {
                        var ds = drops.Where(x => x.Item == b).OrderBy(x => x.Chance).ToList();
                        int shopN = goods.Count(x => x.Item == b);
                        int questN = rewards.Count(x => x.Item == b);
                        Console.WriteLine($"    [BOOK] idx={b.Index} name={b.ItemName} dur={b.Durability} price={b.Price} img={b.Image} reqClass={b.RequiredClass} dropCount={ds.Count} shop={shopN} quest={questN}");

                        foreach (var d in ds)
                            Console.WriteLine($"        [DROP] monster={d.Monster?.MonsterName ?? "?"} lv={d.Monster?.Level ?? 0} chance={d.Chance} amount={d.Amount} dropset={d.DropSet} partOnly={d.PartOnly}");
                    }
                }
                return;
            }

            // ---------- 0.84 小伙伴食物/药水全属性（含舒适增强药水） ----------
            if (mode == "foods")
            {
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.CompanionFood || (x.ItemName != null && x.ItemName.Contains("舒适"))).OrderBy(x => x.Index))
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var s in it.ItemStats) sb.Append($"{s.Stat}={s.Amount} ");
                    Console.WriteLine($"[FOOD] idx={it.Index} {it.ItemName} type={it.ItemType} effect={it.Effect} stack={it.StackSize} reqType={it.RequiredType} reqAmt={it.RequiredAmount} :: {sb}");
                }
                return;
            }

            // ---------- 0.82 伙伴皮包/背包类物品核对 ----------
            if (mode == "packs")
            {
                foreach (var it in itemInfos.Where(x => x.ItemName != null &&
                             (x.ItemName.Contains("皮包") || x.ItemName.Contains("背包") || x.ItemName.Contains("箱")))
                             .OrderBy(x => x.Index))
                {
                    Console.WriteLine($"[PACK] idx={it.Index} name={it.ItemName} type={it.ItemType} effect={it.Effect} cInv={it.Stats[Stat.CompanionInventory]} cWeight={it.Stats[Stat.CompanionBagWeight]} weight={it.Weight} price={it.Price} shape={it.Shape} image={it.Image}");
                }
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.CompanionBag).OrderBy(x => x.Index))
                {
                    Console.WriteLine($"[CBAG] idx={it.Index} name={it.ItemName} effect={it.Effect} cInv={it.Stats[Stat.CompanionInventory]} cWeight={it.Stats[Stat.CompanionBagWeight]} shape={it.Shape}");
                }
                return;
            }

            // ---------- 0.83 调整伙伴皮包容量：高档皮包至少 +36 格，满级 12+36=48 开满 ----------
            // 注意：ItemInfo.Stats 只是内存缓存，真实数据在 ItemStats 子表里，必须改 ItemInfoStat.Amount
            // 再调 StatsChanged()，否则 Save 时不会落盘。
            if (mode == "setpack")
            {
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.CompanionBag && x.ItemName != null).OrderBy(x => x.Index).ToList())
                {
                    bool high = it.ItemName.Contains("华丽") || it.ItemName.Contains("卓越") || it.ItemName.Contains("传奇");
                    int before = it.Stats[Stat.CompanionInventory];
                    int after = before;

                    if (high)
                    {
                        var entry = it.ItemStats.FirstOrDefault(s => s.Stat == Stat.CompanionInventory);
                        if (entry == null)
                        {
                            Console.WriteLine($"[SETPACK] idx={it.Index} {it.ItemName} 缺少 CompanionInventory 条目，跳过");
                            continue;
                        }

                        int want = Math.Max(entry.Amount, 36);
                        Console.WriteLine($"[SETPACK] idx={it.Index} {it.ItemName} ItemInfoStat.Amount {entry.Amount} -> {want}");
                        entry.Amount = want;
                        it.StatsChanged();
                        after = it.Stats[Stat.CompanionInventory];
                    }

                    Console.WriteLine($"[SETPACK] idx={it.Index} {it.ItemName} stats[{Stat.CompanionInventory}] {before} -> {after}");
                }
                session.Save(true);
                Console.WriteLine("[SETPACK] saved");
                return;
            }

            // ---------- 0.8 假人补给核对：护身符/毒/药水 ----------
            if (mode == "supplies")
            {
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.Amulet || x.ItemType == ItemType.Poison || x.ItemType == ItemType.Consumable))
                {
                    int hp = it.Stats[Stat.Health];
                    int mp = it.Stats[Stat.Mana];
                    Console.WriteLine($"    type={it.ItemType} index={it.Index} {it.ItemName} shape={it.Shape} stack={it.StackSize} price={it.Price} hp={hp} mp={mp} reqClass={it.RequiredClass}");
                }
                return;
            }

            // ---------- 0.85 翅膀物品核对：名字含 翼/翅 的物品及其客户端 Image 编号 ----------
            if (mode == "wings")
            {
                foreach (var it in itemInfos.Where(x => x.ItemName != null && (x.ItemName.Contains("翼") || x.ItemName.Contains("翅"))).OrderBy(x => x.Index))
                {
                    Console.WriteLine($"[WING] idx={it.Index} name={it.ItemName} Image={it.Image} Shape={it.Shape} type={it.ItemType} reqClass={it.RequiredClass}");
                }
                return;
            }

            // ---------- 0.5 重置账户密码（仅本地诊断用，生产勿跑） ----------
            if (mode == "resetpw")
            {
                string email = Environment.GetEnvironmentVariable("ZIRCON_PWEMAIL") ?? "24505752@qq.com";
                string pw = Environment.GetEnvironmentVariable("ZIRCON_PW") ?? "123456";
                var acc = accounts.FirstOrDefault(x => x.EMailAddress == email);
                if (acc == null)
                {
                    Console.WriteLine($"[RESET] account not found: {email}");
                }
                else
                {
                    acc.Password = MakeHash(pw);
                    acc.RealPassword = MakeHash(Functions.CalcMD5($"{acc.EMailAddress}-{pw}"));
                    session.Save(true);
                    Console.WriteLine($"[RESET] {email} password -> {pw} (double-write done)");
                }
                return;
            }

            // ---------- 0.6 校验登录密码（复用服务端真实 PasswordMatch，纯本地不启动服务器） ----------
            if (mode == "verifypw")
            {
                string email = Environment.GetEnvironmentVariable("ZIRCON_PWEMAIL") ?? "";
                string pwNew = Environment.GetEnvironmentVariable("ZIRCON_PWNEW") ?? "";
                string pwOld = Environment.GetEnvironmentVariable("ZIRCON_PWOLD") ?? "";
                var acc = accounts.FirstOrDefault(x => string.Equals(x.EMailAddress, email, StringComparison.OrdinalIgnoreCase));
                if (acc == null)
                {
                    Console.WriteLine($"[VERIFY] account not found: {email}");
                    return;
                }
                void Report(string label, string pw)
                {
                    if (string.IsNullOrEmpty(pw)) { Console.WriteLine($"[VERIFY] {label}: skipped(empty)"); return; }
                    bool plain = SEnvir.PasswordMatch(pw, acc.Password);
                    bool real = SEnvir.PasswordMatch(Functions.CalcMD5($"{acc.EMailAddress}-{pw}"), acc.RealPassword);
                    Console.WriteLine($"[VERIFY] {label} plainMatch={plain} realMatch={real} ok={plain || real}");
                }
                Report("NEW", pwNew);
                Report("OLD", pwOld);
                return;
            }

            // ---------- 0.9 地图连接点体检 / 重复连接清理 ----------
            if (mode == "movdiag" || mode == "movdedup")
            {
                var movements = session.GetCollection<MovementInfo>().Binding;
                Console.WriteLine($"[MOV] total={movements.Count}");

                foreach (var mv in movements)
                {
                    Console.WriteLine($"[MV] src={mv.SourceRegion?.ServerDescription ?? "<null>"} | dst={mv.DestinationRegion?.ServerDescription ?? "<null>"} | icon={mv.Icon} | need={mv.NeedItem?.ItemName ?? "-"} | effect={mv.Effect} | class={mv.RequiredClass}");
                }

                var groups = new Dictionary<string, List<MovementInfo>>();
                foreach (var mv in movements)
                {
                    string key = $"{mv.SourceRegion?.ServerDescription ?? "<null>"}|{mv.DestinationRegion?.ServerDescription ?? "<null>"}|{mv.Icon}|{mv.NeedItem?.ItemName ?? "-"}|{mv.Effect}|{mv.RequiredClass}";
                    if (!groups.ContainsKey(key)) groups[key] = new List<MovementInfo>();
                    groups[key].Add(mv);
                }

                Console.WriteLine($"[MOV] dupGroups={groups.Count(x => x.Value.Count > 1)}");
                foreach (var g in groups.Where(x => x.Value.Count > 1))
                {
                    Console.WriteLine($"[DUP] n={g.Value.Count} {{ {g.Key} }}");
                    foreach (var mv in g.Value)
                        Console.WriteLine($"      - src={mv.SourceRegion?.ServerDescription} dst={mv.DestinationRegion?.ServerDescription} need={mv.NeedItem?.ItemName}");
                }

                if (mode == "movdedup")
                {
                    bool apply = Environment.GetEnvironmentVariable("ZIRCON_DBAPPLY") == "1";
                    int removed = 0;
                    var whiteList = new[] { "泰山通行令", "红包" };
                    foreach (var g in groups.Where(x => x.Value.Count > 1 && whiteList.Contains(x.Value[0].NeedItem?.ItemName)))
                    {
                        for (int i = 1; i < g.Value.Count; i++)
                        {
                            Console.WriteLine($"[DEL] src={g.Value[i].SourceRegion?.ServerDescription} dst={g.Value[i].DestinationRegion?.ServerDescription} icon={g.Value[i].Icon}");
                            if (apply) { g.Value[i].Delete(); removed++; }
                        }
                    }
                    if (apply)
                    {
                        session.Save(true);
                        Console.WriteLine($"[DEL] applied removed={removed}");
                    }
                    else
                    {
                        Console.WriteLine("[DEL] dry-run only, set ZIRCON_DBAPPLY=1 to actually delete");
                    }
                }
                return;
            }
            // ---------- 0.95 超管/GM 账号接管（一次性） ----------
            if (mode == "takeover")
            {
                string newEmail = Environment.GetEnvironmentVariable("ZIRCON_TAKEOVER_EMAIL") ?? "24505752@qq.com";
                string newPw = Environment.GetEnvironmentVariable("ZIRCON_TAKEOVER_PW") ?? "Yangyuanting2016";
                bool apply = Environment.GetEnvironmentVariable("ZIRCON_DBAPPLY") == "1";

                var target = accounts.FirstOrDefault(x => string.Equals(x.EMailAddress, newEmail, StringComparison.OrdinalIgnoreCase));
                var legacy = accounts.FirstOrDefault(x => x.EMailAddress == "raphael@gm.gm");

                Console.WriteLine($"[TAKE] target={(target == null ? "<null>" : target.EMailAddress)} identify={(target == null ? "-" : target.Identify.ToString())}");
                Console.WriteLine($"[TAKE] legacy={(legacy == null ? "<null>" : legacy.EMailAddress)} identify={(legacy == null ? "-" : legacy.Identify.ToString())}");

                if (target == null)
                {
                    Console.WriteLine("[TAKE] 目标账号不存在，放弃");
                    return;
                }

                var moved = characters.Where(c => c.Account == legacy).ToList();
                foreach (var c in moved)
                    Console.WriteLine($"[TAKE] 迁移角色 {c.CharacterName} lvl={c.Level} deleted={c.Deleted} -> {newEmail}");

                Console.WriteLine($"[TAKE] 目标账号现有角色={characters.Count(c => c.Account == target)}，待迁入={moved.Count}");

                if (!apply)
                {
                    Console.WriteLine("[TAKE] 试运行，设置 ZIRCON_DBAPPLY=1 才写入");
                    return;
                }

                foreach (var c in moved)
                    c.Account = target;

                target.Identify = AccountIdentity.SuperAdmin;
                target.Password = SEnvir.CreateHash(newPw);
                target.RealPassword = SEnvir.CreateHash(Functions.CalcMD5($"{target.EMailAddress}-{newPw}"));

                if (legacy != null && legacy != target)
                    legacy.Identify = AccountIdentity.Normal;

                session.Save(true);
                Console.WriteLine("[TAKE] 已写入：目标账号设为超级管理员、口令已更新、GM 角色已迁入、旧超管降为普通账号");
                return;
            }
            // ---------- 0.96 悬空连接点与防挂机区域排查 ----------
            if (mode == "nullsrc")
            {
                var movements = session.GetCollection<MovementInfo>().Binding;
                var regions = session.GetCollection<MapRegion>().Binding;

                Console.WriteLine($"[NULLSRC] movements={movements.Count} regions={regions.Count}");

                int i = 0;
                foreach (var mv in movements.Where(x => x.SourceRegion == null))
                {
                    i++;
                    Console.WriteLine($"[NULLMV] #{i} icon={mv.Icon} need={mv.NeedItem?.ItemName ?? "-"} dest={mv.DestinationRegion?.ServerDescription ?? "<null>"} effect={mv.Effect}");
                }

                Console.WriteLine($"[NULLSRC] total null source = {i}");

                Console.WriteLine("[REGION] 名称含 防挂机 / 挂机 的区域：");
                foreach (var r in regions.Where(x => (x.Description ?? "").Contains("挂机")))
                    Console.WriteLine($"    region={r.ServerDescription} size={r.Size} points={(r.PointList?.Count ?? 0)} bitLen={(r.BitRegion?.Length ?? 0)}");

                Console.WriteLine("[REGION] 地图含 奔马岛 的区域：");
                foreach (var r in regions.Where(x => (x.ServerDescription ?? "").Contains("奔马")))
                    Console.WriteLine($"    region={r.ServerDescription} size={r.Size} points={(r.PointList?.Count ?? 0)}");

                // 每条 destination 指向 奔马岛 的 movement 全貌
                Console.WriteLine("[REGION] 指向奔马岛出口的连接点：");
                foreach (var mv in movements.Where(x => (x.DestinationRegion?.ServerDescription ?? "").Contains("奔马")))
                    Console.WriteLine($"    src={(mv.SourceRegion == null ? "<NULL>" : mv.SourceRegion.ServerDescription)} icon={mv.Icon} need={mv.NeedItem?.ItemName ?? "-"}");
                return;
            }
            // ---------- 1. 套装 130 ----------
            var set = sets.FirstOrDefault(x => x.Index == 130);
            if (set != null)
            {
                Console.WriteLine($"[SET] 130 {set.SetName} 成员件数={set.Items.Count}");
                foreach (var it in set.Items)
                    Console.WriteLine($"    item {it.Index} {it.ItemName} type={it.ItemType} dur={it.Durability} set={(it.Set == null ? "null" : it.Set.Index.ToString())}");
                Console.WriteLine($"[SET] 属性 {set.SetStats.Count} 条");
                foreach (var s in set.SetStats)
                    Console.WriteLine($"    stat {s.Stat} amount={s.Amount} class={s.Class}({(int)s.Class}) level={s.Level}");
            }

            // ---------- 1.5 其它相关套装 ----------
            foreach (int si in new[] { 53, 49, 46, 47 })
            {
                var s = sets.FirstOrDefault(x => x.Index == si);
                if (s == null) continue;
                Console.WriteLine($"[SET] {si} {s.SetName} 成员={s.Items.Count} 属性={s.SetStats.Count}");
                foreach (var it in s.Items)
                    Console.WriteLine($"    member {it.Index} {it.ItemName}");
                foreach (var ss in s.SetStats)
                    Console.WriteLine($"    stat {ss.Stat} amount={ss.Amount} class={ss.Class}({(int)ss.Class}) level={ss.Level}");
            }

            // ---------- 2. 碧幽相关物品 ----------
            Console.WriteLine("[ITEM] 名字含 碧幽 的物品：");
            foreach (var it in itemInfos.Where(x => x.ItemName != null && x.ItemName.Contains("碧幽")))
            {
                Console.WriteLine($"    item {it.Index} {it.ItemName} type={it.ItemType} slot?={it.ItemType} dur={it.Durability} reqClass={it.RequiredClass} set={(it.Set == null ? "null" : it.Set.Index.ToString())}");
                foreach (var s in it.ItemStats)
                    Console.WriteLine($"        stat {s.Stat} amount={s.Amount}");
            }

            // ---------- 3. 指定角色装备与套装结算模拟 ----------
            string[] names = { "GM001", "GM002", "GM003", "你把腿子", "逼格GM" };
            foreach (var ch in characters.Where(c => names.Contains(c.CharacterName)))
            {
                Console.WriteLine($"[CHAR] {ch.CharacterName} idx={ch.Index} class={ch.Class} lvl={ch.Level}");
                var equip = ch.Items.Where(i => i.Slot >= Globals.EquipmentOffSet).ToList();
                foreach (var i in equip)
                {
                    var slotName = ((EquipmentSlot)(i.Slot - Globals.EquipmentOffSet)).ToString();
                    Console.WriteLine($"    {slotName,-12} {i.Info.ItemName} info={i.Info.Index} dur={i.CurrentDurability}/{i.MaxDurability}(def {i.Info.Durability}) set={(i.Info.Set == null ? "-" : i.Info.Set.Index + " " + i.Info.Set.SetName)}");
                    foreach (var a in i.AddedStats)
                        Console.WriteLine($"        +stat {a.Stat} {a.Amount}");
                }
                // 套装模拟
                foreach (var st in sets)
                {
                    if (st.Items.Count == 0) continue;
                    var worn = equip.Where(i => i.Info.Set == st).ToList();
                    if (worn.Count == 0) continue;
                    // 去重（同 ItemInfo 只算一件）
                    int distinct = worn.Select(i => i.Info.Index).Distinct().Count();
                    bool countOk = distinct == st.Items.Count;
                    int applied = 0, byClass = 0, byLevel = 0, byDur = 0;
                    if (countOk)
                    {
                        foreach (var ss in st.SetStats)
                        {
                            if (ch.Level < ss.Level) { byLevel++; continue; }
                            int bit = 1 << ((int)ch.Class - 1);
                            if (((int)ss.Class & bit) != bit) { byClass++; continue; }
                            applied++;
                        }
                    }
                    var skippedDur = worn.Where(i => i.CurrentDurability == 0 && i.Info.Durability > 0).ToList();
                    byDur = skippedDur.Count;
                    Console.WriteLine($"    [套装] {st.Index} {st.SetName}: 穿={worn.Count} 唯一={distinct} 需={st.Items.Count} 件数OK={countOk} 生效={applied} 职业挡={byClass} 等级挡={byLevel} 耐久作废件={byDur}");
                }
                var invBad = ch.Items.Where(i => i.Slot >= 0 && i.Slot < Globals.InventorySize && i.Info.Durability > 0 && (i.CurrentDurability <= 0 || i.MaxDurability <= 0)).ToList();
                foreach (var i in invBad)
                    Console.WriteLine($"    [背包坏耐久] slot={i.Slot} {i.Info.ItemName} info={i.Info.Index} dur={i.CurrentDurability}/{i.MaxDurability}(def {i.Info.Durability})");
            }

            // ---------- 4. 全库坏耐久扫描 ----------
            var bad = new List<string>();
            foreach (var ch in characters)
            {
                foreach (var i in ch.Items)
                {
                    if (i.Info == null) continue;
                    if (i.Info.Durability <= 0) continue;
                    if (i.CurrentDurability <= 0 || i.MaxDurability <= 0 || i.CurrentDurability > i.MaxDurability)
                        bad.Add($"{ch.CharacterName}|{ch.Index}|slot={i.Slot}|{i.Info.ItemName}|info={i.Info.Index}|dur={i.CurrentDurability}/{i.MaxDurability}|def={i.Info.Durability}");
                }
            }
            Console.WriteLine($"[BAD] 坏耐久共 {bad.Count} 件");
            foreach (var b in bad) Console.WriteLine("    " + b);

            // ---------- 0.97 装备外观体检：身上衣服/头盔的 Shape 分组客户端有没有库 ----------
            if (mode == "look")
            {
                Console.WriteLine("[LOOK] 全库衣服 Shape 分组分布：");
                var groups = new Dictionary<int, int>();
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.Armour))
                {
                    int g = it.Shape / 11;
                    groups.TryGetValue(g, out int n);
                    groups[g] = n + 1;
                }
                foreach (var kv in groups.OrderBy(x => x.Key))
                    Console.WriteLine($"    armour group={kv.Key} count={kv.Value} {(AppearanceOk(MirClass.Assassin, EquipmentSlot.Armour, 0, kv.Key) ? "" : "<- 刺客无此库")}");

                Console.WriteLine("[LOOK] 无外观库的衣服明细：");
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.Armour && (x.Shape / 11 == 5 || x.Shape / 11 == 4)).OrderBy(x => x.Shape))
                    Console.WriteLine($"    idx={it.Index} {it.ItemName} shape={it.Shape} group={it.Shape / 11} lvl={it.RequiredAmount} cls={it.RequiredClass}");

                Console.WriteLine("[LOOK] 全库头盔 Shape 分组分布：");
                var hgroups = new Dictionary<int, int>();
                foreach (var it in itemInfos.Where(x => x.ItemType == ItemType.Helmet))
                {
                    int g = it.Shape / 10;
                    hgroups.TryGetValue(g, out int n);
                    hgroups[g] = n + 1;
                }
                foreach (var kv in hgroups.OrderBy(x => x.Key))
                    Console.WriteLine($"    helmet group={kv.Key} count={kv.Value} {(AppearanceOk(MirClass.Assassin, EquipmentSlot.Helmet, 0, kv.Key) ? "" : "<- 刺客无此库")}");

                int badGear = 0;
                foreach (var c in characters.Where(x => !x.Deleted))
                {
                    foreach (var item in c.Items)
                    {
                        if (item.Info == null) continue;
                        if (item.Slot < Globals.EquipmentOffSet) continue;
                        var slot = (EquipmentSlot)(item.Slot - Globals.EquipmentOffSet);
                        if (slot != EquipmentSlot.Armour && slot != EquipmentSlot.Helmet) continue;
                        if (AppearanceOk(c.Class, slot, item.Info.Shape, -1)) continue;
                        badGear++;
                        int g = slot == EquipmentSlot.Armour ? item.Info.Shape / 11 : item.Info.Shape / 10;
                        Console.WriteLine($"[NAKED] {c.CharacterName} {c.Class}/{c.Gender} lvl={c.Level} {slot} {item.Info.ItemName} shape={item.Info.Shape} group={g}");
                    }
                }
                Console.WriteLine($"[NAKED] 共 {badGear} 件穿上去看不到外观");
                return;
            }


            // ---------- 3.0.0.86：18 本新书掉落开关与出书怪属性诊断 ----------
            if (mode == "bookflag" || mode == "bookflagfix")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var spawns = session.GetCollection<RespawnInfo>().Binding;
                var booksIdx = new[] { 22, 55, 56, 57, 58, 59, 588, 83, 84, 85, 86, 87, 590, 109, 110, 111, 114, 122 };

                int blockedAll = itemInfos.Count(x => x.BlockMonsterDrop);
                Console.WriteLine($"[FLAG] BlockMonsterDrop=true 的物品种数={blockedAll}");
                foreach (var it in itemInfos.Where(x => x.BlockMonsterDrop).OrderBy(x => x.Index))
                    Console.WriteLine($"    [BLOCKED] idx={it.Index} {it.ItemName} type={it.ItemType} rarity={it.Rarity}");

                foreach (int idx in booksIdx)
                {
                    var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                    if (b == null) { Console.WriteLine($"[FLAG][MISS] idx={idx}"); continue; }
                    Console.WriteLine($"[FLAG] idx={b.Index} {b.ItemName} rarity={(int)b.Rarity} blockDrop={b.BlockMonsterDrop} stack={b.StackSize} partCount={b.PartCount} price={b.Price}");
                }

                foreach (var mn in new[] { "魔石守护神", "金牛大将军", "火影", "毁灭之爪", "黎明女王", "灵牛鬼将军", "黄铜武士", "变异迅猛蜥", "变异刺骨蜥" })
                {
                    var hit = monsters.Where(x => x.MonsterName == mn).ToList();
                    if (hit.Count == 0) { Console.WriteLine($"[MOB][MISS] {mn}"); continue; }
                    foreach (var m in hit)
                    {
                        int sp = spawns.Count(x => x.Monster == m);
                        Console.WriteLine($"[MOB] {m.MonsterName} idx={m.Index} lv={m.Level} isBoss={m.IsBoss} drops={m.Drops.Count} spawns={sp}");
                    }
                }

                if (mode == "bookflagfix")
                {
                    int fixedN = 0;
                    foreach (int idx in booksIdx)
                    {
                        var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                        if (b == null || !b.BlockMonsterDrop) continue;
                        b.BlockMonsterDrop = false;
                        fixedN++;
                        Console.WriteLine($"[FLAGFIX] {b.ItemName}(idx{b.Index}) BlockMonsterDrop 1->0");
                    }
                    Console.WriteLine($"[FLAGFIX] 解禁 {fixedN} 本");

                    // 书名怪爆率校准：按「该怪被谁打、有多少本书挂在它身上、玩家整体掉落倍率」折算
                    var chancePlan = new Dictionary<string, int>
                    {
                        { "魔石守护神", 1500 },
                        { "变异迅猛蜥", 6000 },
                        { "变异刺骨蜥", 6000 },
                        { "金牛大将军", 120 },
                        { "灵牛鬼将军", 2000 },
                        { "黄铜武士", 8000 },
                        { "火影", 60 },
                        { "毁灭之爪", 2000 },
                        { "黎明女王", 60 }
                    };
                    int rateN = 0;
                    foreach (int idx in booksIdx)
                    {
                        var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                        if (b == null) continue;
                        foreach (DropInfo d in b.Drops)
                        {
                            if (d.Monster == null) continue;
                            int target;
                            if (!chancePlan.TryGetValue(d.Monster.MonsterName, out target)) continue;
                            if (d.Chance == target) continue;
                            Console.WriteLine($"[RATEFIX] {b.ItemName}(idx{b.Index}) @{d.Monster.MonsterName} 1/{d.Chance} -> 1/{target}");
                            d.Chance = target;
                            rateN++;
                        }
                    }
                    Console.WriteLine($"[RATEFIX] 调整 {rateN} 条");
                    session.Save(true);
                    Console.WriteLine("[SAVE] 已写库");
                }
                return;
            }

            // ---------- 3.0.0.87：解禁 4 本老书（21 旋风斩 / 23 屠龙斩 / 54 混元掌 / 100 血盟） ----------
            if (mode == "unblockold" || mode == "unblockold_show")
            {
                var oldIdx = new[] { 21, 23, 54, 100 };
                var monsters = session.GetCollection<MonsterInfo>().Binding;

                foreach (int idx in oldIdx)
                {
                    var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                    if (b == null) { Console.WriteLine($"[OLD][MISS] idx={idx}"); continue; }
                    Console.WriteLine($"[OLD] idx={b.Index} {b.ItemName} rarity={(int)b.Rarity} blockDrop={b.BlockMonsterDrop} drops={b.Drops.Count}");
                    foreach (DropInfo d in b.Drops)
                        Console.WriteLine($"      @{(d.Monster == null ? "<null>" : d.Monster.MonsterName)}(idx{d.Monster?.Index} lv{d.Monster?.Level} boss={d.Monster?.IsBoss}) chance=1/{d.Chance} amount={d.Amount} dropSet={d.DropSet} partOnly={d.PartOnly} easter={d.EasterEvent}");
                }

                if (mode == "unblockold")
                {
                    int n = 0;
                    foreach (int idx in oldIdx)
                    {
                        var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                        if (b == null || !b.BlockMonsterDrop) continue;
                        b.BlockMonsterDrop = false;
                        n++;
                        Console.WriteLine($"[OLDFIX] {b.ItemName}(idx{b.Index}) BlockMonsterDrop 1->0");
                    }
                    Console.WriteLine($"[OLDFIX] 解禁 {n} 本");

                    // 23 屠龙斩 / 54 混元掌 存在 1/20000~1/1120000 的「名义爆率」，解禁后等于不掉，统一收到 1/2000
                    int rateN = 0;
                    foreach (int idx in new[] { 23, 54 })
                    {
                        var b = itemInfos.FirstOrDefault(x => x.Index == idx);
                        if (b == null) continue;
                        foreach (DropInfo d in b.Drops)
                        {
                            if (d.Chance <= 10000) continue;
                            Console.WriteLine($"[OLDRATE] {b.ItemName}(idx{b.Index}) @{d.Monster?.MonsterName}(lv{d.Monster?.Level}) 1/{d.Chance} -> 1/2000");
                            d.Chance = 2000;
                            rateN++;
                        }
                    }
                    Console.WriteLine($"[OLDRATE] 校准 {rateN} 条");

                    // 100 血盟 原本零来源（drops=0），解禁也不会掉，补 3 个 250 级 BOSS 爆点
                    var blood = itemInfos.FirstOrDefault(x => x.Index == 100);
                    if (blood != null && blood.Drops.Count == 0)
                    {
                        var dropCol = session.GetCollection<DropInfo>();
                        var plan = new[]
                        {
                            new { Name = "金牛大将军", Chance = 120 },
                            new { Name = "火影", Chance = 60 },
                            new { Name = "黎明女王", Chance = 60 }
                        };
                        foreach (var p in plan)
                        {
                            var mob = monsters.FirstOrDefault(m => m.MonsterName == p.Name);
                            if (mob == null) { Console.WriteLine($"[OLDDROP][MISS] {p.Name}"); continue; }
                            var nd = dropCol.CreateNewObject();
                            nd.Monster = mob;
                            nd.Item = blood;
                            nd.Chance = p.Chance;
                            nd.Amount = 1;
                            nd.DropSet = 0;
                            nd.PartOnly = false;
                            nd.EasterEvent = false;
                            mob.Drops.Add(nd);
                            blood.Drops.Add(nd);
                            Console.WriteLine($"[OLDDROP] {blood.ItemName} -> @{mob.MonsterName}(idx{mob.Index} lv{mob.Level}) 1/{p.Chance}");
                        }
                    }

                    Console.WriteLine($"[OLDFIX] 全库剩余 Blocked={itemInfos.Count(x => x.BlockMonsterDrop)}");
                    session.Save(true);
                    Console.WriteLine("[SAVE] 已写库");
                }
                return;
            }

            // ---------- 新增技能书标记为「高级物品」(Rarity=Superior)，便于分辨 ----------
            if (mode == "markbooks")
            {
                var idxs = new[] { 22, 55, 56, 57, 58, 59, 588, 83, 84, 85, 86, 87, 590, 109, 110, 111, 114, 122 };
                int changed = 0;
                foreach (int id in idxs)
                {
                    var b = itemInfos.FirstOrDefault(x => x.Index == id);
                    if (b == null) { Console.WriteLine($"[MARK][MISS] idx={id}"); continue; }
                    // 590 强化回生术原本就是 Elite(稀世物品, 紫)，比高级更高，保持不动
                    Rarity target = (id == 590) ? Rarity.Elite : Rarity.Superior;
                    Console.WriteLine($"[MARK] idx={b.Index} {b.ItemName} type={b.ItemType} rarity={(int)b.Rarity} -> {(int)target}");
                    if (b.Rarity != target) { b.Rarity = target; changed++; }
                }
                session.Save(true);
                Console.WriteLine($"[MARK] 本次改动 {changed} 本");

                var s2 = new Session(SessionMode.Both, root, backup);
                var chk = s2.GetCollection<ItemInfo>().Binding.Where(x => idxs.Contains(x.Index)).OrderBy(x => x.Index).ToList();
                int ok = chk.Count(x => x.Rarity == Rarity.Superior);
                Console.WriteLine($"[MARK] 复核：{chk.Count} 本中 {ok} 本已是高级物品");
                foreach (var b in chk) Console.WriteLine($"    [MARKCHK] idx={b.Index} {b.ItemName} rarity={(int)b.Rarity}");
                return;
            }

            // ---------- 清理零来源技能书：无掉落/无商店/无任务/玩家持有 0 才删 ----------
            if (mode == "delzerobooks")
            {
                bool apply = Environment.GetEnvironmentVariable("ZIRCON_APPLY") == "1";
                var drops = session.GetCollection<DropInfo>().Binding;
                var goods = session.GetCollection<NPCGood>().Binding;
                var rewards = session.GetCollection<QuestReward>().Binding;
                var books = itemInfos.Where(x => x.ItemType == ItemType.Book).OrderBy(x => x.Index).ToList();

                int del = 0, keepHeld = 0;
                foreach (var b in books)
                {
                    if (drops.Count(x => x.Item == b) + goods.Count(x => x.Item == b) + rewards.Count(x => x.Item == b) > 0) continue;
                    int held = characters.Sum(c => c.Items.Count(i => i.Info == b));
                    if (held > 0) { keepHeld++; Console.WriteLine($"[DELBOOK][KEEP] idx={b.Index} {b.ItemName} 玩家持有={held}"); continue; }
                    del++;
                    if (apply) b.Delete();
                    Console.WriteLine($"[DELBOOK]{(apply ? "" : "[DRY]")} idx={b.Index} {b.ItemName} dur={b.Durability} shape={b.Shape}");
                }
                Console.WriteLine($"[DELBOOK] 待删={del} 因持有保留={keepHeld} apply={apply}");

                if (apply)
                {
                    session.Save(true);
                    var s2 = new Session(SessionMode.Both, root, backup);
                    var after = s2.GetCollection<ItemInfo>().Binding.Count(x => x.ItemType == ItemType.Book);
                    Console.WriteLine($"[DELBOOK] 复核：书总数 {books.Count} -> {after}");
                }
                return;
            }

            // ---------- 技能书数据修正（职业位/需求等级） + 同名重复书合并 ----------
            if (mode == "bookdata_show" || mode == "bookdata" || mode == "dedupbooks_show" || mode == "dedupbooks")
            {
                bool applyData = mode == "bookdata" && Environment.GetEnvironmentVariable("ZIRCON_APPLY") == "1";
                bool applyDedup = mode == "dedupbooks" && Environment.GetEnvironmentVariable("ZIRCON_APPLY") == "1";

                // shape -> (职业位, 需求等级)；职业位按位组合：1战 2法 4道 8刺
                var classPlan = new (int shape, int cls, int lvl)[]
                {
                    (150, 2, 70), // 护身法盾 法师
                    (151, 4, 70), // 道力魔盾 道士
                    (153, 4, 60), // 黑暗囚笼 道士
                    (154, 8, 70), // 激励 刺客
                    (155, 8, 60), // 业火 刺客
                    (156, 2, 60), // 流星火雨 法师
                    (157, 4, 70), // 群体锁魂术 道士
                    (158, 8, 60), // 旋龙幻杀 刺客
                    (159, 4, 60), // 大圣召唤术 道士
                    (162, 4, 70), // 苍龙护体 道士
                };
                int dataChanged = 0;
                foreach (var p in classPlan)
                {
                    foreach (var b in itemInfos.Where(x => x.ItemType == ItemType.Book && x.Shape == p.shape).ToList())
                    {
                        bool need = (int)b.RequiredClass != p.cls || b.RequiredAmount != p.lvl;
                        Console.WriteLine($"[BOOKDATA]{(applyData ? "" : "[DRY]")} idx={b.Index} {b.ItemName} shape={b.Shape} class={(int)b.RequiredClass}->{p.cls} amount={b.RequiredAmount}->{p.lvl}");
                        if (applyData && need)
                        {
                            b.RequiredClass = (RequiredClass)p.cls;
                            b.RequiredAmount = p.lvl;
                            b.RequiredType = RequiredType.Level;
                            dataChanged++;
                        }
                    }
                }

                // 同名重复书合并：保留 keep，删除 del，并把掉落/商店/任务/玩家持有全部改指 keep
                var dupPlan = new (int keep, int del)[]
                {
                    (1265, 1854), (1274, 1855), (1333, 1857), (1266, 1858), (1319, 1859),
                    (1277, 1860), (1316, 1862), (1264, 1863), (1848, 1861),
                };
                var drops = session.GetCollection<DropInfo>().Binding;
                var goods = session.GetCollection<NPCGood>().Binding;
                var rewards = session.GetCollection<QuestReward>().Binding;
                int merged = 0, dropFix = 0, heldFix = 0, skipDup = 0;
                foreach (var p in dupPlan)
                {
                    var keep = itemInfos.FirstOrDefault(x => x.Index == p.keep);
                    var del = itemInfos.FirstOrDefault(x => x.Index == p.del);
                    if (keep == null || del == null || keep.ItemName != del.ItemName) { skipDup++; Console.WriteLine($"[DEDUP][SKIP] keep={p.keep} del={p.del} 条目缺失或名称不一致"); continue; }

                    int dn = drops.Count(x => x.Item == del);
                    int gn = goods.Count(x => x.Item == del);
                    int qn = rewards.Count(x => x.Item == del);
                    int held = characters.Sum(c => c.Items.Count(i => i.Info == del));
                    Console.WriteLine($"[DEDUP]{(applyDedup ? "" : "[DRY]")} 删除 idx={del.Index} {del.ItemName}，保留 idx={keep.Index}；掉落{ dn} 商店{gn} 任务{qn} 玩家持有{held}");

                    if (!applyDedup) continue;
                    foreach (var d in drops.Where(x => x.Item == del).ToList()) { d.Item = keep; dropFix++; }
                    foreach (var g in goods.Where(x => x.Item == del).ToList()) g.Item = keep;
                    foreach (var r in rewards.Where(x => x.Item == del).ToList()) r.Item = keep;
                    foreach (var c in characters)
                        foreach (var it in c.Items.Where(x => x.Info == del).ToList()) { it.Info = keep; heldFix++; }
                    del.Delete();
                    merged++;
                }

                if (applyData || applyDedup)
                {
                    session.Save(true);
                    Console.WriteLine($"[BOOKDATA] 保存完成：数据改动 {dataChanged}，合并 {merged}，掉落改指 {dropFix}，玩家持有改指 {heldFix}，跳过 {skipDup}");
                    var s2 = new Session(SessionMode.Both, root, backup);
                    foreach (var p in dupPlan)
                    {
                        var keep = s2.GetCollection<ItemInfo>().Binding.FirstOrDefault(x => x.Index == p.keep);
                        var del = s2.GetCollection<ItemInfo>().Binding.FirstOrDefault(x => x.Index == p.del);
                        Console.WriteLine($"    [CHK] keep={p.keep} {keep?.ItemName ?? "?"} class={(keep == null ? -1 : (int)keep.RequiredClass)} lvl={keep?.RequiredAmount} | del={p.del} {(del == null ? "已删除" : "仍存在!")}");
                    }
                }
                return;
            }

            // ---------- 零来源技能书审计：Shape 是否指向有效技能、玩家持有数、各途径引用数 ----------
            if (mode == "bookrefs")
            {
                var magicInfos = session.GetCollection<MagicInfo>().Binding;
                var drops = session.GetCollection<DropInfo>().Binding;
                var goods = session.GetCollection<NPCGood>().Binding;
                var rewards = session.GetCollection<QuestReward>().Binding;
                var books = itemInfos.Where(x => x.ItemType == ItemType.Book).OrderBy(x => x.Index).ToList();

                int zero = 0, orphan = 0, heldTotal = 0;
                foreach (var b in books)
                {
                    int dn = drops.Count(x => x.Item == b);
                    int sn = goods.Count(x => x.Item == b);
                    int qn = rewards.Count(x => x.Item == b);
                    if (dn + sn + qn > 0) continue;
                    zero++;
                    var mg = magicInfos.FirstOrDefault(x => x.Index == b.Shape);
                    int held = characters.Sum(c => c.Items.Count(i => i.Info == b));
                    heldTotal += held;
                    if (mg == null) orphan++;
                    Console.WriteLine($"[ZERO] idx={b.Index} name={b.ItemName} dur={b.Durability} price={b.Price} shape={b.Shape} magic={(mg == null ? "NULL" : mg.Name)} code={(mg == null ? 0 : (int)mg.Magic)} reqClass={b.RequiredClass} held={held}");
                }
                Console.WriteLine($"[ZERO] 零来源书={zero} 孤立书(无技能)={orphan} 玩家持有合计={heldTotal} 总书={books.Count}");
                return;
            }

            // ---------- 3.0.0.99 盘点零掉落怪：找出 Drops 为空（或全是空引用）的怪 ----------
            if (mode == "nodrop" || mode == "nodrop_show")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropsAll = session.GetCollection<DropInfo>().Binding;

                var zero = monsters
                    .Where(m => m.Drops == null || !m.Drops.Any(d => d.Item != null))
                    .OrderBy(m => m.Level).ThenBy(m => m.Index)
                    .ToList();

                Console.WriteLine($"[NODROP] monsters={monsters.Count} zeroDrop={zero.Count} dropsTotal={dropsAll.Count}");
                foreach (var m in zero)
                {
                    int rs = m.Respawns == null ? 0 : m.Respawns.Count;
                    int qs = m.QuestDetails == null ? 0 : m.QuestDetails.Count;
                    int ev = m.Events == null ? 0 : m.Events.Count;
                    int dn = m.Drops == null ? -1 : m.Drops.Count;
                    Console.WriteLine($"[NODROP] idx={m.Index} lv={m.Level} boss={(m.IsBoss ? 1 : 0)} ai={m.AI} exp={m.Experience} flag={m.Flag} respawn={rs} quest={qs} event={ev} tame={(m.CanTame ? 1 : 0)} drops={dn} name={m.MonsterName}");
                }
                foreach (var g in zero.GroupBy(x => x.AI).OrderBy(g => g.Key))
                    Console.WriteLine($"[NODROP-AI] ai={g.Key} n={g.Count()} levels={g.Min(x => x.Level)}~{g.Max(x => x.Level)}");
                return;
            }

            // ---------- 3.0.0.99 零掉落怪详情 + 同段怪掉落模板 ----------
            if (mode == "nodrop2")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropsAll = session.GetCollection<DropInfo>().Binding;

                Console.WriteLine("[ND2] ==== 零掉落怪刷新点 ====");
                foreach (var idx in new[] { 314, 331, 308, 1, 68, 350, 123, 144 })
                {
                    var m = monsters.FirstOrDefault(x => x.Index == idx);
                    if (m == null) continue;
                    Console.WriteLine($"[ND2-M] idx={m.Index} name={m.MonsterName} lv={m.Level} boss={(m.IsBoss ? 1 : 0)} ai={m.AI} exp={m.Experience} hp={(m.Stats == null ? 0 : m.Stats[Stat.Health])} dc={(m.Stats == null ? 0 : m.Stats[Stat.MaxDC])} ac={(m.Stats == null ? 0 : m.Stats[Stat.MaxAC])}");
                    if (m.Respawns == null || m.Respawns.Count == 0) Console.WriteLine("[ND2-M]   respawn: none");
                    else foreach (var r in m.Respawns)
                        Console.WriteLine($"[ND2-M]   respawn map={(r.Region?.Map?.Description ?? "?")}({r.Region?.Map?.FileName}) region={r.Region?.ServerDescription} count={r.Count} delay={r.Delay} dropset={r.DropSet} easter={r.EasterEventChance} event={r.EventSpawn}");
                }

                Console.WriteLine("[ND2] ==== 88~102 级普通怪掉落样本 ====");
                foreach (var m in monsters.Where(x => !x.IsBoss && x.Level >= 88 && x.Level <= 102 && x.Drops != null && x.Drops.Count > 0).OrderBy(x => x.Level).ThenBy(x => x.Index).Take(14))
                {
                    var parts = m.Drops.Where(d => d.Item != null).OrderBy(d => d.Chance).Take(9)
                        .Select(d => $"{d.Item.ItemName}(1/{(d.Chance <= 0 ? 1 : d.Chance)}{(d.Amount > 1 ? $"x{d.Amount}" : "")}{(d.EasterEvent ? ",E" : "")})");
                    Console.WriteLine($"[ND2-S] idx={m.Index} lv={m.Level} n={m.Drops.Count} {m.MonsterName}: {string.Join(" ", parts)}");
                }

                Console.WriteLine("[ND2] ==== 掉落条数分布（按等级段）====");
                var bands = new (int lo, int hi)[] { (0, 30), (31, 50), (51, 70), (71, 90), (91, 110), (111, 150), (151, 250), (251, 9999) };
                foreach (var b in bands)
                {
                    var g = monsters.Where(x => x.Level >= b.lo && x.Level <= b.hi && !x.IsBoss && x.Drops != null && x.Drops.Any(d => d.Item != null)).ToList();
                    if (g.Count == 0) { Console.WriteLine($"[ND2-B] lv{b.lo}-{b.hi} n=0"); continue; }
                    var cnts = g.Select(x => x.Drops.Count(d => d.Item != null)).OrderBy(x => x).ToList();
                    var chs = g.SelectMany(x => x.Drops.Where(d => d.Item != null).Select(d => d.Chance)).OrderBy(x => x).ToList();
                    Console.WriteLine($"[ND2-B] lv{b.lo}-{b.hi} 怪={g.Count} 条数 中位={cnts[cnts.Count / 2]} 均值={cnts.Average():F1} min={cnts[0]} max={cnts[cnts.Count - 1]} | Chance 中位={chs[chs.Count / 2]} p25={chs[chs.Count / 4]} p75={chs[chs.Count * 3 / 4]}");
                }

                Console.WriteLine("[ND2] ==== 常用消耗品/材料候选 ====");
                foreach (var kw in new[] { "金创药", "魔法药", "回城", "随机", "金币" })
                {
                    var hits = itemInfos.Where(x => x.ItemName != null && x.ItemName.Contains(kw)).OrderBy(x => x.Index).Take(8)
                        .Select(x => $"{x.Index}:{x.ItemName}");
                    Console.WriteLine($"[ND2-I] {kw} -> {string.Join(" | ", hits)}");
                }
                return;
            }

            // ---------- 3.0.0.99 属性异常盘：Stats 全零（1 血怪）与同段血量经验基线 ----------
            if (mode == "nodrop3")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                int Hp(MonsterInfo m) => m.Stats == null ? 0 : m.Stats[Stat.Health];

                var dead = monsters.Where(m => Hp(m) <= 1).OrderBy(m => m.Level).ThenBy(m => m.Index).ToList();
                Console.WriteLine($"[ND3] total={monsters.Count} hp<=1 的怪={dead.Count}");
                foreach (var g in dead.GroupBy(x => x.Level).OrderBy(g => g.Key))
                    Console.WriteLine($"[ND3-D] lv={g.Key} n={g.Count()} names={string.Join(",", g.Select(x => x.MonsterName + "(" + x.Index + ")"))}");

                Console.WriteLine("[ND3] ==== lv85~100 怪属性/经验基线 ====");
                foreach (var m in monsters.Where(x => x.Level >= 85 && x.Level <= 100 && !x.IsBoss).OrderBy(x => x.Level).Take(40))
                    Console.WriteLine($"[ND3-B] idx={m.Index} {m.MonsterName} lv={m.Level} hp={Hp(m)} dc={(m.Stats == null ? 0 : m.Stats[Stat.MaxDC])} ac={(m.Stats == null ? 0 : m.Stats[Stat.MaxAC])} exp={m.Experience} ai={m.AI}");

                Console.WriteLine("[ND3] ==== 314/331/308 全属性 ====");
                foreach (var idx in new[] { 314, 331, 308 })
                {
                    var m = monsters.FirstOrDefault(x => x.Index == idx);
                    if (m == null) continue;
                    var kv = m.Stats == null ? "" : string.Join(",", m.Stats.Values.Where(p => p.Value != 0).Select(p => $"{p.Key}={p.Value}"));
                    Console.WriteLine($"[ND3-S] idx={m.Index} {m.MonsterName} lv={m.Level} ai={m.AI} exp={m.Experience} body={m.BodyShape} lib={m.LibraryFile} attackDelay={m.AttackDelay} moveDelay={m.MoveDelay} view={m.ViewRange} stats=[{kv}]");
                }
                return;
            }

            // ---------- 3.0.0.99 原版同类怪（298 腐朽幽灵）完整模板 ----------
            if (mode == "nodrop4")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                foreach (var idx in new[] { 298, 314, 331, 308 })
                {
                    var m = monsters.FirstOrDefault(x => x.Index == idx);
                    if (m == null) { Console.WriteLine($"[ND4] idx={idx} 不存在"); continue; }
                    var kv = m.Stats == null ? "" : string.Join(",", m.Stats.Values.Where(p => p.Value != 0).Select(p => $"{p.Key}={p.Value}"));
                    Console.WriteLine($"[ND4] === idx={m.Index} {m.MonsterName} lv={m.Level} boss={(m.IsBoss ? 1 : 0)} ai={m.AI} exp={m.Experience} drops={(m.Drops == null ? -1 : m.Drops.Count)} respawn={(m.Respawns == null ? -1 : m.Respawns.Count)}");
                    Console.WriteLine($"[ND4]   stats=[{kv}]");
                    if (m.Drops != null)
                        foreach (var d in m.Drops.Where(x => x.Item != null).OrderBy(x => x.Chance))
                            Console.WriteLine($"[ND4]   drop {d.Item.ItemName}[{d.Item.Index}] 1/{d.Chance} x{d.Amount} set={d.DropSet} part={(d.PartOnly ? 1 : 0)} easter={(d.EasterEvent ? 1 : 0)}");
                    if (m.Respawns != null)
                        foreach (var r in m.Respawns)
                            Console.WriteLine($"[ND4]   respawn {r.Region?.ServerDescription} count={r.Count} delay={r.Delay} dropset={r.DropSet} easter={r.EasterEventChance}");
                }
                return;
            }

            // ---------- 3.0.0.99 零掉落怪修复：314/331 腐朽幽灵按原版 298 补齐属性+掉落，308 补基础掉落 ----------
            if (mode == "fixnodrop_show" || mode == "fixnodrop")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropCol = session.GetCollection<DropInfo>();
                bool dry = mode == "fixnodrop_show";

                var tpl = monsters.FirstOrDefault(x => x.Index == 298);
                if (tpl == null) { Console.WriteLine("[NF][FAIL] 找不到模板怪 298"); return; }
                Console.WriteLine($"[NF] tpl=298 {tpl.MonsterName} lv={tpl.Level} body={tpl.BodyShape} lib='{tpl.LibraryFile}' img={(tpl.Image == null ? "null" : "set")} statsN={tpl.Stats.Values.Count} drops={tpl.Drops.Count}");

                foreach (var idx in new[] { 314, 331 })
                {
                    var m = monsters.FirstOrDefault(x => x.Index == idx);
                    if (m == null) { Console.WriteLine($"[NF][FAIL] 找不到怪 {idx}"); continue; }
                    Console.WriteLine($"[NF] target {idx} {m.MonsterName} lv={m.Level} body={m.BodyShape} lib='{m.LibraryFile}' img={(m.Image == null ? "null" : "set")} statsN={m.Stats?.Values.Count ?? -1} drops={(m.Drops == null ? -1 : m.Drops.Count)}");
                    if (dry) continue;

                    // 1) 属性按原版补齐（MonsterInfoStats 才是数据源，Stats 是派生缓存）
                    var statCol = session.GetCollection<MonsterInfoStat>();
                    foreach (var old in m.MonsterInfoStats.ToList()) old.Delete();
                    int statAdded = 0;
                    foreach (var src in tpl.MonsterInfoStats.ToList())
                    {
                        var ns = statCol.CreateNewObject();
                        ns.Monster = m;
                        m.MonsterInfoStats.Add(ns);
                        ns.Stat = src.Stat;
                        ns.Amount = src.Amount;
                        statAdded++;
                    }
                    m.StatsChanged();
                    Console.WriteLine($"[NF] fixed {idx} stats={statAdded} hp={m.Stats[Stat.Health]} dc={m.Stats[Stat.MaxDC]} ac={m.Stats[Stat.MaxAC]} mr={m.Stats[Stat.MaxMR]}");

                    // 2) 掉落按原版补齐
                    int added = 0;
                    foreach (var src in tpl.Drops.Where(x => x.Item != null).ToList())
                    {
                        if (m.Drops.Any(x => x.Item == src.Item && x.Chance == src.Chance && x.Amount == src.Amount)) continue;
                        var d = dropCol.CreateNewObject();
                        d.Item = src.Item;
                        d.Monster = m;
                        m.Drops.Add(d);
                        d.Chance = src.Chance;
                        d.Amount = src.Amount;
                        d.DropSet = src.DropSet;
                        d.PartOnly = src.PartOnly;
                        d.EasterEvent = src.EasterEvent;
                        added++;
                    }
                    Console.WriteLine($"[NF] fixed {idx} addedDrops={added} drops={m.Drops.Count} exp={m.Experience}");
                }

                // 3) 308 Shell Spliter：无刷点的活动怪，补基础掉落
                var s = monsters.FirstOrDefault(x => x.Index == 308);
                if (s != null)
                {
                    var plan308 = new (string item, int chance, int amount)[]
                    {
                        ("金币", 1, 30000),
                        ("急救丸（特大）", 6, 1),
                        ("清心丸（特大）", 6, 1),
                        ("造化珠", 300, 1),
                        ("结晶", 5000, 1),
                        ("声望币", 20000, 1)
                    };
                    if (!dry)
                    {
                        foreach (var p in plan308)
                        {
                            var it = itemInfos.FirstOrDefault(x => x.ItemName == p.item);
                            if (it == null) { Console.WriteLine($"[NF][MISS] 物品 {p.item} 不存在"); continue; }
                            if (s.Drops.Any(x => x.Item == it)) continue;
                            var d = dropCol.CreateNewObject();
                            d.Item = it;
                            d.Monster = s;
                            s.Drops.Add(d);
                            d.Chance = p.chance;
                            d.Amount = p.amount;
                            d.DropSet = 0;
                            d.PartOnly = false;
                            d.EasterEvent = false;
                            Console.WriteLine($"[NF] 308 += {it.ItemName} 1/{p.chance} x{p.amount}");
                        }
                        Console.WriteLine($"[NF] 308 drops={s.Drops.Count}");
                    }
                    else Console.WriteLine("[NF] 308 plan: 金币1/1x30000 急救丸特大1/6 清心丸特大1/6 造化珠1/300 结晶1/5000 声望币1/20000");
                }

                if (dry) { Console.WriteLine("[NF] dry-run only"); return; }

                session.Save(true);
                Console.WriteLine("[NF] saved, reopen to verify");

                Session s3 = new Session(SessionMode.Both, root, backup);
                foreach (var idx in new[] { 314, 331, 308 })
                {
                    var m = s3.GetCollection<MonsterInfo>().Binding.First(x => x.Index == idx);
                    int dn = m.Drops == null ? -1 : m.Drops.Count(x => x.Item != null);
                    Console.WriteLine($"[NF] REOPEN {idx} {m.MonsterName} drops={dn} hp={m.Stats[Stat.Health]} dc={m.Stats[Stat.MaxDC]}");
                }
                Console.WriteLine("[NF] done");
                return;
            }

            // ---------- 3.0.0.100 骷髅/精灵类怪核查 + lv0 素材怪补基础掉落 ----------
            if (mode == "skel" || mode == "fixstatue")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropCol = session.GetCollection<DropInfo>();

                Console.WriteLine("[SK] ==== 名字含 骷髅/精灵 的怪 ====");
                foreach (var m in monsters.Where(x => x.MonsterName != null && (x.MonsterName.Contains("骷髅") || x.MonsterName.Contains("精灵"))).OrderBy(x => x.Index))
                {
                    int hp = m.Stats == null ? 0 : m.Stats[Stat.Health];
                    Console.WriteLine($"[SK] idx={m.Index} {m.MonsterName} lv={m.Level} ai={m.AI} exp={m.Experience} hp={hp} body={m.BodyShape} lib='{m.LibraryFile}' respawn={(m.Respawns == null ? -1 : m.Respawns.Count)} quest={(m.QuestDetails == null ? -1 : m.QuestDetails.Count)} event={(m.Events == null ? -1 : m.Events.Count)} drops={(m.Drops == null ? -1 : m.Drops.Count)}");
                }

                var statues = monsters.Where(x => x.Level == 0).OrderBy(x => x.Index).ToList();
                Console.WriteLine($"[SK] lv=0 的怪={statues.Count} 其中有刷点的={statues.Count(x => x.Respawns != null && x.Respawns.Count > 0)}");

                if (mode == "fixstatue")
                {
                    var plan = new (string item, int chance, int amount)[]
                    {
                        ("金币", 1, 500),
                        ("急救丸（小）", 2, 1),
                        ("清心丸（小）", 2, 1),
                        ("回城卷", 10, 1)
                    };
                    int touched = 0;
                    foreach (var m in statues)
                    {
                        if (m.Drops != null && m.Drops.Any(d => d.Item != null)) { Console.WriteLine($"[SK] skip {m.Index} {m.MonsterName} 已有掉落"); continue; }
                        foreach (var p in plan)
                        {
                            var it = itemInfos.FirstOrDefault(x => x.ItemName == p.item);
                            if (it == null) { Console.WriteLine($"[SK][MISS] {p.item}"); continue; }
                            if (m.Drops.Any(x => x.Item == it)) continue;
                            var d = dropCol.CreateNewObject();
                            d.Item = it;
                            d.Monster = m;
                            m.Drops.Add(d);
                            d.Chance = p.chance;
                            d.Amount = p.amount;
                            d.DropSet = 0;
                            d.PartOnly = false;
                            d.EasterEvent = false;
                        }
                        touched++;
                        Console.WriteLine($"[SK] {m.Index} {m.MonsterName} drops={m.Drops.Count}");
                    }
                    Console.WriteLine($"[SK] 处理 {touched} 只 lv0 素材怪");
                    session.Save(true);
                    Console.WriteLine("[SK] saved");
                    Session s4 = new Session(SessionMode.Both, root, backup);
                    foreach (var idx in statues.Select(x => x.Index))
                    {
                        var m = s4.GetCollection<MonsterInfo>().Binding.First(x => x.Index == idx);
                        Console.WriteLine($"[SK] REOPEN {idx} {m.MonsterName} drops={(m.Drops == null ? -1 : m.Drops.Count(x => x.Item != null))}");
                    }
                    Console.WriteLine("[SK] done");
                }
                return;
            }

            // ---------- 3.0.0.87 后台掉落编辑自测：关联表非空 / 新增不重复 / 删除干净 ----------
            if (mode == "droptest")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropCol = session.GetCollection<DropInfo>();

                var item = itemInfos.FirstOrDefault(x => x.ItemName != null && x.ItemName.Contains("旋风斩"));
                if (item == null) { Console.WriteLine("[DROPTEST][FAIL] 找不到测试物品（名字含旋风斩）"); return; }

                int itemBefore = item.Drops == null ? -1 : item.Drops.Count;
                Console.WriteLine($"[DROPTEST] item={item.ItemName}[{item.Index}] itemDropsNull={(item.Drops == null)} count={itemBefore}");

                var mob = monsters
                    .Where(m => m.Drops != null && !m.Drops.Any(d => d.Item == item))
                    .OrderBy(m => m.Level)
                    .ThenBy(m => m.Index)
                    .FirstOrDefault();
                if (mob == null) { Console.WriteLine("[DROPTEST][FAIL] 找不到不爆该物品的怪"); return; }

                int mobBefore = mob.Drops.Count;
                Console.WriteLine($"[DROPTEST] mob={mob.MonsterName}[{mob.Index}] lv={mob.Level} dropsBefore={mobBefore}");

                // 新增（与后台 handler 完全相同的步骤）
                var d = dropCol.CreateNewObject();
                d.Item = item;
                d.Monster = mob;
                mob.Drops.Add(d);
                d.Chance = 12345;
                d.Amount = 2;
                d.DropSet = 0;
                d.PartOnly = false;
                d.EasterEvent = true;

                int mobAfterAdd = mob.Drops.Count;
                int itemAfterAdd = item.Drops == null ? -1 : item.Drops.Count;
                Console.WriteLine($"[DROPTEST] ADD mobDrops={mobAfterAdd} itemDrops={itemAfterAdd} duplicateOnMob={mob.Drops.Count(x => x.Item == item && x.Monster == mob)}");
                Console.WriteLine($"[DROPTEST] ADD fields chance={d.Chance} amount={d.Amount} easter={d.EasterEvent} itemRef={(d.Item == item)} mobRef={(d.Monster == mob)}");

                // 修改
                d.Chance = 999;
                Console.WriteLine($"[DROPTEST] MOD chance={d.Chance}");

                // 删除
                d.Delete();
                Console.WriteLine($"[DROPTEST] DEL mobDrops={mob.Drops.Count} itemDrops={(item.Drops == null ? -1 : item.Drops.Count)} expectMob={mobBefore} expectItem={itemBefore}");

                session.Save(true);
                Console.WriteLine("[DROPTEST] saved, reopen to verify");

                Session s2 = new Session(SessionMode.Both, root, backup);
                var i2 = s2.GetCollection<ItemInfo>().Binding.First(x => x.Index == item.Index);
                var m2 = s2.GetCollection<MonsterInfo>().Binding.First(x => x.Index == mob.Index);
                Console.WriteLine($"[DROPTEST] REOPEN itemDrops={(i2.Drops == null ? -1 : i2.Drops.Count)} mobDrops={m2.Drops.Count} anyLeft={m2.Drops.Any(x => x.Item != null && x.Item.Index == item.Index && x.Chance == 999)}");
                Console.WriteLine("[DROPTEST] done");
                return;
            }

            // ---------- 技能书缺口补掉落：18 个零来源技能按同阶官方爆点组补 DropInfo ----------
            if (mode == "fixbooks")
            {
                var monsters = session.GetCollection<MonsterInfo>().Binding;
                var dropsAll = session.GetCollection<DropInfo>().Binding;

                // (技能码, 书 ItemInfo.Index, 档次) —— 档次 1=需30-46 2=需47-56 3=需70-80
                var plan = new (int skill, int book, int tier)[]
                {
                    (120,  22, 3),
                    (232,  55, 1), (233, 56, 1), (234, 57, 2), (235, 58, 1), (236, 59, 2), (237, 588, 2),
                    (323,  83, 2), (324, 84, 2), (325, 85, 1), (326, 86, 1), (327, 87, 2), (331, 590, 3),
                    (422, 109, 1), (423, 110, 1), (424, 111, 1), (427, 114, 1), (435, 122, 1)
                };
                var tierPlan = new Dictionary<int, (string monster, int chance)[]>
                {
                    { 1, new[] { ("魔石守护神", 200), ("变异迅猛蜥", 3000), ("变异刺骨蜥", 3000) } },
                    { 2, new[] { ("金牛大将军", 100), ("灵牛鬼将军", 300), ("黄铜武士", 6000) } },
                    { 3, new[] { ("火影", 100), ("毁灭之爪", 111), ("黎明女王", 155) } }
                };

                int added = 0, skipped = 0, miss = 0;
                foreach (var p in plan)
                {
                    var book = itemInfos.FirstOrDefault(x => x.Index == p.book);
                    if (book == null) { Console.WriteLine($"[FIXBOOK][MISS] 书 idx={p.book} 不存在"); miss++; continue; }

                    foreach (var item in tierPlan[p.tier])
                    {
                        var ms = monsters.Where(x => x.MonsterName == item.monster).ToList();
                        if (ms.Count == 0) { Console.WriteLine($"[FIXBOOK][MISS] 怪 {item.monster} 不存在"); miss++; continue; }

                        foreach (var m in ms)
                        {
                            if (dropsAll.Any(x => x.Monster == m && x.Item == book)) { skipped++; continue; }
                            var d = session.GetCollection<DropInfo>().CreateNewObject();
                            d.Item = book;
                            d.Chance = item.chance;
                            d.Amount = 1;
                            d.DropSet = 0;
                            d.PartOnly = false;
                            m.Drops.Add(d);
                            added++;
                            Console.WriteLine($"[FIXBOOK] + {book.ItemName}(idx{book.Index}) <- {m.MonsterName}(idx{m.Index}) 1/{item.chance}");
                        }
                    }
                }
                session.Save(true);
                Console.WriteLine($"[FIXBOOK] 完成：新增 {added} 条，已存在跳过 {skipped}，异常 {miss}");
            }

            if (mode == "fix")
            {
                int fixedCount = 0;
                foreach (var ch in characters)
                {
                    foreach (var i in ch.Items)
                    {
                        if (i.Info == null) continue;
                        if (i.Info.Durability <= 0) continue;
                        bool need = false;
                        // 只修“不可能存在”的坏数据：最大耐久缺失、当前耐久超过最大耐久
                        if (i.MaxDurability <= 0)
                        {
                            i.MaxDurability = i.Info.Durability;
                            i.CurrentDurability = i.Info.Durability;
                            need = true;
                        }
                        else if (i.CurrentDurability > i.MaxDurability)
                        {
                            i.CurrentDurability = i.MaxDurability;
                            need = true;
                        }
                        if (need)
                        {
                            fixedCount++;
                            Console.WriteLine($"[FIX] {ch.CharacterName} slot={i.Slot} {i.Info.ItemName} -> {i.CurrentDurability}/{i.MaxDurability}");
                        }
                    }
                }
                session.Save(true);
                Console.WriteLine($"[FIX] 已修复 {fixedCount} 件并保存");

                var s2 = new Session(SessionMode.Both, root, backup);
                var badAfter = 0;
                foreach (var ch in s2.GetCollection<CharacterInfo>().Binding)
                    foreach (var i in ch.Items)
                    {
                        if (i.Info == null || i.Info.Durability <= 0) continue;
                        if (i.CurrentDurability <= 0 || i.MaxDurability <= 0 || i.CurrentDurability > i.MaxDurability) badAfter++;
                    }
                Console.WriteLine($"[FIX] 复核：剩余坏耐久 {badAfter} 件");
            }
        }
        private static bool AppearanceOk(MirClass cls, EquipmentSlot slot, int shape, int groupOverride)
        {
            int group = groupOverride >= 0 ? groupOverride : (slot == EquipmentSlot.Armour ? shape / 11 : shape / 10);

            if (slot == EquipmentSlot.Armour)
            {
                if (cls == MirClass.Assassin)
                    return group == 0 || group == 1 || group == 2 || group == 3 || group == 14;
                return group == 0 || group == 1 || group == 2 || group == 3 || group == 4
                    || (group >= 10 && group <= 13) || group == 14;
            }

            if (slot == EquipmentSlot.Helmet)
            {
                if (cls == MirClass.Assassin) return group >= 0 && group <= 3;
                return (group >= 0 && group <= 4) || (group >= 10 && group <= 13);
            }

            return true;
        }

        private static byte[] MakeHash(string password)
        {
            byte[] salt = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                rng.GetBytes(salt);
            using (var rfc = new Rfc2898DeriveBytes(password, salt, 1354))
            {
                byte[] hash = rfc.GetBytes(20);
                byte[] total = new byte[36];
                Buffer.BlockCopy(salt, 0, total, 0, 16);
                Buffer.BlockCopy(hash, 0, total, 16, 20);
                return total;
            }
        }
    }
}

