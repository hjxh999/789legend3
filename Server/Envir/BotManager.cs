using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Zircon.Server.Models;
using C = Library.Network.ClientPackets;

namespace Server.Envir
{
    /// <summary>假人（虚拟玩家）的整体配置，落到 datas/BotConfig.json。</summary>
    public class BotConfig
    {
        /// <summary>是否启用假人系统（新装默认开，后台可随时关）</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>同时在线假人的数量（基础假人那一批）</summary>
        public int Count { get; set; } = 6;

        /// <summary>【2.1 保留兼容】旧版名字前缀，2.2 起不再用于生成名字，字段保留以防旧配置反序列化报错</summary>
        public string NamePrefix { get; set; } = "路人";

        /// <summary>职业轮换（Warrior / Wizard / Taoist / Assassin）</summary>
        public List<string> Classes { get; set; } = new List<string> { "Warrior", "Wizard", "Taoist", "Assassin" };

        /// <summary>假人等级（每次上线都会重置成这个等级）</summary>
        public int Level { get; set; } = 35;

        /// <summary>活动地图（填地图名，中文名或文件名都行；留空=自动挑一张有安全区的地图）</summary>
        public string MapName { get; set; } = "";

        /// <summary>以出生点为中心的活动半径（格）</summary>
        public int WanderRadius { get; set; } = 14;

        /// <summary>是否主动打怪</summary>
        public bool AttackMonsters { get; set; } = true;

        /// <summary>只打不超过自身等级 + 这个值的怪（避免去打 BOSS）</summary>
        public int MaxTargetLevelGap { get; set; } = 10;

        /// <summary>找怪的最远距离（格）</summary>
        public int MaxTargetDistance { get; set; } = 9;

        /// <summary>上线时按等级发一套真实装备（不再用虚拟攻/血量补正）</summary>
        public bool StarterGear { get; set; } = true;

        /// <summary>会捡地上的装备，捡到比身上好的就换上</summary>
        public bool PickUpItems { get; set; } = true;

        /// <summary>捡装备的范围（格），越大越像“扫地的”</summary>
        public int LootRadius { get; set; } = 4;

        /// <summary>默认全体伤害：假人按 All 模式出手，遇到真人也会打（真人切全体就能还手）</summary>
        public bool AttackPlayers { get; set; } = true;

        /// <summary>只打不超过自身等级 + 这个值的真人（避免一级小号被按在地上打）</summary>
        public int PvPMaxLevelGap { get; set; } = 15;

        /// <summary>被打死后隔多少秒在安全区复活</summary>
        public int ReviveDelaySeconds { get; set; } = 5;

        /// <summary>会不会在附近说话</summary>
        public bool Chat { get; set; } = false;

        /// <summary>说话间隔（秒）</summary>
        public int ChatIntervalSeconds { get; set; } = 180;

        /// <summary>说话内容随机取一条</summary>
        public List<string> ChatLines { get; set; } = new List<string>
        {
            "有人一起打怪吗？",
            "这地图掉率还行。",
            "收装备，价格好说。",
            "刚回来，人还挺多。",
            "谁知道 BOSS 几点刷？"
        };

        // ---------------- 2.2 新增配置（全部带默认值，旧配置缺字段不会崩、不会覆盖已有值） ----------------

        /// <summary>主动攻击真人的最低等级阈值：低于该等级的真实玩家不会被假人主动攻击（被先攻击时仍可在反击窗内还手）</summary>
        public int MinTargetPlayerLevel { get; set; } = 15;

        /// <summary>真人上线后延迟多少秒，在其身边刷新绑定假人</summary>
        public int PlayerSpawnDelaySeconds { get; set; } = 20;

        /// <summary>每个真实玩家匹配几个绑定假人</summary>
        public int BotsPerPlayer { get; set; } = 2;

        /// <summary>绑定假人等级相对真人等级的浮动范围（±LevelRange），下限夹到 1，上限夹到服务端等级上限</summary>
        public int LevelRange { get; set; } = 3;

        /// <summary>被真人先攻击后，可在多少秒内对该玩家反击（忽略主动攻击的等级阈值）</summary>
        public int RetaliationWindowSeconds { get; set; } = 30;

        // ---------------- 2.2.1 职业战斗 ----------------

        /// <summary>MP 低于当前法力的这个百分比时优先喝蓝药（0~100）</summary>
        public int ManaPotionThresholdPct { get; set; } = 30;

        /// <summary>道士 HP 低于当前生命的这个百分比时先自愈（0~100）</summary>
        public int HealThresholdPct { get; set; } = 40;

        /// <summary>法师风筝距离：怪贴近到这个格数以内就后撤</summary>
        public int WizardKiteDistance { get; set; } = 2;

        /// <summary>远程技能允许的最大施法格数（不超过服务端 MagicRange=10）</summary>
        public int RangedCastRange { get; set; } = 8;

        /// <summary>卡住多少秒（连续 N 秒无位移即卡住）就分级脱困；新装默认 3，存量老配置写过 5 的沿用 5，不强制改写</summary>
        public int StuckTimeoutSeconds { get; set; } = 3;

        /// <summary>上线补给的红蓝药数量（每种）；0=不发药水</summary>
        public int PotionGrantCount { get; set; } = 20;

        // ---------------- 2.2.1 第三批：跟随 / 黄红名 PK / 抢怪 / 技能满级 ----------------

        /// <summary>绑定假人的活动/回防半径（格）：半径内自由巡猎，超出才回防传送；基础假人不受此项影响。默认 200，范围 1..200。</summary>
        public int FollowRadius { get; set; } = 200;

        /// <summary>2.2.3：绑定假人等级下限（格）。真人等级过低时假人不再跟着压到 1 级，至少按此等级上线，再按本图刷怪中位等级兜底</summary>
        public int BoundMinLevel { get; set; } = 30;

        /// <summary>3.0.0.61：跟随锚点跟人阈值（格）。真人走动超过这么多格，锚点就挪到真人当前位置。
        /// 原来锚点永远停在真人上线位置，真人一走远，假人每 1 秒被判"超出活动半径"→ 反复回防传送，
        /// 表现为假人追玩家永远追不到、跑到一半就消失（PK 时最明显）。</summary>
        public int FollowAnchorRefreshDistance { get; set; } = 8;

        /// <summary>是否主动 PK 黄名 / 红名玩家（白名仍不主动攻击）</summary>
        public bool AggroRedYellow { get; set; } = true;

        /// <summary>是否抢白名玩家正在打的怪（不攻击白名本人）</summary>
        public bool ContestWhiteMonsters { get; set; } = true;

        /// <summary>技能习得时直接给满等级（服务端技能上限 Config.技能最高等级）</summary>
        public bool MaxSkillLevelOnLearn { get; set; } = true;

        // ---------------- 2.2.2 跟随半径放宽 / 自动传送 / 归属拾取 ----------------

        /// <summary>跟随半径上界（格）；后台超出按此钳制并提示</summary>
        public int FollowRadiusMax { get; set; } = 200;

        /// <summary>基础假人按自身等级自动传送至适配练级图（绑定假人默认跟随真人，不受此项外传控制）</summary>
        public bool AutoTravelByLevel { get; set; } = true;

        /// <summary>基础假人在当前图连续闲置多少秒（没打到怪 / 附近无活怪）触发换图</summary>
        public int TravelIdleSeconds { get; set; } = 30;

        /// <summary>绑定假人离开真人身边多少秒无怪且无黄红名目标才外传</summary>
        public int TravelReturnIdleSeconds { get; set; } = 60;

        /// <summary>选图时怪等级相对自身等级允许的偏差（±）</summary>
        public int TravelLevelRange { get; set; } = 5;

        /// <summary>假人是否跳过掉落归属保护（true=可捡他人锁定掉落；false=只捡自己可拾取的）。真人之间保护不变</summary>
        public bool IgnoreLootProtection { get; set; } = true;

        /// <summary>假人是否开启跑步（追击/赶路位移 2 格；false 时全程步行 1 格）</summary>
        public bool RunEnabled { get; set; } = true;

        /// <summary>true=仅追击目标/赶路时跑，巡逻/贴近真人/拾取步行；false=除近距离微调外可跑</summary>
        public bool RunChaseOnly { get; set; } = true;

        /// <summary>2.2.3：巡逻/游走时也跑（默认开）；关闭后只有追击/赶路才跑</summary>
        public bool RunWander { get; set; } = true;

        /// <summary>初始装备优秀(Superior)/精英(Elite)各占百分比（0..100）；0=全普通。仅对新建/重置装备生效，存量不回改</summary>
        public int InitialRareRate { get; set; } = 1;

        // ---------------- 2.2.2 I 寻路 / 脱困 ----------------

        /// <summary>单次寻路 BFS 节点预算（超预算分段继续或换目标）</summary>
        public int PathBudgetNodes { get; set; } = 800;

        /// <summary>同一起点+目标的寻路结果缓存秒数（超时重算）</summary>
        public int PathCacheSeconds { get; set; } = 4;

        /// <summary>每只假人两次主动寻路的最短间隔（毫秒）</summary>
        public int PathThrottleMs { get; set; } = 500;

        /// <summary>同一目标追击超过该秒数仍未接近 → 换目标</summary>
        public int ChaseTimeoutSeconds { get; set; } = 15;

        /// <summary>同一假人两次脱困的最小间隔（防抖，秒）</summary>
        public int EscapeDebounceSeconds { get; set; } = 5;

        // ---------------- 2.2.2 J 批量新增 ----------------

        /// <summary>假人总量容量上限（含在线与已持久化离线）；后台批量新增不得超过此值</summary>
        public int MaxBotCount { get; set; } = 30;

        // ---------------- 2.2.2 P 假人自动精炼（复用 NPCRefine 成功率公式） ----------------

        /// <summary>是否启用假人武器自动精炼（false=回退 2.2.1，只攒成长值不锻）</summary>
        public bool BotWeaponForgeEnabled { get; set; } = true;

        /// <summary>精炼成功率 0~100；0=只攒不锻（不自动精炼）；&gt;0 覆盖真人公式按该固定成功率；100=必成。
        /// 默认 71 = Standard 档公式值（测试库基数 100/75、武器精炼等级 +1 时 Chance=75-4×1=71%；E17 抽样 74% 为统计波动，非公式值）。</summary>
        public int BotWeaponForgeSuccessRate { get; set; } = 71;

        /// <summary>精炼品质档：Rush/Quick/Standard/Careful/Precise（假人固定档，不耗矿石/金币）</summary>
        public string BotWeaponForgeQuality { get; set; } = "Standard";

        // ---------------- 2.2.2 Q 常驻魔法盾 / 阴阳法环 ----------------

        /// <summary>法师假人是否常驻魔法盾（MagicShield=219）</summary>
        public bool KeepWizardShield { get; set; } = true;

        /// <summary>道士假人是否常驻阴阳法环（CelestialLight=318）</summary>
        public bool KeepTaoistAura { get; set; } = true;

        /// <summary>buff 剩余秒数低于该阈值即补/续（法环不可叠加，已有则跳过）</summary>
        public int BuffRenewThresholdSeconds { get; set; } = 10;

        // ---------------- 2.2.2 R 真人死战模式 ----------------

        /// <summary>被真人攻击或视野内黄红名真人进入时，是否进入死战（覆盖 2.2.1 三十秒反击窗主导地位）</summary>
        public bool VengeanceEnabled { get; set; } = true;

        /// <summary>死战最长持续秒数，超时目标仍活则放弃回巡猎（防跨图无限追）</summary>
        public int VengeanceSeconds { get; set; } = 300;

        /// <summary>是否允许追出活动半径（FollowRadius=200）；false=超界即放弃，true=无限追</summary>
        public bool VengeanceChaseBeyondRadius { get; set; } = false;

        // ---------------- 2.2.2 S 基础假人逐个放出 ----------------

        /// <summary>基础假人相邻放出间隔秒数（1~60）；0=同一秒全部上线，退回老行为</summary>
        public int BaseBotSpawnIntervalSeconds { get; set; } = 5;

        /// <summary>启动时是否把基础假人顺序打乱一次（只打乱一次；false=按编号 base0..baseN 顺序）</summary>
        public bool BaseBotSpawnRandomOrder { get; set; } = false;
    }

    /// <summary>一个绑定假人的持久化描述（随 datas/BotBindings.json 落盘）</summary>
    public class BotBoundRecord
    {
        public string Uid = "";
        public string Email = "";
        public string Name = "";
        public string Class = "Warrior";
        public int Level;
        /// <summary>3.0.0.106：绑定假人跟随真人的转生次数（离线时后台也按这个数显示）</summary>
        public int Rebirth;
    }

    /// <summary>装备面板里的一个槽位视图（后台页面用）</summary>
    public class GearSlotView
    {
        public EquipmentSlot Slot;
        public string SlotName = "";
        public string ItemName = "";
        public string StatsText = "";
        public string ReqText = "";
        public bool Equipped;
        public int BagIndex = -1;
    }

    /// <summary>装备面板：假人概览 + 12 槽穿戴 + 背包候选 + 同槽位可穿候选</summary>
    public class GearPanelView
    {
        public string Name = "";
        public string Email = "";
        public string OwnerKey = "";
        public string Class = "";
        public int Level;
        public int Rebirth;
        public long Power;
        public bool Online;
        public string Map = "";
        public string State = "";
        public bool IsBound;
        public List<GearSlotView> Slots { get; } = new List<GearSlotView>();
        public List<GearSlotView> Bag { get; } = new List<GearSlotView>();
        public Dictionary<int, List<GearSlotView>> Candidates { get; } = new Dictionary<int, List<GearSlotView>>();
    }

    /// <summary>一个假人的运行时信息</summary>
    public class BotEntry
    {
        public string Uid = "";
        public int Slot;
        public string Name = "";
        public PlayerObject? Player;
        public SConnection? Connection;
        public TcpClient? Peer;
        public Point Home;
        public DateTime NextAction;
        public DateTime NextChat;
        public DateTime ReviveAt;
        public long Kills;
        public long PlayerKills;
        public long Power;
        public MapObject? LastTarget;
        public MapObject? LootTarget;
        public string State = "待启动";
        /// <summary>上次召唤傀儡时间（刺客）：限流用，避免每 tick 重复召唤刷日志</summary>
        public DateTime NextSummonPuppet;

        // ---------------- 2.2 ----------------
        /// <summary>绑定的真人 key（账号邮箱|角色名）；基础假人为 null</summary>
        public string? BindingKey;
        public string OwnerEmail = "";
        public string OwnerCharName = "";
        public bool IsBound;
        public MirClass Class;
        public int SpawnLevel;
        /// <summary>反击关系：最近攻击过本假人的真人 -> 反击截止时间</summary>
        public Dictionary<PlayerObject, DateTime> Retaliation = new Dictionary<PlayerObject, DateTime>();

        // ---------------- 2.2.1 战斗统计 / 走位 / 死亡 ----------------
        /// <summary>技能施放次数（远程魔法 + 近战武器技能均计入）</summary>
        public long SkillCasts;
        /// <summary>普通平砍次数（无技能可用时的武器攻击）</summary>
        public long NormalAttacks;
        /// <summary>喝药次数（红药 / 蓝药）</summary>
        public long PotionDrinks;
        /// <summary>死亡次数（假人不掉落装备，仅统计）</summary>
        public int DeathCount;
        /// <summary>最近一次死亡时间</summary>
        public DateTime? LastDeathTime;
        /// <summary>最近一次 MP 耗尽兜底平砍日志时间（节流用）</summary>
        public DateTime? LastFallbackLog;
        /// <summary>上一帧所在格子（卡住检测用）</summary>
        public Point? LastSeenLocation;
        /// <summary>原地卡住起始时间</summary>
        public DateTime? StuckSince;
        /// <summary>绑定的真人（仅绑定假人；基础假人为 null）</summary>
        public PlayerObject? Owner;
        /// <summary>当前目标类型展示：怪 / 黄名 / 红名 / 抢怪 / 无</summary>
        public string TargetType = "无";
        /// <summary>最近一次主动施放的攻击型技能（后台展示；非攻击型不计入）</summary>
        public string CurrentAttackSkill = "";

        // ---------------- 3.0.0.61 技能轮换 ----------------
        /// <summary>上一次实际出手的攻击技能（轮换用：刚放过的先让位，避免 88 级战士永远只放天雷锤）</summary>
        public MagicType? LastSkill;
        /// <summary>上一次出手时间（轮换窗口判定）</summary>
        public DateTime LastSkillTime;
        /// <summary>最近一次"打真人"结果日志时间（节流：每 2 秒最多 1 条）</summary>
        public DateTime? LastHitLog;

        // ---------------- 2.2.2 运行时（不落库） ----------------
        /// <summary>当前地图名（后台展示）</summary>
        public string CurrentMapName = "";
        /// <summary>目标练级地图名（自动传送后展示）</summary>
        public string TargetMapName = "";
        /// <summary>最近一次自动传送时间（防抖用）</summary>
        public DateTime? LastTravelTime;
        /// <summary>下次跟随判定时间（大半径降频节流用）</summary>
        public DateTime NextFollowCheck;
        /// <summary>下次目标刷新时间（1~2 秒节流，避免每帧局部扫描）</summary>
        public DateTime NextTargetCheck;
        /// <summary>本只假人当前巡逻方向（各自随机，避免整齐列队）</summary>
        public MirDirection WanderDir;
        /// <summary>下次更换巡逻方向/停留时间（各自随机窗口）</summary>
        public DateTime NextWanderChange;
        /// <summary>最近一次在真人身边遇到目标（怪 / 黄红名）的时间</summary>
        public DateTime? LastOwnerTargetTime;
        /// <summary>最近一次拾取扫描时间（节流 1~2 次/秒）</summary>
        public DateTime? LastLootScan;
        /// <summary>今日拾取件数（本地日期跨天归零）</summary>
        public long LootCountToday;
        /// <summary>拾取计数归属的本地日期（yyyy-MM-dd）</summary>
        public string LootCountDate = "";
        /// <summary>最近一次接战（打怪 / 打人）时间，闲置换图判定用</summary>
        public DateTime? LastCombatTime;
        /// <summary>最近一次跑步日志时间（降频，避免刷屏）</summary>
        public DateTime? LastRunLog;

        // ---------------- 2.2.2 I 寻路 / 脱困（不落库） ----------------
        /// <summary>缓存路径：路径上剩余格子（不含当前格）</summary>
        public List<Point>? CachedPath;
        /// <summary>缓存路径的起点格子</summary>
        public Point? PathStart;
        /// <summary>缓存路径的目标格子</summary>
        public Point? PathGoal;
        /// <summary>缓存路径失效时间</summary>
        public DateTime PathExpire;
        /// <summary>下次主动寻路时间（节流）</summary>
        public DateTime NextPathFind;
        /// <summary>3.0.0.96：补给失败告警节流</summary>
        public DateTime NextSupplyWarn;
        /// <summary>3.0.0.96：出手技能的每假人复用工作列表（消除每次出手 new List + LINQ 分配）</summary>
        public readonly List<MagicType> SkillWork = new List<MagicType>(16);
        /// <summary>3.0.0.96：闲逛时全背包换装扫描的节流时间</summary>
        public DateTime NextAutoEquip;
        /// <summary>3.0.0.96：技能门槛告警去重（按技能枚举 int，随假人条目回收）</summary>
        public readonly HashSet<int> SkillWarned = new HashSet<int>();
        /// <summary>卡住累计次数（后台展示）</summary>
        public int StuckCount;
        /// <summary>最近一次脱困时间（后台展示）</summary>
        public DateTime? LastEscapeTime;
        /// <summary>当前连续脱困失败级别（0=未脱困，1/2/3）</summary>
        public int EscapeLevel;
        /// <summary>最近一次有实质位移的时间（脱困升级用）</summary>
        public DateTime? LastProgressTime;
        /// <summary>当前目标接战起始时间（追击超时换目标用）</summary>
        public DateTime? EngageSince;
        /// <summary>上一帧格子（位移增量判定）</summary>
        public Point? PrevLocation;

        // ---------------- 2.2.2 P 自动精炼（不落库） ----------------
        /// <summary>下次可锻造时间（60s 冷却）</summary>
        public DateTime NextForgeTime;
        /// <summary>最近一次锻造结果文案（后台展示）</summary>
        public string LastForgeResult = "";
        /// <summary>最近一次锻造时间</summary>
        public DateTime? LastForgeTime;

        // ---------------- 2.2.2 Q 常驻 buff（不落库，状态由 Buffs 实时算） ----------------
        /// <summary>最近一次补/续 buff 时间（节流）</summary>
        public DateTime? LastBuffCast;
        /// <summary>buff 断档记录（缺蓝），后台展示</summary>
        public string BuffGapNote = "";

        // ---------------- 2.2.2 R 死战模式（不落库） ----------------
        /// <summary>战斗模式：Hunt 巡猎 / Vengeance 死战 / SafeWait 安全区边界守候 / Cooldown 冷却</summary>
        public string CombatMode = "Hunt";
        /// <summary>死战锁定的真人目标</summary>
        public PlayerObject? VengeanceTarget;
        /// <summary>进入死战的时间（超时判定）</summary>
        public DateTime? VengeanceSince;
        /// <summary>进入边界守候的时间</summary>
        public DateTime? SafeWaitSince;
        /// <summary>冷却截止时间（目标消失后 10s 内回巡猎，再被打立即重进）</summary>
        public DateTime? CooldownUntil;
        /// <summary>其余在视野内的可报复真人（同时只打锁定的那一个）</summary>
        public List<PlayerObject> PendingTargets = new List<PlayerObject>();

        // ---------------- 3.0.0.91 技能同步去抖 ----------------
        /// <summary>上次做过运行期技能同步的等级（-1=从未同步）</summary>
        public int SkillSyncLevel = -1;
        /// <summary>上次做过运行期技能同步的转生次数（-1=从未同步）</summary>
        public int SkillSyncRebirth = -1;
        /// <summary>技能门槛诊断是否已跑过（每个假人一次即可；等级/转生变化时重置）</summary>
        public bool SkillDiagDone;
    }

    /// <summary>
    /// 假人系统：用真的 PlayerObject（不是怪物模拟），挂一条“只有自己一端的空连接”，
    /// 这样真人客户端看到的走位、攻击、血条、名字、死亡复活全部和真玩家一模一样。
    /// 2.1 起假人是“真玩家”：真实伤害、可被真人 PK、自己捡装备换装、按装备+等级算战力、进等级排行榜。
    /// 2.2：真实中文昵称持久化、后台装备面板/换装、下线/删除、低等级保护与反击窗、按真人动态匹配绑定、满级自动转生。
    /// </summary>
    public static class BotManager
    {
        private static readonly object Sync = new object();

        // 3.0.0.120：假人生成失败的完整堆栈日志节流表（同角色 60 秒只打一次完整堆栈）。
        // 原来只打 ex.Message，卡在"Object reference not set"上无法定位。
        private static readonly Dictionary<string, DateTime> SpawnFailLogTime = new Dictionary<string, DateTime>();
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            IncludeFields = true
        };

        public static string FilePath => Path.Combine(Directory.GetCurrentDirectory(), "datas", "BotConfig.json");
        private static string NamesFilePath => Path.Combine(Directory.GetCurrentDirectory(), "datas", "BotNames.json");
        private static string BindingsFilePath => Path.Combine(Directory.GetCurrentDirectory(), "datas", "BotBindings.json");

        private static BotConfig? _config;
        public static BotConfig Config
        {
            get
            {
                lock (Sync) { return _config ??= LoadOrCreate(); }
            }
        }

        private static readonly List<BotEntry> Entries = new List<BotEntry>();
        private static SafeZoneInfo? _runtimeBindZone;
        private static bool _runtimeBindZoneResolved;
        private static MapInfo? _autoMap;
        private static DateTime _nextReconcile = DateTime.MinValue;
        private static DateTime _nextLog = DateTime.MinValue;
        private static DateTime _nextStat = DateTime.MinValue;
        // 3.0.0.91：内存/分配自检采样（每 5 分钟一条，用于对比优化前后）
        private static DateTime _nextMem = DateTime.MinValue;
        private static long _lastAllocBytes;
        // 3.0.0.94 分配溯源累计（每周期清零）
        private static long _allocThink;
        private static long _allocFindTarget;
        private static long _allocEngage;

        // ---------------- 2.2 持久化数据 ----------------
        private static readonly BotNamesFile _names = new BotNamesFile();
        private static readonly Dictionary<string, List<BotBoundRecord>> _bindings = new Dictionary<string, List<BotBoundRecord>>();
        private static readonly List<PendingHuman> _pending = new List<PendingHuman>();

        // ---------------- 2.2.2 S 基础假人逐个放出队列（主线程亲和，禁止后台线程建角色） ----------------
        private sealed class StartupSpawnItem
        {
            public int Slot;
            public string Uid = "";
            public string Email = "";
            public string Name = "";
            public MirClass Class;
            public int Level;
            public MapInfo? Map;
            public DateTime Due;
            public int PlanIndex;
        }
        private static readonly Queue<StartupSpawnItem> _startupQueue = new Queue<StartupSpawnItem>();
        private static int _startupPlanTotal;
        private static int _startupSpawned;
        private static DateTime _startupBaseTime;

        // ---------------- 2.2.2 R 死战内部常量（不走配置，避免误调） ----------------
        private const int VengeanceCooldownSeconds = 10;
        private const int VengeanceSafeZoneWaitSeconds = 30;
        private const int ForgeCooldownSeconds = 60;
        private static readonly List<PlayerObject> _testHumans = new List<PlayerObject>();

        // 3.0.0.91：假人系统热路径复用缓冲（仅服务端主线程使用，禁止跨线程/嵌套调用）
        private static readonly List<BotEntry> _updateSnapshot = new List<BotEntry>();
        private static readonly List<Cell> _scanCellsOuter = new List<Cell>(4096);
        private static readonly List<Cell> _scanCellsInner = new List<Cell>(256);
        private static readonly List<Cell> _scanCellsTiny = new List<Cell>(16);
        private static readonly List<(MonsterObject mob, int dist, bool contest)> _monsterCands = new List<(MonsterObject, int, bool)>(64);
        private static readonly List<(PlayerObject plr, int dist, string color)> _ryCands = new List<(PlayerObject, int, string)>(16);
        private static readonly List<PlayerObject> _retaliationExpired = new List<PlayerObject>();
        // 3.0.0.93：选怪时"该候选是否已试过可达性"的标记（按距离升序逐个试，命中即停）
        // 3.0.0.96：改为时间戳标记 + 按需扩容，候选超过 128/256 时不再失效（原实现会重复跑 BFS）
        private static int[] _ryTried = new int[128];
        private static int[] _monTried = new int[256];
        private static int _ryTriedStamp;
        private static int _monTriedStamp;
        /// <summary>3.0.0.96：选怪前一次性收集的同图真人坐标，替代对每只怪做 7×7 格扫描</summary>
        private static readonly List<Point> _humanPoints = new List<Point>(32);
        /// <summary>3.0.0.96：脱困方向候选的复用缓冲（最多 3+8 个）</summary>
        private static readonly MirDirection[] _escapeDirs = new MirDirection[16];

        private static bool TriedMark(ref int[] marks, ref int stamp, int index)
        {
            if (marks.Length <= index) Array.Resize(ref marks, Math.Max(index + 32, marks.Length * 2));
            if (marks[index] == stamp) return true;
            marks[index] = stamp;
            return false;
        }

        // ---------------- 3.0.0.96 后台操作主线程化 ----------------
        // 后台 Razor 页面在 Kestrel 请求线程直接调 BotManager，与主线程 AI 并发读写 PlayerObject.Inventory/Equipment。
        // 统一改为投递本队列、由 Update 在主线程执行，调用方阻塞等待结果（超时 8s）。
        private sealed class AdminAction
        {
            public Func<object?> Work = null!;
            public readonly TaskCompletionSource<object?> Tcs =
                new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        private static readonly ConcurrentQueue<AdminAction> _adminActions = new ConcurrentQueue<AdminAction>();
        private static int _mainThreadId = -1;

        private static T AdminExec<T>(string what, Func<T> work)
        {
            if (_mainThreadId < 0 || Environment.CurrentManagedThreadId == _mainThreadId) return work();

            var action = new AdminAction { Work = () => work() };
            _adminActions.Enqueue(action);
            try
            {
                if (!action.Tcs.Task.Wait(TimeSpan.FromSeconds(8)))
                    throw new TimeoutException($"{what}超时：服务端主循环繁忙，请稍后再试");
            }
            catch (AggregateException ae) when (ae.InnerException != null)
            {
                throw ae.InnerException;
            }
            return (T)action.Tcs.Task.Result!;
        }

        /// <summary>主线程每帧执行后台投递的操作</summary>
        private static void ProcessAdminActions()
        {
            while (_adminActions.TryDequeue(out var action))
            {
                try { action.Tcs.TrySetResult(action.Work()); }
                catch (Exception ex) { action.Tcs.TrySetException(ex); }
            }
        }

        /// <summary>仅测试用开关：环境变量 ZIRCON_BOTTEST=1 才开放“模拟真人上线/下线”后台入口，生产默认关闭</summary>
        public static bool IsTestMode => Environment.GetEnvironmentVariable("ZIRCON_BOTTEST") == "1";

        /// <summary>当前在线的假人（给后台页面展示用）</summary>
        public static List<BotEntry> Bots
        {
            get { lock (Sync) { return Entries.ToList(); } }
        }

        public static int OnlineCount
        {
            get { lock (Sync) { return Entries.Count(x => x.Player != null && x.Player.Character != null); } }
        }

        /// <summary>后台列表用的假人摘要（含被后台下线、记录保留的离线假人）</summary>
        public class BotSummary
        {
            public string Name = "";
            public string Email = "";
            public bool Online;
            public bool IsBound;
            public string Owner = "";
            public string Class = "";
            public int Level;
            public int Rebirth;
            public long Power;
            public string State = "";
            public string Map = "";
            public int Kills;
            public long PlayerKills;

            // ---------------- 2.2.1 ----------------
            public long SkillCasts;
            public long NormalAttacks;
            public long PotionDrinks;
            public int EquipmentCount;
            public int DeathCount;
            public string LastDeathTime = "";
            public string TargetType = "无";

            // ---------------- 2.2.2 ----------------
            public string TargetMap = "";
            public string LastTravelTime = "";
            public long LootToday;
            /// <summary>距活动锚点（绑定真人位置）格数；离线/跨图为 -1</summary>
            public int DistToAnchor = -1;

            // ---------------- 2.2.2 I 寻路/脱困 ----------------
            /// <summary>卡住累计次数</summary>
            public int StuckCount;
            /// <summary>最近一次脱困时间（空=未脱困过）</summary>
            public string LastEscapeTime = "";

            // ---------------- 2.2.2 P 自动精炼 ----------------
            public string WeaponName = "";
            public string WeaponGrowth = "";
            public string WeaponRefine = "";
            public string LastForge = "";

            // ---------------- 2.2.2 Q 常驻 buff / R 死战 ----------------
            public string BuffText = "无";
            public string ModeText = "巡猎";
            /// <summary>当前攻击技能（仅攻击型）</summary>
            public string AttackSkill = "";
        }

        /// <summary>基础假人放出进度文案（x/N 或 N/N 完成）；无待放批次返回空串。</summary>
        public static string StartupProgressText
        {
            get { lock (Sync) { return _startupPlanTotal <= 0 ? "" : $"{_startupSpawned}/{_startupPlanTotal}{(_startupSpawned >= _startupPlanTotal ? " 完成" : "")}"; } }
        }

        private static string[] WeaponSummary(BotEntry e, PlayerObject? p)
        {
            if (p == null) return new[] { "", "", "", "" };
            var w = p.Equipment[(int)EquipmentSlot.Weapon];
            if (w?.Info == null) return new[] { "", "", "", "" };
            int threshold = Globals.WeaponExperienceList.Count > w.Level ? (int)Globals.WeaponExperienceList[w.Level] : 0;
            int growthExp = (int)Math.Floor(w.Experience);
            string growth = threshold > 0 ? $"{growthExp}/{threshold}(+{w.Level})" : $"+{w.Level}";
            string refine = $"+{w.Level}";
            string last = e.LastForgeTime == null ? e.LastForgeResult : $"{e.LastForgeResult} @{e.LastForgeTime.Value:HH:mm:ss}";
            return new[] { w.Info.ItemName, growth, refine, last };
        }

        private static string BuffText(BotEntry e, PlayerObject? p)
        {
            if (p == null) return "无";
            var parts = new List<string>();
            var shield = p.Buffs.FirstOrDefault(x => x.Type == BuffType.MagicShield);
            if (shield != null) parts.Add($"盾 {(int)shield.RemainingTime.TotalSeconds}s");
            var aura = p.Buffs.FirstOrDefault(x => x.Type == BuffType.CelestialLight);
            if (aura != null) parts.Add($"环 {(int)aura.RemainingTime.TotalSeconds}s");
            return parts.Count == 0 ? "无" : string.Join(" / ", parts);
        }

        private static string ModeText(BotEntry e)
        {
            switch (e.CombatMode)
            {
                case "Vengeance":
                    return e.VengeanceTarget != null ? $"死战({e.VengeanceTarget.Name} {Secs(e.VengeanceSince)}s)" : "死战";
                case "SafeWait":
                    return $"守候 {Secs(e.SafeWaitSince)}s";
                case "Cooldown":
                    return "冷却";
                default:
                    return "巡猎";
            }
        }

        private static int Secs(DateTime? t) => t == null ? 0 : (int)(SEnvir.Now - t.Value).TotalSeconds;

        /// <summary>列出全部假人：在线运行时条目 + 持久化里保留的离线假人。</summary>
        public static List<BotSummary> ListAll()
        {
            var result = new List<BotSummary>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            lock (Sync)
            {
                foreach (var e in Entries)
                {
                    var p = e.Player;
                    var ws = WeaponSummary(e, p);
                    result.Add(new BotSummary
                    {
                        Name = e.Name,
                        Email = e.IsBound ? e.BindingKey ?? "" : $"bot{(e.Slot + 1):D2}@zircon.local",
                        Online = p?.Character != null,
                        IsBound = e.IsBound,
                        Owner = e.OwnerCharName,
                        Class = p != null ? BotsModelClassName(p.Class) : e.Class.ToString(),
                        Level = p?.Character?.Level ?? e.SpawnLevel,
                        Rebirth = p?.Character?.Rebirth ?? 0,
                        Power = e.Power,
                        State = e.State,
                        Map = p?.CurrentMap?.Info.Description ?? "",
                        Kills = (int)e.Kills,
                        PlayerKills = e.PlayerKills,
                        SkillCasts = e.SkillCasts,
                        NormalAttacks = e.NormalAttacks,
                        PotionDrinks = e.PotionDrinks,
                        EquipmentCount = p == null ? 0 : CountEquipment(p),
                        DeathCount = e.DeathCount,
                        LastDeathTime = e.LastDeathTime == null ? "" : e.LastDeathTime.Value.ToString("MM-dd HH:mm:ss"),
                        TargetType = e.TargetType,
                        TargetMap = e.TargetMapName,
                        LastTravelTime = e.LastTravelTime == null ? "" : e.LastTravelTime.Value.ToString("MM-dd HH:mm:ss"),
                        LootToday = e.LootCountToday,
                        DistToAnchor = p != null && p.CurrentMap != null && p.CurrentMap == e.Player?.CurrentMap
                            ? Functions.Distance(p.CurrentLocation, e.Home)
                            : -1,
                        StuckCount = e.StuckCount,
                        LastEscapeTime = e.LastEscapeTime == null ? "" : e.LastEscapeTime.Value.ToString("MM-dd HH:mm:ss"),
                        WeaponName = ws[0],
                        WeaponGrowth = ws[1],
                        WeaponRefine = ws[2],
                        LastForge = ws[3],
                        BuffText = BuffText(e, p),
                        ModeText = ModeText(e),
                        AttackSkill = e.CurrentAttackSkill
                    });
                    seen.Add(e.Name);
                }

                // 离线基础假人
                foreach (var kv in _names.Base)
                {
                    if (seen.Contains(kv.Value)) continue;
                    var ch = FindCharacterByName(kv.Value);
                    result.Add(new BotSummary
                    {
                        Name = kv.Value,
                        Email = $"bot{kv.Key}@zircon.local",
                        Online = false,
                        Class = ch != null ? BotsModelClassName(ch.Class) : "-",
                        Level = ch?.Level ?? 0,
                        Rebirth = ch?.Rebirth ?? 0,
                        State = "离线（可再上线）"
                    });
                    seen.Add(kv.Value);
                }

                // 离线绑定假人
                foreach (var kv in _bindings)
                {
                    var parts = kv.Key.Split('|');
                    foreach (var rec in kv.Value)
                    {
                        if (seen.Contains(rec.Name)) continue;
                        var ch = FindCharacterByName(rec.Name);
                        result.Add(new BotSummary
                        {
                            Name = rec.Name,
                            Email = rec.Email,
                            Online = false,
                            IsBound = true,
                            Owner = parts.Length > 1 ? parts[1] : "",
                            Class = ch != null ? BotsModelClassName(ch.Class) : rec.Class,
                            Level = ch?.Level ?? rec.Level,
                            Rebirth = ch?.Rebirth ?? rec.Rebirth,
                            State = "离线（主人下线带走）"
                        });
                        seen.Add(rec.Name);
                    }
                }
            }

            return result;
        }

        #region 配置读写

        private static BotConfig LoadOrCreate()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var cfg = JsonSerializer.Deserialize<BotConfig>(File.ReadAllText(FilePath), JsonOptions);
                    if (cfg != null) return Normalize(cfg);
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 读取 {FilePath} 失败，改用默认配置：{ex.Message}");
            }

            var def = Normalize(new BotConfig());
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(def, JsonOptions));
                SEnvir.Log($"[BOT] 已生成默认配置：{FilePath}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 写默认配置失败：{ex.Message}");
            }
            return def;
        }

        private static BotConfig Normalize(BotConfig cfg)
        {
            if (cfg.Count < 0) cfg.Count = 0;
            if (cfg.Count > 50) cfg.Count = 50;
            if (cfg.Level < 1) cfg.Level = 1;
            if (cfg.WanderRadius < 4) cfg.WanderRadius = 4;
            if (cfg.MaxTargetDistance < 1) cfg.MaxTargetDistance = 1;
            if (cfg.ReviveDelaySeconds < 1) cfg.ReviveDelaySeconds = 1;
            if (cfg.LootRadius < 1) cfg.LootRadius = 1;
            if (cfg.LootRadius > 12) cfg.LootRadius = 12;
            if (cfg.PvPMaxLevelGap < 0) cfg.PvPMaxLevelGap = 0;
            if (cfg.PvPMaxLevelGap > 100) cfg.PvPMaxLevelGap = 100;
            if (cfg.ChatIntervalSeconds < 30) cfg.ChatIntervalSeconds = 30;

            // 2.2 新字段兜底
            if (cfg.MinTargetPlayerLevel < 0) cfg.MinTargetPlayerLevel = 0;
            if (cfg.MinTargetPlayerLevel > 200) cfg.MinTargetPlayerLevel = 200;
            if (cfg.PlayerSpawnDelaySeconds < 0) cfg.PlayerSpawnDelaySeconds = 0;
            if (cfg.PlayerSpawnDelaySeconds > 600) cfg.PlayerSpawnDelaySeconds = 600;
            if (cfg.BotsPerPlayer < 0) cfg.BotsPerPlayer = 0;
            if (cfg.BotsPerPlayer > 20) cfg.BotsPerPlayer = 20;
            if (cfg.LevelRange < 0) cfg.LevelRange = 0;
            if (cfg.LevelRange > 30) cfg.LevelRange = 30;
            if (cfg.RetaliationWindowSeconds < 1) cfg.RetaliationWindowSeconds = 1;
            if (cfg.RetaliationWindowSeconds > 300) cfg.RetaliationWindowSeconds = 300;

            // 2.2.1 职业战斗字段兜底
            cfg.ManaPotionThresholdPct = Math.Clamp(cfg.ManaPotionThresholdPct, 0, 100);
            cfg.HealThresholdPct = Math.Clamp(cfg.HealThresholdPct, 0, 100);
            cfg.WizardKiteDistance = Math.Clamp(cfg.WizardKiteDistance, 0, 5);
            cfg.RangedCastRange = Math.Clamp(cfg.RangedCastRange, 1, 10);
            cfg.StuckTimeoutSeconds = Math.Clamp(cfg.StuckTimeoutSeconds, 1, 60);
            cfg.PotionGrantCount = Math.Clamp(cfg.PotionGrantCount, 0, 200);
            // 2.2.2 A′：活动/回防半径 1..200；老配置旧值（如 10）原样读入，不强制改写
            cfg.FollowRadiusMax = 200;
            cfg.FollowRadius = Math.Clamp(cfg.FollowRadius, 1, 200);

            // 2.2.2 自动传送 / 拾取归属字段兜底
            cfg.TravelIdleSeconds = Math.Clamp(cfg.TravelIdleSeconds, 5, 600);
            cfg.TravelReturnIdleSeconds = Math.Clamp(cfg.TravelReturnIdleSeconds, 5, 600);
            cfg.TravelLevelRange = Math.Clamp(cfg.TravelLevelRange, 0, 20);
            cfg.InitialRareRate = Math.Clamp(cfg.InitialRareRate, 0, 100);
            // 2.2.2 I 寻路/脱困字段兜底
            cfg.PathBudgetNodes = Math.Clamp(cfg.PathBudgetNodes, 50, 4000);
            cfg.PathCacheSeconds = Math.Clamp(cfg.PathCacheSeconds, 1, 10);
            cfg.PathThrottleMs = Math.Clamp(cfg.PathThrottleMs, 100, 2000);
            cfg.ChaseTimeoutSeconds = Math.Clamp(cfg.ChaseTimeoutSeconds, 3, 120);
            cfg.EscapeDebounceSeconds = Math.Clamp(cfg.EscapeDebounceSeconds, 1, 30);
            // 2.2.2 J 容量上限兜底
            cfg.MaxBotCount = Math.Clamp(cfg.MaxBotCount, 1, 200);
            // 2.2.2 F 跑步：布尔字段缺省按声明默认值（RunEnabled=true / RunChaseOnly=true），无需钳位
            // 2.2.3 绑定假人等级下限：1..服务端等级上限
            cfg.BoundMinLevel = Math.Clamp(cfg.BoundMinLevel, 1,
                global::Server.Envir.Config.MaxLevel <= 0 ? 200 : global::Server.Envir.Config.MaxLevel);

            cfg.Classes ??= new List<string>();
            cfg.Classes = cfg.Classes
                .Where(x => x != null)
                .Select(x => x.Trim())
                .Where(x => x == "Warrior" || x == "Wizard" || x == "Taoist" || x == "Assassin")
                .Distinct()
                .ToList();
            if (cfg.Classes.Count == 0) cfg.Classes.Add("Warrior");
            cfg.ChatLines ??= new List<string>();
            return cfg;
        }

        /// <summary>保存配置（旧文件按时间备份）；仅当生成参数变化时才重建假人（3.0.0.96）</summary>
        public static string Save(BotConfig cfg)
        {
            try { return AdminExec("后台保存假人配置", () => SaveCore(cfg)); }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 保存配置失败：{ex.Message}");
                return "";
            }
        }

        private static string SaveCore(BotConfig cfg)
        {
            string backup = "";

            // 3.0.0.96：磁盘 I/O 全部移到锁外，避免后台保存时阻塞主线程 Update
            try
            {
                if (File.Exists(FilePath))
                {
                    string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                    backup = Path.Combine(Path.GetDirectoryName(FilePath)!, $"BotConfig {stamp}.json.bak");
                    int idx = 1;
                    while (File.Exists(backup))
                        backup = Path.Combine(Path.GetDirectoryName(FilePath)!, $"BotConfig {stamp} ({idx++}).json.bak");
                    File.Copy(FilePath, backup);
                    TrimConfigBackups();
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 备份旧配置失败：{ex.Message}");
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(cfg, JsonOptions));
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 写 BotConfig.json 失败：{ex.Message}"); }

            BotConfig? before;
            lock (Sync)
            {
                before = _config;
                _config = Normalize(cfg);
            }

            // 3.0.0.96：只改聊天/掉率这类参数时不再全量踢人重建（原来改任何一项都会让假人整批消失重上）
            if (before == null || GenerationChanged(before, _config)) Rebuild();
            return backup;
        }

        /// <summary>3.0.0.96：配置备份只保留最近 20 份，避免反复保存堆积小文件</summary>
        private static void TrimConfigBackups()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath)!;
                var files = new DirectoryInfo(dir).GetFiles("BotConfig *.json.bak");
                if (files.Length <= 20) return;
                foreach (var f in files.OrderByDescending(x => x.LastWriteTimeUtc).Skip(20))
                {
                    try { f.Delete(); } catch (Exception ex) { SEnvir.Log($"[BOT] 删除旧配置备份 {f.Name} 失败：{ex.Message}"); }
                }
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 清理配置备份失败：{ex.Message}"); }
        }

        /// <summary>3.0.0.96：影响假人生成结果的字段是否变化（决定要不要 Rebuild）</summary>
        private static bool GenerationChanged(BotConfig a, BotConfig b)
        {
            if (a.Enabled != b.Enabled) return true;
            if (a.Count != b.Count) return true;
            if (a.Level != b.Level) return true;
            if (a.BotsPerPlayer != b.BotsPerPlayer) return true;
            if (a.BoundMinLevel != b.BoundMinLevel) return true;
            if (!string.Equals(a.MapName ?? "", b.MapName ?? "", StringComparison.Ordinal)) return true;
            if (a.BaseBotSpawnIntervalSeconds != b.BaseBotSpawnIntervalSeconds) return true;
            if (a.BaseBotSpawnRandomOrder != b.BaseBotSpawnRandomOrder) return true;
            string ca = string.Join(",", a.Classes ?? new List<string>());
            string cb = string.Join(",", b.Classes ?? new List<string>());
            return !string.Equals(ca, cb, StringComparison.Ordinal);
        }

        /// <summary>仅把当前配置写回 BotConfig.json，不触发重建（删除假人后数量同步用）。</summary>
        private static void PersistConfigFile()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Config, JsonOptions));
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 写回 BotConfig.json 失败：{ex.Message}"); }
        }

        #endregion

        #region 名字 / 绑定持久化

        private class BotNamesFile
        {
            public Dictionary<string, string> Base = new();
            public Dictionary<string, string> Bound = new();
            public List<string> Offline = new();
            public int BoundSeq;
        }

        private class PendingHuman
        {
            public string Key = "";
            public PlayerObject? Human;
            public DateTime Due;
            public int Level;
            public string OwnerEmail = "";
            public string OwnerCharName = "";
            public MapInfo? Map;
        }

        /// <summary>2.2 中文传奇风昵称池（36 个，全局不重复分配）</summary>
        private static readonly string[] NamePool =
        {
            "刀锋依旧", "孤影随风", "半城烟沙", "剑指苍穹", "血战八方", "踏雪寻梅",
            "天涯浪子", "醉卧沙场", "傲视群雄", "乱世枭雄", "烟雨平生", "冷月孤星",
            "烽火连城", "笑傲江湖", "逐鹿中原", "一剑倾城", "狂刀问天", "御风而行",
            "墨染青衫", "血染风华", "纵横四海", "九天惊雷", "孤帆远影", "霜刃初开",
            "夜雨闻铃", "策马江湖", "剑胆琴心", "风云再起", "苍狼啸月", "清水芙蓉",
            "烈火金刚", "幽冥鬼影", "北冥飞雪", "南斗长生", "西江月影", "东城浪子",
            // 2.2.6（20261210 清单第 8 项）：原池只有 36 个，基础+绑定假人一多就用尽，
            // 兜底发“侠客01/侠客02…”这类假名。这里把池补到 76 个，够基础 6 + 绑定 ~40 用。
            "千山暮雪", "独钓寒江", "长风万里", "碧海潮生", "铁马冰河", "青衫仗剑",
            "月下独酌", "倚楼听雨", "苍山负雪", "烛影摇红", "流云追月", "落霞孤鹜",
            "秋水长天", "孤舟蓑笠", "寒江雪柳", "山高水长", "云淡风轻", "一剑霜寒",
            "醉里挑灯", "沙场点兵", "恩怨情仇", "快意恩仇", "江湖夜雨", "桃李春风",
            "白露横江", "清风徐来", "水波不兴", "举杯邀月", "对影三人", "银鞍照马",
            "飒沓流星", "十步一人", "千里不留", "事了拂衣", "深藏身名", "闲云野鹤",
            "松间明月", "石上清泉", "竹里馆主", "空谷幽兰"
        };

        private static void LoadState()
        {
            try
            {
                if (File.Exists(NamesFilePath))
                {
                    var names = JsonSerializer.Deserialize<BotNamesFile>(File.ReadAllText(NamesFilePath), JsonOptions);
                    if (names != null)
                    {
                        _names.Base = names.Base ?? new Dictionary<string, string>();
                        _names.Bound = names.Bound ?? new Dictionary<string, string>();
                        _names.Offline = names.Offline ?? new List<string>();
                        _names.BoundSeq = names.BoundSeq;
                    }
                }
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 读取 BotNames.json 失败：{ex.Message}"); }

            try
            {
                if (File.Exists(BindingsFilePath))
                {
                    var bindings = JsonSerializer.Deserialize<Dictionary<string, List<BotBoundRecord>>>(File.ReadAllText(BindingsFilePath), JsonOptions);
                    if (bindings != null)
                    {
                        foreach (var kv in bindings)
                            _bindings[kv.Key] = kv.Value ?? new List<BotBoundRecord>();
                    }
                }
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 读取 BotBindings.json 失败：{ex.Message}"); }
        }

        private static void SaveNames()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(NamesFilePath)!);
                File.WriteAllText(NamesFilePath, JsonSerializer.Serialize(_names, JsonOptions));
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 写 BotNames.json 失败：{ex.Message}"); }
        }

        private static void SaveBindings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(BindingsFilePath)!);
                File.WriteAllText(BindingsFilePath, JsonSerializer.Serialize(_bindings, JsonOptions));
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] 写 BotBindings.json 失败：{ex.Message}"); }
        }

        public static string MakeKey(string email, string charName) => $"{email}|{charName}";

        private static bool NameInUse(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;

            // 数据库里已有角色名（含真人）
            foreach (var ch in SEnvir.CharacterInfoList.Binding)
            {
                if (string.Equals(ch.CharacterName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }

            // 在线玩家 / 在线假人
            foreach (var p in SEnvir.Players)
            {
                if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }

            // 已分配的持久化名字
            if (_names.Base.Values.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) return true;
            if (_names.Bound.Values.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) return true;

            return false;
        }

        /// <summary>从昵称池分配一个全局不重复的名字；池用尽时追加序号后缀兜底。</summary>
        private static string AllocateName(string uid)
        {
            foreach (var poolName in NamePool)
            {
                if (!NameInUse(poolName)) return poolName;
            }

            for (int i = 2; i < 100; i++)
            {
                var candidate = $"侠客{i:D2}";
                if (!NameInUse(candidate)) return candidate;
            }

            return $"侠客{uid}";
        }

        /// <summary>兜底假名判定：正常昵称池里没有以“侠客”开头的名字，出现即池子耗尽留下的假名。</summary>
        private static bool IsPlaceholderName(string? name)
        {
            return !string.IsNullOrWhiteSpace(name) && name!.StartsWith("侠客", StringComparison.Ordinal);
        }

        /// <summary>20261210 清单第 8 项：把历史遗留的“侠客01/侠客02…”迁回真实网名。
        /// 只改 BotNames.json / BotBindings.json；角色真正改名由 SpawnBot 的 GetOrCreateCharacter 迁移逻辑落库。</summary>
        private static void MigratePlaceholderNames()
        {
            int migrated = 0;

            try
            {
                lock (Sync)
                {
                    foreach (var kv in _names.Base.ToList())
                    {
                        if (!IsPlaceholderName(kv.Value)) continue;
                        string old = kv.Value;
                        _names.Base.Remove(kv.Key);
                        string fresh = AllocateName("base" + kv.Key);
                        _names.Base[kv.Key] = fresh;
                        SEnvir.Log($"[BOT] 兜底名迁移（基础）：{kv.Key} {old} -> {fresh}");
                        migrated++;
                    }

                    foreach (var kv in _names.Bound.ToList())
                    {
                        if (!IsPlaceholderName(kv.Value)) continue;
                        string old = kv.Value;
                        _names.Bound.Remove(kv.Key);
                        string fresh = AllocateName(kv.Key);
                        _names.Bound[kv.Key] = fresh;
                        SEnvir.Log($"[BOT] 兜底名迁移（绑定）：{kv.Key} {old} -> {fresh}");
                        migrated++;
                    }

                    if (migrated == 0) return;

                    // 绑定记录里也存了一份 Name，不同步的话下次重启又按记录生成回“侠客NN”
                    foreach (var kv in _bindings.ToList())
                    {
                        foreach (var rec in kv.Value)
                        {
                            if (!IsPlaceholderName(rec.Name)) continue;
                            if (_names.Bound.TryGetValue(rec.Uid, out var fresh) || _names.Base.TryGetValue(rec.Uid, out fresh))
                                rec.Name = fresh;
                        }
                    }

                    SaveNames();
                    SaveBindings();
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 兜底名迁移失败：{ex.Message}");
            }

            if (migrated > 0)
                SEnvir.Log($"[BOT] 兜底名迁移完成：共 {migrated} 个（重启后假人将显示真实网名）");
        }

        private static string GetBaseName(int slot)
        {
            string key = slot.ToString();
            if (_names.Base.TryGetValue(key, out var existing) && !string.IsNullOrWhiteSpace(existing))
                return existing;

            var name = AllocateName($"base{slot}");
            _names.Base[key] = name;
            SaveNames();
            return name;
        }

        #endregion

        #region 启动 / 重建 / 主循环

        /// <summary>启动时调用（服务器读完地图、账号之后）</summary>
        public static void Start()
        {
            try
            {
                LoadState();
                // 20261210 清单第 8 项：先迁掉历史兜底名，再 Rebuild，假人上线就是真实网名
                MigratePlaceholderNames();
                var cfg = Config;
                SEnvir.Log($"[BOT] 诊断：地图 {SEnvir.Maps.Count} 张，安全区 {SEnvir.SafeZoneInfoList.Binding.Count} 个，其中有绑定坐标 {SEnvir.SafeZoneInfoList.Binding.Count(x => x.ValidBindPoints.Count > 0)} 个，账号 {SEnvir.AccountInfoList.Binding.Count} 个，角色 {SEnvir.CharacterInfoList.Binding.Count} 个");
                SEnvir.Log($"[BOT] 配置：启用={cfg.Enabled}，数量={cfg.Count}，等级={cfg.Level}，地图={(string.IsNullOrWhiteSpace(cfg.MapName) ? "自动" : cfg.MapName)}，文件={FilePath}");
                if (cfg.Enabled) Rebuild();
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 启动失败：{ex.Message}");
            }
        }

        /// <summary>按当前配置重建（先踢掉旧的，再按数量补足；被后台“下线”的基础假人保持离线）</summary>
        public static void Rebuild()
        {
            _autoMap = null;

            // 3.0.0.96：锁内只摘账，Destroy（StopGame/Despawn/写日志）移到锁外，避免整段持锁卡住主循环
            List<BotEntry> old;
            lock (Sync)
            {
                old = Entries.ToList();
                Entries.Clear();
                _pending.Clear();
            }
            foreach (var e in old) Destroy(e);

            var cfg = Config;
            if (!cfg.Enabled)
            {
                SEnvir.Log("[BOT] 已关闭，当前没有假人在线");
                return;
            }

            // S：启动窗口只排程、不建人；主线程 ProcessStartupQueue 按间隔逐个放出（避免启动瞬间集中建角色尖峰）
            int interval = Math.Clamp(cfg.BaseBotSpawnIntervalSeconds, 0, 60);
            var slots = new List<int>();
            for (int i = 0; i < cfg.Count; i++)
            {
                string savedName = _names.Base.TryGetValue(i.ToString(), out var n) ? n : null;
                if (savedName != null && _names.Offline.Contains(savedName)) continue; // 后台下线保留
                slots.Add(i);
            }

            if (cfg.BaseBotSpawnRandomOrder)
            {
                for (int i = slots.Count - 1; i > 0; i--)
                {
                    int j = SEnvir.Random.Next(i + 1);
                    (slots[i], slots[j]) = (slots[j], slots[i]);
                }
            }

            // 3.0.0.96：队列构建（含 GetBaseName 写盘）移到锁外，构造完成后再一次性替换
            var plan = new List<StartupSpawnItem>(slots.Count);
            DateTime baseTime = SEnvir.Now;
            MapInfo? baseMap = ResolveMap(cfg.MapName, out _);
            int seq = 0;
            foreach (int slot in slots)
            {
                var cls = ParseClass(cfg.Classes[slot % cfg.Classes.Count]);
                string name = GetBaseName(slot);
                MapInfo? map = ResolveMap(cfg.MapName, out _) ?? baseMap;
                string email = $"bot{slot + 1:D2}@zircon.local";
                plan.Add(new StartupSpawnItem
                {
                    Slot = slot,
                    Uid = $"base{slot}",
                    Email = email,
                    Name = name,
                    Class = cls,
                    Level = cfg.Level,
                    Map = map,
                    PlanIndex = seq + 1,
                    Due = interval <= 0 ? baseTime : baseTime.AddSeconds(interval * seq)
                });
                seq++;
            }

            lock (Sync)
            {
                _startupQueue.Clear();
                foreach (var it in plan) _startupQueue.Enqueue(it);
                _startupPlanTotal = plan.Count;
                _startupSpawned = 0;
                _startupBaseTime = baseTime;
            }

            SEnvir.Log($"[BOT] 已排程 {_startupPlanTotal} 个基础假人逐个放出（间隔 {(interval <= 0 ? "0（一次性全放）" : interval + "s")}，顺序 {(cfg.BaseBotSpawnRandomOrder ? "随机" : "编号")}）");
        }

        /// <summary>每个 Envir 循环调一次（内部自己控频）</summary>
        public static void Update()
        {
            // 3.0.0.96：记录主线程并优先执行后台投递的换装/上下线/删除操作
            _mainThreadId = Environment.CurrentManagedThreadId;
            ProcessAdminActions();

            var cfg = Config;
            if (!cfg.Enabled) return;

            // 3.0.0.91：主循环每帧都会进这里，原来每帧 Entries.ToList() 新建一个 List+数组。
            // 改为复用同一份快照缓冲（只在主线程用），消除每帧固定垃圾。
            lock (Sync)
            {
                _updateSnapshot.Clear();
                _updateSnapshot.AddRange(Entries);
            }

            foreach (var b in _updateSnapshot)
            {
                try
                {
                    var p = b.Player;
                    if (p == null) continue;

                    // 让这张假连接一直“有活动”，不会被心跳超时踢掉
                    b.Connection?.UpdateTimeOut();

                    if (p.Character == null) continue;

                    if (SEnvir.Now < b.NextAction) continue;
                    b.NextAction = SEnvir.Now.AddMilliseconds(600 + SEnvir.Random.Next(200));

                    // 3.0.0.94 溯源：分段统计假人 AI 的托管分配，定位 8MB/s 的真实来源
                    long a0 = GC.GetTotalAllocatedBytes(false);
                    Think(b);
                    _allocThink += GC.GetTotalAllocatedBytes(false) - a0;
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[BOT] {b.Name} 运行异常：{ex.Message}");
                }
            }

            // 测试真人假连接同样刷新超时，避免被心跳看门狗提前踢掉
            lock (Sync)
            {
                foreach (var th in _testHumans)
                {
                    try { th.CombatTime = SEnvir.Now; th.Connection?.UpdateTimeOut(); } catch { }
                }
            }

            ProcessPending();
            ProcessBatchQueue();
            ProcessStartupQueue();

            if (SEnvir.Now >= _nextReconcile)
            {
                _nextReconcile = SEnvir.Now.AddSeconds(5);
                Reconcile();
            }

            if (SEnvir.Now >= _nextLog)
            {
                _nextLog = SEnvir.Now.AddMinutes(10);

                foreach (var e in Entries)
                {
                    if (e.Player == null || e.Player.Character == null) continue;
                    e.Power = ComputePower(e.Player);
                }

                SEnvir.Log($"[BOT] 在线 {OnlineCount} 个，累计击杀 {Entries.Sum(x => x.Kills)}（PK {Entries.Sum(x => x.PlayerKills)}）；" +
                           string.Join("，", Entries.Select(x => x.Player == null
                               ? x.Name + " 无"
                               : $"{x.Name} lv{x.Player.Level} 转生{x.Player.Character.Rebirth} 战力{x.Power} 装备{CountEquipment(x.Player)}件 {x.State} {x.Player.CurrentLocation.X},{x.Player.CurrentLocation.Y}")));
            }

            // 2.2.1：每 60s 汇总一次技能施法 / 平砍 / 喝药计数，用于自测核对"法师平砍≈0"
            if (SEnvir.Now >= _nextStat)
            {
                _nextStat = SEnvir.Now.AddSeconds(60);
                foreach (var e in Entries)
                {
                    if (e.Player == null || e.Player.Character == null) continue;
                    SEnvir.Log($"[BOT-STAT] {e.Name}({BotsModelClassName(e.Player.Class)}) 技能={e.SkillCasts} 平砍={e.NormalAttacks} 喝药={e.PotionDrinks}");
                }
            }

            // 3.0.0.91：每 5 分钟一条内存/分配快照，供优化前后对比（假人数、RSS、托管堆、GC 次数、分配速率）
            if (SEnvir.Now >= _nextMem)
            {
                _nextMem = SEnvir.Now.AddMinutes(5);
                try
                {
                    long rss = 0;
                    try
                    {
                        using var proc = System.Diagnostics.Process.GetCurrentProcess();
                        rss = proc.WorkingSet64;
                    }
                    catch { }

                    long heap = GC.GetTotalMemory(false);
                    long alloc = GC.GetTotalAllocatedBytes(false);
                    long deltaAlloc = _lastAllocBytes > 0 && alloc >= _lastAllocBytes ? alloc - _lastAllocBytes : 0;
                    _lastAllocBytes = alloc;

                    int total = 0;
                    int online = 0;
                    lock (Sync)
                    {
                        total = Entries.Count;
                        foreach (var e in Entries)
                        {
                            if (e.Player?.Character != null) online++;
                        }
                    }

                    // 3.0.0.94：附本周期假人 AI 各段分配（Think 内 / 选怪 / 接战），用于定位分配热点
                    long aThink = _allocThink, aFind = _allocFindTarget, aEngage = _allocEngage;
                    _allocThink = 0; _allocFindTarget = 0; _allocEngage = 0;

                    // 3.0.0.95：内存构成快照（已加载地图数/总格数、在线角色、连接），判断堆增长是地图还是假人本体
                    int mapCount = 0; long cellCount = 0;
                    try
                    {
                        foreach (var kv in SEnvir.Maps)
                        {
                            mapCount++;
                            var m = kv.Value;
                            if (m != null) cellCount += (long)m.Width * m.Height;
                        }
                    }
                    catch { }
                    int playerObjs = SEnvir.Players?.Count ?? 0;

                    SEnvir.Log($"[BOT-MEM] 记录={total} 在线={online} 进程RSS={rss / 1048576}MB 托管堆={heap / 1048576}MB 5分钟分配={deltaAlloc / 1048576}MB 累计分配={alloc / 1048576}MB Gen0={GC.CollectionCount(0)} Gen1={GC.CollectionCount(1)} Gen2={GC.CollectionCount(2)} 连接={SEnvir.Connections.Count} 图={mapCount}张/{cellCount / 10000}万格 角色={playerObjs} 分段[Think={aThink / 1048576}M 选怪={aFind / 1048576}M 接战={aEngage / 1048576}M 其它={(aThink - aFind - aEngage) / 1048576}M]");
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[BOT-MEM] 采样失败：{ex.Message}");
                }
            }
        }

        /// <summary>掉线/失败的补位（只补基础假人；绑定假人由真人上线流程恢复）</summary>
        private static void Reconcile()
        {
            var cfg = Config;
            if (!cfg.Enabled) return;

            List<BotEntry> dead;
            lock (Sync) dead = Entries.Where(x => x.Player == null || x.Player.Character == null).ToList();

            foreach (var e in dead)
            {
                lock (Sync) Entries.Remove(e);
                Destroy(e);
            }

            int aliveBase;
            lock (Sync) aliveBase = Entries.Count(x => !x.IsBound);

            // 启动逐个放出队列未排空前，补位循环不抢先建人，避免与队列重复上线
            int pending;
            lock (Sync) pending = _startupQueue.Count;
            if (pending > 0) return;

            // 2.2.5：补位按“槽位是否在线”判断，不再拿在线数量当槽位下标。
            // 旧逻辑 for(i=aliveBase;i<Count;i++) 在乱序放出（BaseBotSpawnRandomOrder）时会重复补已在线槽位。
            for (int i = 0; i < cfg.Count; i++)
            {
                string savedName2 = _names.Base.TryGetValue(i.ToString(), out var n2) ? n2 : null;
                if (savedName2 != null && _names.Offline.Contains(savedName2)) continue;

                bool slotOnline;
                lock (Sync) slotOnline = Entries.Any(x => !x.IsBound && x.Slot == i);
                if (slotOnline) continue;

                if (aliveBase >= cfg.Count) return;
                SpawnSlot(i);
                aliveBase++;
            }
        }

        #endregion

        #region 真人上线 / 下线 / 受击（2.2 动态匹配）

        /// <summary>真人进入游戏后调用：延迟在其身边刷新绑定假人；重登时按持久化绑定恢复同名同装备。</summary>
        public static void OnHumanEnter(PlayerObject human)
        {
            if (human?.Character == null) return;
            var cfg = Config;
            var account = human.Character.Account;
            string email = account?.EMailAddress ?? "";
            string charName = human.Character.CharacterName ?? "";
            string key = MakeKey(email, charName);

            lock (Sync)
            {
                if (Entries.Any(e => e.BindingKey == key)) return;
                if (_pending.Any(p => p.Key == key)) return;

                if (_bindings.TryGetValue(key, out var records) && records.Count > 0)
                {
                    // 重登恢复：同名、同职业、同等级、装备在角色身上
                    foreach (var rec in records)
                    {
                        try { SpawnBound(rec, human, human.CurrentMap?.Info); }
                        catch (Exception ex) { SEnvir.Log($"[BOT] 恢复绑定假人 {rec.Name} 失败：{ex.Message}"); }
                    }
                    foreach (var e in Entries.Where(x => x.BindingKey == key))
                        e.Owner = human;
                    // 3.0.0.106：等级/转生同步后回写档案，重启后离线列表也能显示真人当前转生数
                    SaveBindings();
                    SEnvir.Log($"[BOT] 真人重登 {key}，恢复 {records.Count} 个绑定假人");
                    return;
                }

                if (!cfg.Enabled || cfg.BotsPerPlayer <= 0) return;

                _pending.Add(new PendingHuman
                {
                    Key = key,
                    Human = human,
                    Due = SEnvir.Now.AddSeconds(cfg.PlayerSpawnDelaySeconds),
                    Level = human.Level,
                    OwnerEmail = email,
                    OwnerCharName = charName,
                    Map = human.CurrentMap?.Info
                });
                SEnvir.Log($"[BOT] 真人上线 {key}，{cfg.PlayerSpawnDelaySeconds}s 后匹配 {cfg.BotsPerPlayer} 个假人");
            }
        }

        /// <summary>真人下线：其绑定假人一起下线（记录保留，重登后恢复）。</summary>
        public static void OnHumanLeave(PlayerObject human)
        {
            if (human?.Character == null) return;
            var account = human.Character.Account;
            string email = account?.EMailAddress ?? "";
            string charName = human.Character.CharacterName ?? "";
            string key = MakeKey(email, charName);

            // 3.0.0.96：锁内只摘账，Destroy 移到锁外（真人下线不再持锁做 StopGame/Despawn）
            List<BotEntry> bound;
            lock (Sync)
            {
                _pending.RemoveAll(x => x.Key == key);
                bound = Entries.Where(e => e.BindingKey == key).ToList();
                foreach (var e in bound) Entries.Remove(e);
            }
            foreach (var e in bound) Destroy(e);
            if (bound.Count > 0)
            {
                // 3.0.0.106：下线时把假人最终等级/转生回写档案
                SaveBindings();
                SEnvir.Log($"[BOT] 真人下线 {key}，带走 {bound.Count} 个绑定假人");
            }
        }

        /// <summary>假人不背刑事状态：清掉褐名（Brown）与 PK 点缓冲，并把名字颜色算回白名。</summary>
        private static void ClearCriminalState(PlayerObject p)
        {
            if (p == null) return;
            try
            {
                bool dirty = false;

                if (p.Stats[Stat.Brown] > 0)
                {
                    p.BuffRemove(BuffType.Brown);
                    dirty = true;
                }

                if (p.Stats[Stat.PKPoint] > 0)
                {
                    p.BuffRemove(BuffType.PKPoint);
                    dirty = true;
                }

                if (dirty)
                {
                    p.ProcessNameColour();
                    p.RefreshStats();
                    SEnvir.Log($"[BOT] {p.Name} 清理褐名/PK 点残留，名字颜色恢复白名");
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 清理刑事状态失败：{ex.Message}");
            }
        }

        /// <summary>假人被真人先攻击：记录反击关系；2.2.2 R 起进入死战模式（覆盖三十秒反击窗主导）。</summary>
        public static void NotifyAttacked(PlayerObject bot, PlayerObject attacker)
        {
            if (bot == null || attacker == null) return;
            lock (Sync)
            {
                var e = Entries.FirstOrDefault(x => x.Player == bot);
                if (e == null) return;
                e.Retaliation[attacker] = SEnvir.Now.AddSeconds(Config.RetaliationWindowSeconds);

                // 3.0.0.97：被人打就先切攻击模式，否则 Peace 下 CanAttackTarget 会把自己的还手也拦掉
                if (bot.AttackMode != AttackMode.All) bot.AttackMode = AttackMode.All;

                // 立即反击：把下次选目标的时间清零，下一个 tick 就重新选目标（原来最多要等 1 秒才反应）
                e.NextTargetCheck = DateTime.MinValue;
                e.CachedPath = null;

                // 同时把"下一次行动"也清零：假人原本有 600~800ms 的行动节流，不清就要等一拍才动
                e.NextAction = DateTime.MinValue;

                if (!Config.VengeanceEnabled) return;
                e.CombatMode = "Vengeance";
                e.VengeanceTarget = attacker;
                e.VengeanceSince = SEnvir.Now;
                e.SafeWaitSince = null;
                e.CooldownUntil = null;
                e.PendingTargets.RemoveAll(x => x == attacker);
                string color = IsRedName(attacker) ? "红名" : IsYellowName(attacker) ? "黄名" : "白名";
                SEnvir.Log($"[BOT] {e.Name} 遭到 {color}玩家 {attacker.Name} 攻击 → 死战模式（放弃怪物目标）");
            }
        }

        private static void ProcessPending()
        {
            List<PendingHuman> due;
            lock (Sync)
            {
                due = _pending.Where(p => SEnvir.Now >= p.Due).ToList();
                foreach (var d in due) _pending.Remove(d);
            }

            var cfg = Config;
            foreach (var p in due)
            {
                try
                {
                    var human = p.Human;
                    // 快照兜底：等待期间真人若已掉线，仍按记录的地图/等级生成绑定假人
                    var mapInfo = p.Map ?? human?.CurrentMap?.Info;
                    if (mapInfo == null) continue;

                    var records = new List<BotBoundRecord>();

                    for (int i = 0; i < cfg.BotsPerPlayer; i++)
                    {
                        int level = ClampLevel(p.Level + SEnvir.Random.Next(-cfg.LevelRange, cfg.LevelRange + 1));
                        var rec = CreateBoundRecord(p, i, level);
                        records.Add(rec);
                        SpawnBound(rec, p.Key, p.OwnerEmail, p.OwnerCharName, mapInfo);
                    }

                    if (human != null)
                    {
                        foreach (var e in Entries.Where(x => x.BindingKey == p.Key))
                            e.Owner = human;
                    }

                    lock (Sync)
                    {
                        _bindings[p.Key] = records;
                        SaveBindings();
                    }
                    SEnvir.Log($"[BOT] {p.Key} 身边刷新 {records.Count} 个绑定假人（等级 {string.Join("/", records.Select(r => r.Level))}）");
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[BOT] 匹配绑定假人失败：{ex.Message}");
                }
            }
        }

        private static int ClampLevel(int level)
        {
            int max = global::Server.Envir.Config.MaxLevel <= 0 ? 200 : global::Server.Envir.Config.MaxLevel;
            return Math.Max(1, Math.Min(max, level));
        }

        private static BotBoundRecord CreateBoundRecord(PendingHuman p, int seq, int level)
        {
            lock (Sync)
            {
                _names.BoundSeq++;
                string email = $"botb{_names.BoundSeq:D3}@zircon.local";
                string uid = $"b{_names.BoundSeq:D3}-{seq}";
                string name = AllocateName(uid);
                var cls = ParseClass(Config.Classes[seq % Config.Classes.Count]);

                var rec = new BotBoundRecord
                {
                    Uid = uid,
                    Email = email,
                    Name = name,
                    Class = cls.ToString(),
                    Level = level
                };
                _names.Bound[uid] = name;
                SaveNames();
                return rec;
            }
        }

        private static void SpawnBound(BotBoundRecord rec, PlayerObject human, MapInfo? mapInfo)
        {
            var ownerEmail = human.Character?.Account?.EMailAddress ?? "";
            var ownerCharName = human.Character?.CharacterName ?? "";
            SpawnBound(rec, MakeKey(ownerEmail, ownerCharName), ownerEmail, ownerCharName, mapInfo);
        }

        private static void SpawnBound(BotBoundRecord rec, string key, string ownerEmail, string ownerCharName, MapInfo? mapInfo)
        {
            var cfg = Config;
            var cls = ParseClass(rec.Class);
            mapInfo ??= ResolveMap(cfg.MapName, out _);
            if (mapInfo == null)
            {
                SEnvir.Log($"[BOT] 绑定假人 {rec.Name} 找不到可用地图，跳过");
                return;
            }

            SpawnBot(rec.Uid, rec.Email, rec.Name, cls, rec.Level, mapInfo, key, ownerEmail, ownerCharName, true);
            // 3.0.0.106：把实际生效的等级/转生次数记进绑定档案，真人不在线时后台也显示同一数值
            var spawned = Entries.FirstOrDefault(x => x.Uid == rec.Uid);
            if (spawned?.Player?.Character != null)
            {
                rec.Level = spawned.Player.Level;
                rec.Rebirth = spawned.Player.Character.Rebirth;
            }
        }

        #endregion

        #region 生成假人

        /// <summary>按槽位生成一个基础假人</summary>
        private static void SpawnSlot(int slot)
        {
            var cfg = Config;
            var cls = ParseClass(cfg.Classes[slot % cfg.Classes.Count]);
            string name = GetBaseName(slot);
            var mapInfo = ResolveMap(cfg.MapName, out _);

            if (mapInfo == null)
            {
                SEnvir.Log($"[BOT] {name} 找不到可用地图（配置的地图名：{cfg.MapName}），跳过");
                return;
            }

            string email = $"bot{slot + 1:D2}@zircon.local";
            SpawnBot($"base{slot}", email, name, cls, cfg.Level, mapInfo, null, "", "", false);
        }

        private static BotEntry? SpawnBot(string uid, string email, string charName, MirClass cls, int level,
            MapInfo mapInfo, string? bindingKey, string ownerEmail, string ownerCharName, bool isBound)
        {
            BotEntry? entry = null;
            // 3.0.0.96：构造中途失败时用于回收假连接与 socket（原来 entry==null 时这两样都泄漏）
            SConnection? connection = null;
            TcpClient? peer = null;

            // 2.2.5 幂等守卫：同一 uid 已在线上就直接跳过。
            // 旧 Reconcile 用“在线基础假人数量”当槽位下标补位，乱序放出时会把已在线槽位（如 slot5/bot06）
            // 再生成一次 → 同一角色两个会话、出生坐标各异、双倍吃 CPU。补位逻辑同时改为按槽位判在线。
            lock (Sync)
            {
                var dup = Entries.FirstOrDefault(e => e.Uid == uid);
                if (dup != null)
                {
                    SEnvir.Log($"[BOT] {charName}({uid}) 已在线上，跳过重复生成");
                    return null;
                }
            }

            try
            {
                var account = GetOrCreateAccount(email, charName);

                // 2.2.2 C：绑定假人上线按当前真人等级 ±LevelRange 重定级（下限 1、上限 MaxLevel）；基础假人沿用配置等级
                // 2.2.3：真人等级过低（如 1 级号）时，假人不再跟着压到 1 级导致打不了本图怪；按 BoundMinLevel 与本图刷怪中位等级兜底
                int targetLevel = level;
                int targetRebirth = -1;   // -1 = 不干预（基础假人沿用自己历史上的转生次数）
                PlayerObject? ownerPlayer = null;
                if (isBound)
                {
                    ownerPlayer = FindOwnerPlayer(ownerCharName);
                    int ownerLevel = ownerPlayer?.Level ?? level;
                    int levelFloor = Math.Max(1, Config.BoundMinLevel);
                    if (mapInfo != null && BuildTravelMapLevels().TryGetValue(mapInfo, out var mapLevels))
                        levelFloor = Math.Max(levelFloor, mapLevels.Median - 2);
                    targetLevel = ClampLevel(Math.Max(ownerLevel + SEnvir.Random.Next(-Config.LevelRange, Config.LevelRange + 1), levelFloor));
                    // 3.0.0.106：转生次数跟随当前绑定的真人。原来只同步等级、从不写 Rebirth，
                    // 所以假人永远是 0 转，后台“转生”列也一直是 0，看起来就像“跟随转生没了”。
                    targetRebirth = ownerPlayer?.Character?.Rebirth ?? 0;
                }

                var character = GetOrCreateCharacter(account, charName, cls, targetLevel, mapInfo, targetRebirth);
                if (character == null) return null;
                if (isBound && character.Rebirth != targetRebirth)
                    SEnvir.Log($"[BOT] {charName} 转生同步：{character.Rebirth} → {targetRebirth}（跟随 {ownerCharName}）");

                // 2.2.1：进 PlayerObject 构造前把按职业+等级应会的技能写进 Character.Magics，
                // 构造函数才会把它们同步进运行时 Magics 字典（技能必须在 ctor 之前就位）。
                EnsureSkills(character, cls, character.Level);

                connection = CreateFakeConnection(out peer);

                connection.Account = account;
                connection.Stage = GameStage.Game;

                SEnvir.Connections.Add(connection);
                SEnvir.IPCount.TryGetValue(connection.IPAddress, out int ipCount);
                SEnvir.IPCount[connection.IPAddress] = ipCount + 1;

                var player = new PlayerObject(character, connection) { IsBot = true };

                // 3.0.0.97：默认和平模式（只打怪）。原来常驻 All，导致范围技能（焰天火雨等按落点随机抓目标、
                // 不看名色）把白名真人连带秒杀。改为状态机：Peace 打怪 → 被真人攻击或选中黄/红名时临时切 All。
                player.AttackMode = AttackMode.Peace;

                entry = new BotEntry
                {
                    Uid = uid,
                    Slot = isBound ? -1 : int.TryParse(uid.Replace("base", ""), out var s) ? s : 0,
                    Name = charName,
                    Player = player,
                    Connection = connection,
                    Peer = peer,
                    BindingKey = bindingKey,
                    OwnerEmail = ownerEmail,
                    OwnerCharName = ownerCharName,
                    IsBound = isBound,
                    Class = cls,
                    SpawnLevel = level,
                    NextAction = SEnvir.Now.AddMilliseconds(800 + SEnvir.Random.Next(600)),
                    NextChat = SEnvir.Now.AddSeconds(Config.ChatIntervalSeconds + SEnvir.Random.Next(Config.ChatIntervalSeconds)),
                    State = "上线中"
                };

                player.StartGame();

                if (player.Character == null || player.CurrentMap == null)
                {
                    SEnvir.Log($"[BOT] {charName} 上线失败（地图 {mapInfo.Description} 出生点不可用）");
                    Destroy(entry);
                    return null;
                }

                entry.Home = player.CurrentLocation;

                // 假人不该带任何刑事状态：清掉历史上累积的褐名 / PK 点缓冲（存量红名假人重启即复原）
                ClearCriminalState(player);
                // 2.2.2 A′：绑定假人锚点 = 真人上线时所在位置（同图时）；基础假人锚点=自身出生点
                if (isBound && ownerPlayer != null && ownerPlayer.CurrentMap != null &&
                    ownerPlayer.CurrentMap == player.CurrentMap)
                {
                    entry.Home = ownerPlayer.CurrentLocation;
                }
                entry.State = "巡逻";

                // 2.1：不再给虚拟攻/血量，改成发真实装备 + 按装备与等级重算属性
                // 3.0.0.63：勾选=按等级挑当前能穿的最强装备；取消勾选=全部等级装备里随机发（含低级装备）
                EnsureGear(player, Config.StarterGear);
                // 2.2.2 C：降级后穿不上的装备卸回背包（不删物品）
                StripInvalidGear(player);
                // 2.2.1：补给药水；道士另补护身符 / 毒瓶（火符、施毒、召唤都要消耗）
                EnsureSupplies(player);
                player.RefreshStats();
                // 2.2.2 D：StartGame 已把空外观的 ObjectPlayer 广播出去了，这里补一次外形更新，
                // 否则新上线的假人在别人屏幕上一直是“光身子”（装装备/卸装只在数据层生效，外观没重发）。
                try { player.SendShapeUpdate(); }
                catch (Exception shapeEx) { SEnvir.Log($"[BOT] {charName} 上线外观刷新失败：{shapeEx.Message}"); }
                player.SetHP(player.Stats[Stat.Health]);
                player.SetMP(player.Stats[Stat.Mana]);
                entry.Power = ComputePower(player);

                // 2.2.2 C：绑定假人等级同步日志（重定级前后对照真人等级与区间）
                if (isBound && ownerPlayer != null)
                {
                    SEnvir.Log($"[BOT] {charName}(lv{level}→lv{player.Level}) 等级同步：真人 {ownerPlayer.Name} lv{ownerPlayer.Level} ±{Config.LevelRange}");
                }

                // 计入等级排行榜（角色没建过排行榜节点时补进去，等级变化时重排）
                EnsureRanking(character);

                lock (Sync) Entries.Add(entry);

                SEnvir.Log($"[BOT] {charName}（{cls} {player.Level}级 转生{player.Character.Rebirth}）已上线：{player.CurrentMap.Info.Description} {player.CurrentLocation.X},{player.CurrentLocation.Y}，模式={player.AttackMode}，战力={entry.Power}，装备={CountEquipment(player)} 件（空槽：{EmptySlots(player)}），DC {player.Stats[Stat.MinDC]}~{player.Stats[Stat.MaxDC]}，AC {player.Stats[Stat.MinAC]}~{player.Stats[Stat.MaxAC]}，HP {player.Stats[Stat.Health]}，排行榜={(SEnvir.Rankings != null && SEnvir.Rankings.Contains(character) ? "已登记" : "未登记")}");

                // 2.2.2 占位修复：行会名/封号按真实包口径记录；假人不挂行会成员关系，无行会时为空串（与真人无行会一致）
                string guildName = player.Character.Account.GuildMember != null ? player.Character.Account.GuildMember.Guild.GuildName : "";
                SEnvir.Log($"[BOT] {charName} 上线 行会名=\"{guildName}\" 封号=\"\"（与真人无行会一致）");

                return entry;
            }
            catch (Exception ex)
            {
                // 3.0.0.120：换成带堆栈的完整异常，定位"生成失败"到底炸在构造哪一步；同角色 60 秒只留一次全量堆栈
                bool logFull;
                lock (Sync)
                {
                    logFull = !SpawnFailLogTime.TryGetValue(charName, out var lastFail)
                              || SEnvir.Now - lastFail > TimeSpan.FromSeconds(60);
                    if (logFull) SpawnFailLogTime[charName] = SEnvir.Now;
                }

                if (logFull)
                    SEnvir.Log($"[BOT] 生成失败 {charName}（{cls} {level}级）：{ex}");
                else
                    SEnvir.Log($"[BOT] 生成失败 {charName}：{ex.Message}");
                if (entry != null)
                {
                    Destroy(entry);
                }
                else if (connection != null)
                {
                    // 3.0.0.96：entry 未建立时回收假连接 / socket / IP 计数。
                    // 注意 SConnection.Disconnect() 内部已负责 Connections.Remove + IPCount--，
                    // 这里绝不能再手工减（重复减会让计数变负），只在"未入列"时跳过减（那时也没加过）。
                    try
                    {
                        if (SEnvir.Connections.Contains(connection))
                            connection.Disconnect();
                        // 未入列时既没加过 IPCount，也不需要 Disconnect（否则会抛"not found"），交给 GC
                    }
                    catch (Exception cleanEx) { SEnvir.Log($"[BOT] {charName} 生成失败时回收假连接异常：{cleanEx.Message}"); }
                    try { peer?.Close(); } catch (Exception peerEx) { SEnvir.Log($"[BOT] {charName} 生成失败时关闭对端 socket 异常：{peerEx.Message}"); }
                }
                return null;
            }
        }

        #endregion

        // ---------------- 2.1 真实战力：发装备 / 捡装备 / 换装备 / 排行榜 ----------------

        /// <summary>假人会自己穿的装备槽（护身符、毒、花、马甲这些玩法向的就不折腾了）</summary>
        private static readonly EquipmentSlot[] GearSlots = new[]
        {
            EquipmentSlot.Weapon, EquipmentSlot.Armour, EquipmentSlot.Helmet, EquipmentSlot.Torch,
            EquipmentSlot.Necklace, EquipmentSlot.BraceletL, EquipmentSlot.BraceletR,
            EquipmentSlot.RingL, EquipmentSlot.RingR, EquipmentSlot.Shoes,
            EquipmentSlot.Shield, EquipmentSlot.Emblem, EquipmentSlot.Fabao,
        };

        /// <summary>按“职业 + 槽位”缓存的候选装备（ItemInfo），只在第一次用到时算一遍</summary>
        private static readonly Dictionary<int, List<ItemInfo>> GearCache = new Dictionary<int, List<ItemInfo>>();

        private static bool IsGearType(ItemType type)
        {
            switch (type)
            {
                case ItemType.Weapon:
                case ItemType.Armour:
                case ItemType.Helmet:
                case ItemType.Torch:
                case ItemType.Fabao:      // 3.0.0.24 起法宝有独立槽位 EquipmentSlot.Fabao（翅膀格旁）
                case ItemType.Necklace:
                case ItemType.Bracelet:
                case ItemType.Ring:
                case ItemType.Shoes:
                case ItemType.Shield:
                case ItemType.Emblem:
                    return true;
            }
            return false;
        }

        private static EquipmentSlot[] SlotsFor(ItemType type)
        {
            switch (type)
            {
                case ItemType.Weapon: return new[] { EquipmentSlot.Weapon };
                case ItemType.Armour: return new[] { EquipmentSlot.Armour };
                case ItemType.Helmet: return new[] { EquipmentSlot.Helmet };
                case ItemType.Torch: return new[] { EquipmentSlot.Torch };
                case ItemType.Fabao: return new[] { EquipmentSlot.Fabao };
                case ItemType.Necklace: return new[] { EquipmentSlot.Necklace };
                case ItemType.Bracelet: return new[] { EquipmentSlot.BraceletL, EquipmentSlot.BraceletR };
                case ItemType.Ring: return new[] { EquipmentSlot.RingL, EquipmentSlot.RingR };
                case ItemType.Shoes: return new[] { EquipmentSlot.Shoes };
                case ItemType.Shield: return new[] { EquipmentSlot.Shield };
                case ItemType.Emblem: return new[] { EquipmentSlot.Emblem };
            }
            return Array.Empty<EquipmentSlot>();
        }

        private static List<ItemInfo> GetGearCandidates(MirClass cls, EquipmentSlot slot)
        {
            int key = ((int)cls << 8) | (int)slot;

            lock (GearCache)
            {
                if (GearCache.TryGetValue(key, out var cached)) return cached;
            }

            var ranked = new List<(ItemInfo Info, int Score)>();

            foreach (ItemInfo info in SEnvir.ItemInfoList.Binding)
            {
                if (info == null) continue;
                if (!Functions.CorrectSlot(info.ItemType, slot)) continue;
                if (!ItemSideRule.MatchesSlot(info, slot)) continue; // 左件不进右槽
                if (info.Price <= 0) continue;

                int score = ScoreStats(info.Stats, cls);
                if (score <= 0)
                {
                    // 火炬本来就没战斗属性，但它决定夜里看不看得见，给个最低分让它也能被发一件
                    if (slot != EquipmentSlot.Torch && slot != EquipmentSlot.Fabao) continue;
                    score = 1;
                }

                ranked.Add((info, score));
            }

            // 取多一些：高分的往往很重，等级低的假人穿不动，得往下翻才能找到合身的
            var list = ranked.OrderByDescending(x => x.Score).Take(150).Select(x => x.Info).ToList();

            lock (GearCache) { GearCache[key] = list; }

            return list;
        }

        /// <summary>
        /// 外观库校验：客户端 PlayerObject.ArmourList / HelmetList 只认固定的 Shape 分组，
        /// 衣服按 Shape/11、头盔按 Shape/10 取库；取不到就回退裸体（M_Hum + ArmourShape 0）。
        /// 刺客只有 0/1/2/3/14 这几组外观，穿了 10~13 组的高阶衣服就会"有装备但光身子"。
        /// </summary>
        private static bool HasBodyAppearance(MirClass cls, EquipmentSlot slot, ItemInfo info)
        {
            if (info == null) return true;

            if (slot == EquipmentSlot.Armour)
            {
                int group = info.Shape / 11;
                // group 5（汉服/婚纱/战袍等）与刺客 group 4 现已接入外观库（复用时装库），不再拦
                if (cls == MirClass.Assassin)
                    return group >= 0 && group <= 5 || group == 14;
                return (group >= 0 && group <= 5) || (group >= 10 && group <= 13) || group == 14;
            }

            if (slot == EquipmentSlot.Helmet)
            {
                int group = info.Shape / 10;
                if (cls == MirClass.Assassin)
                    return group >= 0 && group <= 3;
                return (group >= 0 && group <= 4) || (group >= 10 && group <= 13);
            }

            return true;
        }

        /// <summary>不建物品先粗筛：职业/性别/等级要求/负重/外观，能过再真正创建</summary>
        private static bool CanWearInfo(PlayerObject p, ItemInfo info, EquipmentSlot slot)
        {
            if (info == null) return false;
            if (!Functions.CorrectSlot(info.ItemType, slot)) return false;
            if (!HasBodyAppearance(p.Class, slot, info)) return false;

            switch (p.Class)
            {
                case MirClass.Warrior:
                    if ((info.RequiredClass & RequiredClass.Warrior) != RequiredClass.Warrior) return false;
                    break;
                case MirClass.Wizard:
                    if ((info.RequiredClass & RequiredClass.Wizard) != RequiredClass.Wizard) return false;
                    break;
                case MirClass.Taoist:
                    if ((info.RequiredClass & RequiredClass.Taoist) != RequiredClass.Taoist) return false;
                    break;
                case MirClass.Assassin:
                    if ((info.RequiredClass & RequiredClass.Assassin) != RequiredClass.Assassin) return false;
                    break;
            }

            switch (p.Gender)
            {
                case MirGender.Male:
                    if ((info.RequiredGender & RequiredGender.Male) != RequiredGender.Male) return false;
                    break;
                case MirGender.Female:
                    if ((info.RequiredGender & RequiredGender.Female) != RequiredGender.Female) return false;
                    break;
            }

            switch (info.RequiredType)
            {
                case RequiredType.Level:
                    if (p.Level < info.RequiredAmount && p.Stats[Stat.Rebirth] == 0) return false;
                    break;
                case RequiredType.MaxLevel:
                    if (p.Level > info.RequiredAmount || p.Stats[Stat.Rebirth] > 0) return false;
                    break;
                case RequiredType.RebirthLevel:
                    if (p.Stats[Stat.Rebirth] < info.RequiredAmount) return false;
                    break;
                case RequiredType.MaxRebirthLevel:
                    if (p.Stats[Stat.Rebirth] > info.RequiredAmount) return false;
                    break;
                case RequiredType.CompanionLevel:
                case RequiredType.MaxCompanionLevel:
                    return false; // 假人没有宝宝
            }

            int currentWeight = p.Equipment[(int)slot]?.Info.Weight ?? 0;
            // 法宝已独立成穿戴槽（不再是手持），与武器/火炬/盾分开算
            bool hand = info.ItemType == ItemType.Weapon || info.ItemType == ItemType.Torch
                || info.ItemType == ItemType.Shield;

            if (hand)
            {
                if (p.HandWeight - currentWeight + info.Weight > p.Stats[Stat.HandWeight]) return false;
            }
            else
            {
                if (p.WearWeight - currentWeight + info.Weight > p.Stats[Stat.WearWeight]) return false;
            }

            return true;
        }

        /// <summary>装备分：本职业主属性优先，再看防御/血蓝/准确敏捷（越大越强）</summary>
        private static int ScoreStats(Stats stats, MirClass cls)
        {
            if (stats == null) return 0;

            int main;
            switch (cls)
            {
                case MirClass.Wizard:
                    main = stats[Stat.MaxMC] * 8 + stats[Stat.MinMC] * 4;
                    break;
                case MirClass.Taoist:
                    main = stats[Stat.MaxSC] * 8 + stats[Stat.MinSC] * 4;
                    break;
                default:
                    main = stats[Stat.MaxDC] * 8 + stats[Stat.MinDC] * 4;
                    break;
            }

            return main
                + stats[Stat.MaxAC] * 5 + stats[Stat.MinAC] * 2
                + stats[Stat.MaxMR] * 4 + stats[Stat.MinMR] * 2
                + stats[Stat.Health] / 2 + stats[Stat.Mana] / 4
                + stats[Stat.Accuracy] * 2 + stats[Stat.Agility] * 2;
        }

        private static int ItemScore(UserItem item, MirClass cls)
        {
            if (item == null) return -1;
            return ScoreStats(item.Info.Stats, cls) + ScoreStats(item.Stats, cls);
        }

        /// <summary>战力：本职业主属性 + 防御 + 血蓝 + 准确敏捷 + 等级权重（全按真实属性算，没有假补正）</summary>
        public static long ComputePower(PlayerObject p)
        {
            if (p == null || p.Stats == null) return 0;

            Stats s = p.Stats;
            int main;
            switch (p.Class)
            {
                case MirClass.Wizard:
                    main = s[Stat.MaxMC] * 6 + s[Stat.MinMC] * 3;
                    break;
                case MirClass.Taoist:
                    main = s[Stat.MaxSC] * 6 + s[Stat.MinSC] * 3;
                    break;
                default:
                    main = s[Stat.MaxDC] * 6 + s[Stat.MinDC] * 3;
                    break;
            }

            return main
                + s[Stat.MaxAC] * 4 + s[Stat.MinAC] * 2
                + s[Stat.MaxMR] * 3 + s[Stat.MinMR]
                + s[Stat.Health] / 2 + s[Stat.Mana] / 5
                + s[Stat.Accuracy] * 2 + s[Stat.Agility] * 2
                + p.Level * 10;
        }

        public static int CountEquipment(PlayerObject p)
        {
            if (p == null || p.Equipment == null) return 0;

            int count = 0;
            foreach (var item in p.Equipment)
                if (item != null) count++;
            return count;
        }

        /// <summary>把一件物品塞进背包（没格子就返回 false，调用方决定删还是留）</summary>
        private static bool MoveToBag(PlayerObject p, UserItem item)
        {
            for (int i = 0; i < p.Inventory.Length; i++)
            {
                if (p.Inventory[i] != null) continue;

                p.Inventory[i] = item;
                item.Slot = i;
                item.Character = p.Character;
                return true;
            }

            return false;
        }

        /// <summary>2.2.2 C：把降级后穿不上的已装备物品卸回背包；背包满则留在身上并记日志，不删物品。</summary>
        private static void StripInvalidGear(PlayerObject p)
        {
            try
            {
                foreach (EquipmentSlot slot in GearSlots)
                {
                    int idx = (int)slot;
                    UserItem? item = p.Equipment[idx];
                    if (item == null) continue;
                    if (p.CanWearItem(item, slot) && HasBodyAppearance(p.Class, slot, item.Info)) continue;

                    if (MoveToBag(p, item))
                    {
                        p.Equipment[idx] = null;
                        SEnvir.Log($"[BOT] {p.Name} 卸下穿不上的装备 {item.Info.ItemName}（{slot}），已放回背包");
                    }
                    else
                    {
                        SEnvir.Log($"[BOT] {p.Name} 背包已满，穿不上的装备 {item.Info.ItemName} 暂留身上");
                    }
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 校验穿戴装备失败：{ex.Message}");
            }
        }

        /// <summary>按角色名查找当前在线的真人（绑定假人重定级用）。</summary>
        private static PlayerObject? FindOwnerPlayer(string ownerCharName)
        {
            if (string.IsNullOrEmpty(ownerCharName) || SEnvir.Connections == null) return null;
            return SEnvir.Connections
                .Select(c => c.Player)
                .FirstOrDefault(x => x != null && !x.IsBot &&
                    string.Equals(x.Character?.CharacterName, ownerCharName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>上线发装备：每个槽从“当前等级能穿的最强装备”里挑一件，已经有差不多的就不换；优秀/精英按 InitialRareRate 各独立判定</summary>
        private static void EnsureGear(PlayerObject p, bool strongest = true)
        {
            try
            {
                int rate = Math.Clamp(Config.InitialRareRate, 0, 100);
                int superior = 0, elite = 0, normal = 0;
                var picks = new List<string>();

                // 随机模式（后台取消勾选"按等级挑当前能穿的最强装备"）要覆盖所有等级，
                // 所以候选上限放到 600；按分数取前 N 的截断只用于"最强"模式。
                int candidateLimit = strongest ? 24 : 600;

                foreach (EquipmentSlot slot in GearSlots)
                {
                    int idx = (int)slot;
                    UserItem? current = p.Equipment[idx];
                    // 身上这件如果外观库对不上（穿了也没衣服），当没有装备处理，这次一定换掉
                    bool currentLooksOk = current == null || HasBodyAppearance(p.Class, slot, current.Info);
                    int currentScore = (current == null || !currentLooksOk) ? -1 : ItemScore(current, p.Class);

                    List<(ItemInfo Info, int Score)> upgrades = new List<(ItemInfo, int)>();

                    foreach (ItemInfo info in GetGearCandidates(p.Class, slot))
                    {
                        if (!CanWearInfo(p, info, slot)) continue;

                        int score = ScoreStats(info.Stats, p.Class);
                        if (score <= 0) continue;

                        upgrades.Add((info, score));
                        if (upgrades.Count >= candidateLimit) break; // 最强模式：候选已按分数从高到低，前 24 件足够
                    }

                    if (upgrades.Count == 0) continue;

                    // 候选池：
                    // 最强模式——分数不低于最强那件 55%，最多 12 件；不足 8 件按排名补到 8 件。
                    // 随机模式——全等级全候选直接进池，低等级装备也有机会被抽到。
                    int bestScore = Math.Max(1, upgrades[0].Score);
                    List<(ItemInfo Info, int Score)> pool;
                    if (strongest)
                    {
                        pool = upgrades.Where(x => x.Score * 20 >= bestScore * 11).Take(12).ToList();
                        for (int gi = 0; pool.Count < 8 && gi < upgrades.Count; gi++)
                        {
                            if (!pool.Contains(upgrades[gi])) pool.Add(upgrades[gi]);
                        }
                    }
                    else
                    {
                        pool = new List<(ItemInfo, int)>(upgrades);
                    }
                    if (pool.Count == 0) pool.Add(upgrades[0]);

                    bool better;
                    bool reroll;
                    if (strongest)
                    {
                        // 身上已经穿得好好的，也留 40% 概率重掷（池子够大时），避免整批假人长期同一套
                        better = currentScore < 0 || pool.Any(x => x.Score > currentScore);
                        reroll = current != null && currentLooksOk && pool.Count >= 4 && SEnvir.Random.Next(100) < 40;
                    }
                    else
                    {
                        // 随机模式：没装备/外观不对必发；已有装备给 35% 概率重掷，慢慢换出混杂档次的搭配
                        better = current == null || !currentLooksOk;
                        reroll = current != null && currentLooksOk && SEnvir.Random.Next(100) < 35;
                    }
                    if (!better && !reroll) continue;

                    // 随机模式下池子里混着负重/性别/职业限制不合适的件，抽到穿不上就换一件再试，别整槽留空
                    (ItemInfo Info, int Score) pick = default;
                    UserItem? item = null;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        pick = pool[SEnvir.Random.Next(pool.Count)];

                        item = SEnvir.CreateDropItem(pick.Info, 0);
                        if (item == null) continue;

                        if (p.CanWearItem(item, slot)) break;

                        item.Delete();
                        item = null;
                    }

                    if (item == null) continue;

                    // H：每件独立判定品级。优秀=Superior、精英=Elite（真实枚举）；品级通过极品词条(AddedStats)落地。
                    Rarity grade = Rarity.Common;
                    if (rate > 0)
                    {
                        if (SEnvir.Random.Next(100) < rate)
                        {
                            grade = Rarity.Superior;
                            ItemQuality.Apply(item);
                        }
                        else if (SEnvir.Random.Next(100) < rate)
                        {
                            grade = Rarity.Elite;
                            ItemQuality.Apply(item);
                            ItemQuality.Apply(item); // 精英词条更强，叠两层
                        }
                    }

                    if (grade == Rarity.Superior) superior++;
                    else if (grade == Rarity.Elite) elite++;
                    else normal++;

                    if (current != null)
                    {
                        if (!currentLooksOk)
                            SEnvir.Log($"[BOT] {p.Character?.CharacterName} 换掉没外观的装备 {current.Info.ItemName}（shape={current.Info.Shape}）→ {pick.Info.ItemName}（shape={pick.Info.Shape}）");
                        if (!MoveToBag(p, current)) current.Delete();
                    }

                    item.Character = p.Character;
                    item.Slot = idx + Globals.EquipmentOffSet;
                    p.Equipment[idx] = item;
                    picks.Add($"{slot}={pick.Info.ItemName}");
                }

                int total = superior + elite + normal;
                if (total > 0)
                {
                    SEnvir.Log($"[BOT] {p.Character?.CharacterName} 初始装备 {total} 件：优秀 {superior}、精英 {elite}、普通 {normal}（初始稀有率 {rate}%）→ {string.Join("、", picks)}");
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 发装备失败：{ex.Message}");
            }
        }

        /// <summary>背包里如果有比身上更强的同槽装备，就当场换上（捡完装备调一次）</summary>
        private static void AutoEquipFromInventory(BotEntry b)
        {
            var p = b.Player!;

            try
            {
                bool changed = false;
                string swappedName = "";
                EquipmentSlot swappedSlot = EquipmentSlot.Weapon;
                long powerBefore = b.Power;

                for (int i = 0; i < p.Inventory.Length; i++)
                {
                    UserItem? item = p.Inventory[i];
                    if (item == null) continue;

                    if (!IsGearType(item.Info.ItemType)) continue;

                    bool swapped = false;

                    foreach (EquipmentSlot slot in SlotsFor(item.Info.ItemType))
                    {
                        if (!p.CanWearItem(item, slot)) continue;

                        UserItem? old = p.Equipment[(int)slot];
                        int oldScore = old == null ? -1 : ItemScore(old, p.Class);

                        if (ItemScore(item, p.Class) <= oldScore) continue;

                        p.Inventory[i] = old;
                        if (old != null)
                        {
                            old.Slot = i;
                            old.Character = p.Character;
                        }

                        p.Equipment[(int)slot] = item;
                        item.Slot = (int)slot + Globals.EquipmentOffSet;
                        item.Character = p.Character;

                        swappedName = item.Info.ItemName;
                        swappedSlot = slot;
                        swapped = true;
                        changed = true;
                        break;
                    }

                    if (swapped) break; // 一次换一件，下一轮 Think 再换下一件
                }

                if (changed)
                {
                    p.RefreshStats();
                    p.SendShapeUpdate();
                    b.Power = ComputePower(p);

                    SEnvir.Log($"[BOT] {b.Name} 换上 {swappedSlot} {swappedName}，战力 {powerBefore} → {b.Power}，装备 {CountEquipment(p)} 件");
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {b.Name} 换装备失败：{ex.Message}");
            }
        }

        /// <summary>地上的东西值不值得捡：钱、或者能穿且比身上好的装备</summary>
        private static bool WorthLooting(PlayerObject p, UserItem item)
        {
            if (item == null) return false;

            if (item.Info.Effect == ItemEffect.Gold) return true;
            if (!IsGearType(item.Info.ItemType)) return false;

            int score = ItemScore(item, p.Class);

            foreach (EquipmentSlot slot in SlotsFor(item.Info.ItemType))
            {
                if (!p.CanWearItem(item, slot)) continue;

                UserItem? current = p.Equipment[(int)slot];
                int currentScore = current == null ? -1 : ItemScore(current, p.Class);

                if (score > currentScore) return true;
            }

            return false;
        }

        /// <summary>今日拾取件数按本地日期跨天归零</summary>
        private static void EnsureLootCountDate(BotEntry b)
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (b.LootCountDate != today)
            {
                b.LootCountDate = today;
                b.LootCountToday = 0;
            }
        }

        /// <summary>找最近一件值得捡的地面物品</summary>
        private static ItemObject? FindLoot(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;
            var map = p.CurrentMap;

            if (map == null || !cfg.PickUpItems) return null;

            // 拾取判定节流：同一假人最多 2 次/秒，避免大半径下每帧扫格
            if (b.LastLootScan != null && SEnvir.Now - b.LastLootScan < TimeSpan.FromMilliseconds(500)) return null;
            b.LastLootScan = SEnvir.Now;

            ItemObject? best = null;
            int bestDist = int.MaxValue;

            var cells = map.GetCells(p.CurrentLocation, 0, cfg.LootRadius, _scanCellsOuter);

            foreach (var cell in cells)
            {
                if (cell?.Objects == null) continue;

                foreach (var ob in cell.Objects)
                {
                    if (ob is not ItemObject itemObject) continue;
                    if (itemObject.Item == null) continue;

                    bool owned = itemObject.OwnerList.Count > 0 && !itemObject.CharacterContain(p.Character);
                    // 归属保护：仅假人分支可按配置跳过；OwnerExpire 到期清表的既有业务不动
                    if (owned && !cfg.IgnoreLootProtection) continue;

                    if (!WorthLooting(p, itemObject.Item)) continue;

                    int dist = Functions.Distance(p.CurrentLocation, itemObject.CurrentLocation);
                    if (dist > cfg.LootRadius) continue;

                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = itemObject;
                    }
                }
            }

            return best;
        }

        /// <summary>把角色补进等级排行榜（重启后老假人也会被 CreateRanks 自动带上，这里管运行期新建的）</summary>
        private static void EnsureRanking(CharacterInfo character)
        {
            try
            {
                if (character == null || character.Deleted) return;
                if (SEnvir.Rankings == null) return;

                // AddRanking 只把节点挂到列表尾部、不写 RankingNode，排序会失效；这里自己挂节点再排序
                if (SEnvir.Rankings.Contains(character))
                {
                    SEnvir.RankingSort(character, true);
                    return;
                }

                character.RankingNode = SEnvir.Rankings.AddLast(character);
                SEnvir.RankingSort(character, true);
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 排行榜登记失败：{ex.Message}");
            }
        }

        /// <summary>还没穿上装备的槽位名（日志用）</summary>
        public static string EmptySlots(PlayerObject p)
        {
            if (p == null || p.Equipment == null) return "";

            List<string> empty = new List<string>();
            foreach (EquipmentSlot slot in GearSlots)
                if (p.Equipment[(int)slot] == null) empty.Add(slot.ToString());

            return empty.Count == 0 ? "无" : string.Join(",", empty);
        }

        /// <summary>下线并清理连接/角色（角色数据会正常落库，下次上线还在原等级）</summary>
        private static void Destroy(BotEntry entry)
        {
            try
            {
                if (entry.Player?.Character != null)
                    entry.Player.StopGame();
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {entry.Name} 下线异常：{ex.Message}");
            }

            try
            {
                entry.Connection?.Disconnect();
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] {entry.Name} 断开假连接异常：{ex.Message}"); }

            try
            {
                entry.Peer?.Close();
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] {entry.Name} 关闭对端 socket 异常：{ex.Message}"); }

            // 兜底：StopGame 若中途抛异常，Despawn 不会执行，玩家对象会残留在 SEnvir.Players 里，
            // 导致后台"在线人数"把已下线假人算作在线，并让僵尸假人继续跑 AI 发包。
            try
            {
                if (entry.Player != null)
                {
                    SEnvir.Players.Remove(entry.Player);

                    // 3.0.0.46：StopGame 中途抛异常时，它内部的 Despawn 不会执行，对象会留在地图 Objects 里。
                    // 只从 Players 摘掉的话，客户端会一直看见这个"僵尸假人"站在原地不动；
                    // 之后同一个假人再上线、刷到同一片区域，两个同名角色就叠在一起，
                    // 旧的那个带着上次的武器 —— 表现出来就是"两把武器重叠"。
                    if (entry.Player.CurrentMap != null)
                    {
                        try { entry.Player.Despawn(); } catch (Exception ex) { SEnvir.Log($"[BOT] {entry.Name} 下线兜底 Despawn 异常：{ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { SEnvir.Log($"[BOT] {entry.Name} 下线兜底摘除 Players 异常：{ex.Message}"); }

            // 假人被回收时，先把挂在它身上的旁观者退出去。
            // 否则观察者的 Observed 会停在已销毁的连接上，客户端卡在旁观画面收不到任何包。
            try
            {
                SConnection botConn = entry.Connection;
                if (botConn != null && botConn.Observers != null && botConn.Observers.Count > 0)
                {
                    SConnection[] list = botConn.Observers.ToArray();
                    botConn.Observers.Clear();

                    foreach (SConnection observer in list)
                    {
                        try
                        {
                            observer.EndObservation();
                            SEnvir.Log($"[旁观] 假人 {entry.Name} 下线，旁观者已退出");
                        }
                        catch (Exception ex) { SEnvir.Log($"[旁观] 假人 {entry.Name} 下线时踢出旁观者异常：{ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { SEnvir.Log($"[旁观] 假人 {entry.Name} 下线清理旁观者异常：{ex.Message}"); }

            entry.Player = null;
            entry.Connection = null;
            entry.Peer = null;
        }

        // ---------------- 行为 ----------------

        private static void Think(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;

            if (p.Dead)
            {
                if (b.ReviveAt == DateTime.MinValue)
                    b.ReviveAt = SEnvir.Now.AddSeconds(cfg.ReviveDelaySeconds);

                b.State = "已死亡，等待复活";

                if (SEnvir.Now >= b.ReviveAt && p.Character?.BindPoint != null)
                {
                    p.TownRevive();
                    b.Home = p.CurrentLocation;
                    b.ReviveAt = DateTime.MinValue;
                    b.State = "巡逻";
                }
                return;
            }

            if (b.ReviveAt != DateTime.MinValue) b.ReviveAt = DateTime.MinValue;

            // 2.2：满级自动转生（复用现有 NPCRebirth 实现：等级重置、经验折减、Rebirth++、属性保留）
            CheckRebirth(b);

            // 2.2.1：转生 / 重登后按当前职业+等级再同步一次技能（等级档位随等级升降，不凭空补技能以外的东西）
            // 3.0.0.91：原实现每次 Think 都全量遍历 MagicInfoList（数千条）+ 线性查角色技能表。
            // 技能只随等级/转生变化，改为命中变化时才同步。
            {
                int curLevel = p.Level;
                int curRebirth = p.Character?.Rebirth ?? 0;
                if (b.SkillSyncLevel != curLevel || b.SkillSyncRebirth != curRebirth)
                {
                    EnsurePlayerSkills(p);
                    b.SkillSyncLevel = curLevel;
                    b.SkillSyncRebirth = curRebirth;
                    b.SkillDiagDone = false; // 等级变了，重新诊断一次技能门槛
                }
            }

            // 2.2.1：绑定假人跟随真人（基础假人 Owner=null，走原自由游走，行为不变）
            if (FollowOwner(b)) return;

            // 上一只目标确实死了才计一次击杀（攻击是同步结算，死亡判定可能延后一帧）
            if (b.LastTarget != null && b.LastTarget.Dead)
            {
                if (b.LastTarget is MonsterObject monster)
                {
                    b.Kills++;
                    SEnvir.Log($"[BOT] {b.Name} 击杀 {monster.Name}（累计 {b.Kills}，战力 {b.Power}）");
                }
                else if (b.LastTarget is PlayerObject player)
                {
                    b.PlayerKills++;
                    SEnvir.Log($"[BOT] {b.Name} PK 击杀 {player.Name}（累计 PK {b.PlayerKills}）");
                }

                b.LastTarget = null;
            }

            // 2.2.1：日常喝药（红/蓝，按职业与阈值）
            DrinkRoutine(b);

            // 假人物资兜底：护身符 / 毒药槽空了就补（老版本会把符扣光删掉，之后召唤/施毒全部失败）
            EnsureBotSupplies(b);

            // 道士：低血先自愈；没有宝宝先召唤。动作失败再往下走正常攻击流程。
            if (p.Class == MirClass.Taoist)
            {
                if (p.CurrentHP > 0 && p.CurrentHP * 100 / Math.Max(1, p.Stats[Stat.Health]) < cfg.HealThresholdPct)
                {
                    if (TryCastHeal(b)) return;
                }
                if (p.Pets.Count == 0 && TrySummon(b)) return;
            }

            // 刺客：没有分身时召唤傀儡（神机妙算 / 影魅乱舞 是它的加成被动，召唤出来才算生效）
            if (p.Class == MirClass.Assassin && p.Pets.Count == 0 && TrySummonPuppet(b)) return;

            // 2.2.2 Q：常驻魔法盾 / 阴阳法环（优先级：自愈 > 保命药 > 盾/环续期 > 输出）
            MaintainBuffs(b);

            // 2.2.2 P：武器成长满后自动精炼（60s 冷却，主线程队列内执行）
            ProcessForge(b);

            // 血量太低就先往出生点退，等自动回血
            if (p.CurrentHP > 0 && p.CurrentHP * 100 / Math.Max(1, p.Stats[Stat.Health]) < 20)
            {
                b.State = "残血回避";
                StepToward(b, b.Home, true);
                return;
            }

            // 2.2.2 R：死战模式优先于巡猎（锁真人，清怪物目标，不抢怪）
            MapObject? vengeance = ResolveVengeance(b);
            if (vengeance != null)
            {
                EngageTarget(b, vengeance);
                return;
            }

            // 3.0.0.97：攻击模式回收（有反击目标/黄红名目标 → All，否则回 Peace 只打怪）
            SyncAttackMode(b);

            MapObject? target = null;
            if (cfg.AttackMonsters || cfg.AttackPlayers)
            {
                long ft0 = GC.GetTotalAllocatedBytes(false);
                target = FindTarget(b);
                _allocFindTarget += GC.GetTotalAllocatedBytes(false) - ft0;
            }

            if (target != null)
            {
                long et0 = GC.GetTotalAllocatedBytes(false);
                EngageTarget(b, target);
                _allocEngage += GC.GetTotalAllocatedBytes(false) - et0;
                return;
            }

            // 没仗打就去捡地上的装备/钱，捡到比身上好的直接换
            if (cfg.PickUpItems)
            {
                ItemObject? loot = FindLoot(b);

                if (loot != null)
                {
                    string lootName = loot.Item?.Info.ItemName ?? "物品";
                    int dist = Functions.Distance(p.CurrentLocation, loot.CurrentLocation);

                    if (dist <= 1)
                    {
                        bool protectedLoot = loot.OwnerList.Count > 0 && !loot.CharacterContain(p.Character);
                        string ownerName = protectedLoot
                            ? (loot.OwnerList.Select(c => c.CharacterName).FirstOrDefault() ?? "其他玩家")
                            : "";

                        if (loot.PickUpItem(p, cfg.IgnoreLootProtection))
                        {
                            b.State = $"捡装备({lootName})";
                            EnsureLootCountDate(b);
                            b.LootCountToday++;

                            if (protectedLoot && cfg.IgnoreLootProtection)
                                SEnvir.Log($"[BOT] {b.Name} 拾取 {lootName}（跳过归属保护，原归属 {ownerName}）");
                            else
                                SEnvir.Log($"[BOT] {b.Name} 拾取 {lootName}");

                            AutoEquipFromInventory(b);
                            return;
                        }

                        b.State = $"捡不动({lootName})";
                        SEnvir.Log($"[BOT] {b.Name} 未能拾取 {lootName}（背包满或位置被占）");
                    }
                    else
                    {
                        b.State = $"捡装备({lootName})";
                        // 2.2.3：跑去捡，不再一路步行
                        StepToward(b, loot.CurrentLocation, true);
                        return;
                    }
                }
            }

            // 3.0.0.96：闲逛分支的全背包换装扫描降到 2 秒一次（捡到装备的分支仍即时换装）
            if (SEnvir.Now >= b.NextAutoEquip)
            {
                b.NextAutoEquip = SEnvir.Now.AddSeconds(2);
                AutoEquipFromInventory(b);
            }
            if (ConsiderAutoTravel(b)) return;

            b.State = "巡逻";
            Wander(b);

            TryChat(b);
        }

        // ---------------- 2.2.2 B 自动传送练级 ----------------

        private static readonly HashSet<string> TravelMapBlacklistKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "城", "村", "比奇", "盟重", "安全", "活动", "攻城", "沙巴克", "土城", "苍月", "白日门"
        };

        private static Dictionary<MapInfo, (int Min, int Max, int Median)>? _travelMapLevelCache;

        private static Dictionary<MapInfo, (int Min, int Max, int Median)> BuildTravelMapLevels()
        {
            if (_travelMapLevelCache != null) return _travelMapLevelCache;
            var dict = new Dictionary<MapInfo, List<int>>();
            if (SEnvir.RespawnInfoList != null)
            {
                foreach (var rp in SEnvir.RespawnInfoList.Binding)
                {
                    var map = rp.Region?.Map;
                    if (map == null || rp.Monster == null) continue;
                    if (!SEnvir.Maps.ContainsKey(map)) continue;
                    if (!dict.TryGetValue(map, out var list))
                    {
                        list = new List<int>();
                        dict[map] = list;
                    }
                    list.Add(rp.Monster.Level);
                }
            }

            var result = new Dictionary<MapInfo, (int Min, int Max, int Median)>();
            foreach (var kv in dict)
            {
                var lv = kv.Value.OrderBy(x => x).ToList();
                int med = lv[lv.Count / 2];
                result[kv.Key] = (lv[0], lv[^1], med);
            }

            _travelMapLevelCache = result;
            return result;
        }

        private static bool IsExcludedTravelMap(MapInfo map)
        {
            if (!SEnvir.Maps.ContainsKey(map)) return true;
            if (!map.Valid) return true;
            if (map.Fight == FightSetting.Safe) return true;
            var name = map.Description ?? map.FileName ?? "";
            foreach (var kw in TravelMapBlacklistKeywords)
                if (name.Contains(kw)) return true;
            return false;
        }

        private static MapInfo? PickTravelMap(int level, out int minLv, out int maxLv)
        {
            minLv = 0;
            maxLv = 0;
            var levels = BuildTravelMapLevels();
            int band = Config.TravelLevelRange;

            MapInfo? best = null;
            int bestGap = int.MaxValue;
            MapInfo? nearest = null;
            int nearestGap = int.MaxValue;

            foreach (var kv in levels)
            {
                var map = kv.Key;
                if (IsExcludedTravelMap(map)) continue;

                var (mn, mx, med) = kv.Value;
                int gap = Math.Abs(med - level);
                if (gap <= band && gap < bestGap)
                {
                    bestGap = gap;
                    best = map;
                }
                if (gap < nearestGap)
                {
                    nearestGap = gap;
                    nearest = map;
                }
            }

            var chosen = best ?? nearest;
            if (chosen != null && levels.TryGetValue(chosen, out var r))
            {
                minLv = r.Min;
                maxLv = r.Max;
            }
            return chosen;
        }

        /// <summary>按等级闲置换图；返回 true 表示已传送，本帧不再继续巡逻。</summary>
        private static bool ConsiderAutoTravel(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;
            if (!cfg.AutoTravelByLevel || p.Dead) return false;

            // 防抖：同一假人两次自动传送至少间隔 30 秒，同图不重复传
            if (b.LastTravelTime != null && SEnvir.Now - b.LastTravelTime < TimeSpan.FromSeconds(30)) return false;

            int idleSeconds = b.IsBound ? cfg.TravelReturnIdleSeconds : cfg.TravelIdleSeconds;
            DateTime? lastActive = b.IsBound ? b.LastOwnerTargetTime : b.LastCombatTime;
            DateTime lastTick = lastActive ?? b.LastTravelTime ?? SEnvir.Now;
            if (SEnvir.Now - lastTick < TimeSpan.FromSeconds(idleSeconds)) return false;

            var current = p.CurrentMap?.Info;
            var target = PickTravelMap(p.Level, out int minLv, out int maxLv);
            if (target == null || current == target) return false;

            if (!SEnvir.Maps.TryGetValue(target, out var dest) || dest == null) return false;

            Point loc = PickSpawnPoint(target);
            if (loc == Point.Empty) return false;

            string err = p.Teleport(dest, loc, beForced: true);
            if (!string.IsNullOrEmpty(err))
            {
                b.State = "传送失败";
                SEnvir.Log($"[BOT] {b.Name}(lv{p.Level}) 传送至 {target.Description} 失败：{err}");
                return false;
            }

            b.Home = loc;
            b.TargetMapName = target.Description ?? target.FileName ?? "";
            b.CurrentMapName = b.TargetMapName;
            b.LastTravelTime = SEnvir.Now;
            b.LastCombatTime = SEnvir.Now;
            b.LastOwnerTargetTime = SEnvir.Now;
            b.State = $"练级图({b.TargetMapName})";
            SEnvir.Log($"[BOT] {b.Name}(lv{p.Level}) 自动传送至 {b.TargetMapName}（怪等级 {minLv}~{maxLv}）");
            return true;
        }

        /// <summary>2.2：满级自动转生。规则与 NPC 转生一致：未达转生次数上限、等级达到满级（且满足转生基础等级+次数）时调用现有 NPCRebirth()。</summary>
        private static void CheckRebirth(BotEntry b)
        {
            var p = b.Player!;
            try
            {
                if (p.Character == null || p.Dead) return;
                // 3.0.0.106：绑定假人的转生次数跟随真人，不再自主转生（否则满级会自己涨转生并掉到 1 级）
                if (b.Owner != null) return;
                if (p.Character.Rebirth >= global::Server.Envir.Config.最高转生次数) return;
                if (p.Level < global::Server.Envir.Config.MaxLevel) return;
                if (p.Level < global::Server.Envir.Config.转生基础等级 + p.Character.Rebirth) return;

                p.NPCRebirth();
                b.Power = ComputePower(p);
                SEnvir.Log($"[BOT-REBIRTH] {b.Name} 转生第 {p.Character.Rebirth} 次，等级重置为 {p.Level}，战力 {b.Power}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {b.Name} 转生失败：{ex.Message}");
            }
        }

        /// <summary>2.2.2 A′：在 center 的 [minR, maxR] 环带内随机取一个可走格；取不到返回 Point.Empty。</summary>
        private static Point RingLocation(Map? map, Point center, int minR, int maxR, int attempts = 40, PlayerObject? walker = null)
        {
            if (map == null) return Point.Empty;
            for (int i = 0; i < attempts; i++)
            {
                double angle = SEnvir.Random.NextDouble() * Math.PI * 2;
                int dist = minR + SEnvir.Random.Next(Math.Max(1, maxR - minR + 1));
                int x = Math.Max(0, Math.Min(map.Width - 1, center.X + (int)Math.Round(Math.Cos(angle) * dist)));
                int y = Math.Max(0, Math.Min(map.Height - 1, center.Y + (int)Math.Round(Math.Sin(angle) * dist)));
                Point test = new Point(x, y);
                var cell = map.GetCell(test);
                if (cell == null) continue;
                if (cell.SafeZone != null) continue;
                // 3.0.0.96：原来只判格子存在，可能传送进墙里/水里/别人身上；改为按本体校验可站立
                if (walker != null && !walker.CanStandAt(test)) continue;
                return test;
            }
            return Point.Empty;
        }

        /// <summary>2.2.2 B′：绑定假人自由巡猎。半径内不主动向玩家靠拢；超出活动半径才回防传送至 30~60 格环带；玩家换图整批跟到新图。返回 true 表示本 tick 已被回防逻辑接管。</summary>
        private static bool FollowOwner(BotEntry b)
        {
            var p = b.Player!;
            var owner = b.Owner;
            var cfg = Config;
            if (owner == null || owner.Dead) return false;

            // 目标/回防判定降频到 1 秒一次，避免每帧全距离寻路
            if (b.NextFollowCheck > SEnvir.Now) return false;
            b.NextFollowCheck = SEnvir.Now.AddMilliseconds(1000);

            try
            {
                // 玩家换图：整批跟到新图，落点在距玩家 30~60 格环带，不叠在玩家身上；新图重新落锚
                if (owner.CurrentMap != null && p.CurrentMap != owner.CurrentMap)
                {
                    Map dest = SEnvir.GetMap(owner.CurrentMap.Info);
                    Point loc = RingLocation(dest, owner.CurrentLocation, 30, 60, 40, p);
                    if (loc == Point.Empty) loc = dest.GetRandomLocation(owner.CurrentLocation, 30);
                    string err = p.Teleport(dest, loc, beForced: true);
                    if (string.IsNullOrEmpty(err))
                    {
                        b.Home = owner.CurrentLocation;
                        b.State = "回防跟图";
                        SEnvir.Log($"[BOT] {b.Name} 跟随真人 {owner.Name} 换到 {owner.CurrentMap.Info.Description}，落点距玩家 {Functions.Distance(loc, owner.CurrentLocation)} 格");
                    }
                    return true;
                }

                // 同图：锚点跟着真人走（3.0.0.61 修）。
                // 原来锚点永远停在真人"本图首次进入"的位置：真人一跑远，假人每 1 秒就判一次超界，
                // 被反复回防传送（日志里 1 分钟十几条"超出活动半径…回防传送"），
                // 表现就是假人追玩家永远追不上、打到一半人没了。
                if (b.Home == Point.Empty) b.Home = owner.CurrentLocation;
                else if (Functions.Distance(b.Home, owner.CurrentLocation) > Math.Max(1, cfg.FollowAnchorRefreshDistance))
                {
                    b.Home = owner.CurrentLocation;
                }

                int distAnchor = Functions.Distance(p.CurrentLocation, b.Home);

                // 正在打真人（死战 / 当前目标就是玩家）时不做回防传送：
                // 打人的假人本来就要贴身，被传送走等于永远打不到。只有真的跑太远（离真人超过活动半径）才拉回。
                bool engagingPlayer = b.CombatMode == "Vengeance" || b.LastTarget is PlayerObject;
                int distOwner = owner.CurrentMap == p.CurrentMap ? Functions.Distance(p.CurrentLocation, owner.CurrentLocation) : int.MaxValue;
                if (engagingPlayer && distOwner <= cfg.FollowRadius)
                {
                    b.State = $"交战中（距玩家 {distOwner} 格）";
                    return false;
                }

                if (distAnchor > cfg.FollowRadius)
                {
                    // 超出活动半径：直接回防传送至 30~60 格环带，不贴身靠拢、不一路步行追人
                    Point loc = RingLocation(p.CurrentMap, owner.CurrentLocation, 30, 60, 40, p);
                    if (loc != Point.Empty)
                    {
                        string err = p.Teleport(p.CurrentMap, loc, beForced: true);
                        if (string.IsNullOrEmpty(err))
                        {
                            b.State = "回防";
                            SEnvir.Log($"[BOT] {b.Name} 超出活动半径 {distAnchor} 格，回防传送至距玩家 {Functions.Distance(loc, owner.CurrentLocation)} 格");
                        }
                    }
                    return true;
                }

                // 半径内：不主动向玩家移动，交回正常找怪/走位/拾取/巡逻（自由巡猎）
                b.State = $"自由巡猎（距锚点 {distAnchor} 格）";
                // 3.0.0.96：只要人在主人活动半径内就算活跃（不论有没有接战），
                // 否则玩家站街 60s 后 ConsiderAutoTravel 会把绑定假人自动传送换图，表现成“跟着跟着人没了”
                b.LastOwnerTargetTime = SEnvir.Now;
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {b.Name} 回防判定异常：{ex.Message}");
            }
            return false;
        }

        // ---------------- 2.2.1 技能补齐 / 补给 / 职业战斗 ----------------

        // ---------------- 2.2.2 技能分类（攻击型 / 增益型 / 被动型） ----------------

        /// <summary>技能行为分类：攻击型=战斗中可主动出手；增益型=治疗/护盾/召唤/位移/控制；被动型=只影响常驻属性或受击反击，战斗中不主动施放。</summary>
        public enum MagicCategory { Offensive, Support, Passive }

        /// <summary>攻击型技能表（按技能 ID 核定；仅这些可进入假人攻击出手队列）。未列入本集合的技能一律按增益型处理，永不主动攻击。</summary>
        private static readonly HashSet<MagicType> OffensiveSkills = new HashSet<MagicType>
        {
            // 战士
            MagicType.Slaying, MagicType.Thrusting, MagicType.HalfMoon, MagicType.FlamingSword,
            MagicType.DragonRise, MagicType.BladeStorm, MagicType.DestructiveSurge, MagicType.Might,
            MagicType.SwiftBlade, MagicType.Fetter, MagicType.SwirlingBlade, MagicType.MaelstromBlade,
            MagicType.SeismicSlam,
            MagicType.ShoulderDash, MagicType.Assault, // 105 野蛮冲撞 / 115 狂暴冲撞（用户拍板：造成冲撞伤害，归攻击型）
            // 法师
            MagicType.FireBall, MagicType.LightningBall, MagicType.IceBolt, MagicType.GustBlast,
            MagicType.AdamantineFireBall, MagicType.ThunderBolt, MagicType.IceBlades, MagicType.Cyclone,
            MagicType.ScortchedEarth, MagicType.LightningBeam, MagicType.FrozenEarth, MagicType.BlowEarth,
            MagicType.FireWall, MagicType.ExpelUndead, MagicType.FireStorm, MagicType.LightningWave,
            MagicType.IceStorm, MagicType.DragonTornado, MagicType.GreaterFrozenEarth, MagicType.ChainLightning,
            MagicType.MeteorShower, MagicType.Tempest, MagicType.JudgementOfHeaven, MagicType.ThunderStrike,
            MagicType.RayOfLight, MagicType.BurstOfEnergy, MagicType.FuryBlast, MagicType.TempestOfUnstableEnergy,
            MagicType.Asteroid,
            // 道士
            MagicType.PoisonDust, MagicType.ExplosiveTalisman, MagicType.EvilSlayer, MagicType.GreaterEvilSlayer,
            MagicType.TaoistCombatKick, MagicType.LifeSteal, MagicType.ImprovedExplosiveTalisman,
            MagicType.DemonExplosion, MagicType.Infection,
            MagicType.ThunderKick, // 324 横扫千军：068 已补效果区 case（正面 2 格逐格结算），可主动施放
            // 注意：AugmentExplosiveTalisman / AugmentEvilSlayer 是"加成被动"，服务端没有施放入口，
            // 主动放只会空转占掉出手回合（实测道士 20 分钟空放 1000+ 次），已移入 PassiveSkills。
            // GreaterPoisonDust(施毒大法) 也不是独立技能：施放 PoisonDust 时按 Magics.TryGetValue 自动附带，
            // 单独放 Magic() 里没有 case，只会空转 —— 已移入 PassiveSkills。
            // 刺客：真正能主动施放的只有 5 个武器通道 + 4 个魔法通道（见 AssassinAttackSkills / AssassinMagicSkills）
            MagicType.PoisonousCloud,
            MagicType.FullBloom, MagicType.WhiteLotus, MagicType.RedLotus,
            MagicType.HellFire, MagicType.SweetBrier,
            MagicType.FlameSplash, MagicType.DanceOfSwallow,
            MagicType.Abyss,
            MagicType.FlashOfLight, // 434 一闪：Magic 效果区 17130 本来就有实现（正前方 2~3 格直线），之前误判成无实现
            MagicType.Massacre,     // 439 讨伐：068 补 Attack 入口，走 hasMassacre 无视防御
            // 以下刺客技能服务端没有主动施放入口（只在普攻结算时被动附加，或干脆无实现），
            // 主动放 = 日志写"施放"、画面平砍 —— 已移入 PassiveSkills：
            // WillowDance/VineTreeDance/Discipline/CalamityOfFullMoon/WaningMoon/BloodyFlower/AdvancedBloodyFlower/Stealth 为普攻附加
            // Rake/TheNewBeginning/DragonRepulse/Evasion/RagingWind 为自身 buff
            // ElementalPuppet(420 神机妙算) / ArtOfShadows(440 影魅乱舞) 是 SummonPuppet 的加成被动，
            // 不是主动招 —— 假人刺客已改为自动召唤傀儡（TrySummonPuppet），两个加成随之真实生效
        };

        /// <summary>被动 / 常驻 / 反击型：战斗中一律不主动施放（上线开启类另由上线流程处理）。</summary>
        private static readonly HashSet<MagicType> PassiveSkills = new HashSet<MagicType>
        {
            MagicType.Swordsmanship, MagicType.PotionMastery, MagicType.AdvancedPotionMastery, // 战士被动
            MagicType.SpiritSword,                                                          // 道士被动
            MagicType.FrostBite,                                                            // 护身冰环（用户口中“护身冰盾”，ID 239）被动反击，永不主动施放
            MagicType.Karma,                                                                // 孽报 反击被动
            MagicType.AugmentExplosiveTalisman, MagicType.AugmentEvilSlayer,                // 强化灵魂火符 / 强化月魂断玉：纯加成被动，无施放入口
            MagicType.GreaterHolyStrike,                                                    // 月明波：纯加成被动（神圣打击/火符增伤，按护身符方向加权）
            // 道士：施毒大法随施毒术自动附带
            MagicType.GreaterPoisonDust, MagicType.AugmentPurification,
            // 刺客：普攻结算时被动附加（Attack 内部 magics.Add，学会即生效，无需主动施放）
            MagicType.WillowDance, MagicType.VineTreeDance, MagicType.Discipline, MagicType.CalamityOfFullMoon,
            MagicType.WaningMoon, MagicType.BloodyFlower, MagicType.AdvancedBloodyFlower, MagicType.Stealth,
            // 刺客：自身 buff / 反击，不是打到人身上的招
            MagicType.Rake, MagicType.TheNewBeginning, MagicType.DragonRepulse,
            MagicType.Evasion, MagicType.RagingWind,
            // 刺客：SummonPuppet 召唤分身时的加成被动（神机妙算附元素、影魅乱舞加数量与范围），
            // 自身不需要施放；假人刺客已自动召唤傀儡，加成随之生效
            MagicType.ElementalPuppet, MagicType.ArtOfShadows,
        };

        public static MagicCategory GetSkillCategory(MagicType mt)
        {
            if (OffensiveSkills.Contains(mt)) return MagicCategory.Offensive;
            if (PassiveSkills.Contains(mt)) return MagicCategory.Passive;
            return MagicCategory.Support;
        }

        public static string SkillCategoryText(MagicCategory c) => c switch
        {
            MagicCategory.Offensive => "攻击型",
            MagicCategory.Passive => "被动型",
            _ => "增益型",
        };

        /// <summary>只读分类表（后台 /Bots 展示）：技能 ID / 名称 / 类型 / 伤害基数。</summary>
        public static List<(MagicType Magic, string Name, MagicCategory Category, int MinPower, int MaxPower)> SkillCategoryTable()
        {
            var rows = new List<(MagicType Magic, string Name, MagicCategory Category, int MinPower, int MaxPower)>();
            foreach (var info in SEnvir.MagicInfoList.Binding)
            {
                if (info == null) continue;
                rows.Add((info.Magic, info.Name ?? info.Magic.ToString(), GetSkillCategory(info.Magic),
                    info.MinBasePower, info.MaxBasePower));
            }
            return rows.OrderBy(r => (int)r.Magic).ToList();
        }

        /// <summary>各职业攻击技能队列缓存：只取攻击型，按技能表档位（NeedLevel 阈值）从高到低排序，不写死技能名。</summary>
        private static readonly Dictionary<MirClass, List<MagicType>> AttackQueueCache = new Dictionary<MirClass, List<MagicType>>();

        private static List<MagicType> GetAttackQueue(MirClass cls)
        {
            lock (AttackQueueCache)
            {
                if (AttackQueueCache.TryGetValue(cls, out var cached)) return cached;
            }

            var list = SEnvir.MagicInfoList.Binding
                .Where(x => x != null && x.Class == cls && GetSkillCategory(x.Magic) == MagicCategory.Offensive)
                // Pose / Direction 类技能默认不进自动队列；
                // 但横扫千军(324)、一闪(434)、讨伐(439) 服务端已补实现，属于方向性打击，必须放行
                .Where(x => (x.Mode != MagicMode.Pose && x.Mode != MagicMode.Direction)
                            || x.Magic == MagicType.ThunderKick
                            || x.Magic == MagicType.FlashOfLight
                            || x.Magic == MagicType.Massacre)
                .OrderByDescending(x => Math.Max(x.NeedLevel3, Math.Max(x.NeedLevel2, x.NeedLevel1)))
                .ThenByDescending(x => x.Index)
                .Select(x => x.Magic)
                .ToList();

            lock (AttackQueueCache) AttackQueueCache[cls] = list;
            return list;
        }

        /// <summary>道士召唤技能队列（从强到弱：炎魔 → 神兽 → 金骷髅 → 骷髅）。
        /// 原来漏了 SummonDemonicCreature（炎魔），假人永远只招神兽，用户看到"不是最强召唤"。</summary>
        private static readonly MagicType[] TaoistSummonSkills =
        {
            MagicType.SummonDemonicCreature, MagicType.SummonShinsu,
            MagicType.SummonJinSkeleton, MagicType.SummonSkeleton
        };

        /// <summary>按职业+等级把应会技能写进角色技能表；MaxSkillLevelOnLearn 开启时习得即满级，否则按 NeedLevel1/2/3 给 1/2/3 档。</summary>
        private static void EnsureSkills(CharacterInfo ch, MirClass cls, int level)
        {
            if (ch == null) return;
            var cfg = Config;
            try
            {
                foreach (MagicInfo info in SEnvir.MagicInfoList.Binding)
                {
                    if (info != null && info.Magic == MagicType.Scarecrow && SkillLevelWarned.Add("SCARECROW-PROBE"))
                        SEnvir.Log($"[BOT][探针] 迷魂大法 Class={info.Class} 需求等级={info.NeedLevel1}/{info.NeedLevel2}/{info.NeedLevel3} 模式={info.Mode} 基础耗蓝={info.BaseCost} 延迟={info.Delay}");

                    if (info == null || info.Class != cls) continue;

                    if (level < info.NeedLevel1) continue;

                    int tier = level >= info.NeedLevel3 ? 3
                            : level >= info.NeedLevel2 ? 2 : 1;
                    int lv = cfg.MaxSkillLevelOnLearn
                        ? global::Server.Envir.Config.技能最高等级
                        : Math.Min(tier, global::Server.Envir.Config.技能最高等级);
                    lv = Math.Max(0, Math.Min(lv, global::Server.Envir.Config.技能最高等级));

                    var um = ch.Magics.FirstOrDefault(m => m.Info != null && m.Info.Magic == info.Magic);
                    if (um == null)
                    {
                        um = SEnvir.UserMagicList.CreateNewObject();
                        um.Character = ch;
                        um.Info = info;
                        um.Level = lv;
                        um.Experience = 0;
                        ch.Magics.Add(um);
                    }
                    else if (cfg.MaxSkillLevelOnLearn)
                    {
                        um.Level = lv;
                    }
                    else
                    {
                        um.Level = Math.Max(0, Math.Min(tier, global::Server.Envir.Config.技能最高等级));
                    }
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 技能补齐失败（{cls} {level}级）：{ex.Message}");
            }
        }

        /// <summary>运行期同步：Character.Magics 改完后把条目回填进 PlayerObject.Magics 字典（转生/重登后调用）。</summary>
        private static void EnsurePlayerSkills(PlayerObject p)
        {
            if (p?.Character == null) return;
            try
            {
                EnsureSkills(p.Character, p.Class, p.Level);
                foreach (var um in p.Character.Magics)
                {
                    if (um?.Info != null) p.Magics[um.Info.Magic] = um;
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {p.Name} 技能同步失败：{ex.Message}");
            }
        }

        /// <summary>上线补给：红蓝药入背包；道士补护身符与毒瓶到对应装备槽。不凭空生成装备。</summary>
        /// <remarks>3.0.0.91：补给模板改为静态缓存，避免每只假人上线都全表扫描并排序 ItemInfoList。</remarks>
        private static ItemInfo? _cachedRedPotion;
        private static ItemInfo? _cachedBluePotion;
        private static ItemInfo? _cachedAmulet;
        private static ItemInfo? _cachedPoison;
        /// <summary>3.0.0.96：补给模板缓存的有效期起点（到期即失效重查，避免后台改物品后一直用旧模板）</summary>
        private static DateTime _supplyCacheTime;

        private static void EnsureSupplies(PlayerObject p)
        {
            if (p?.Character == null) return;
            var cfg = Config;
            try
            {
                // 3.0.0.96：缓存 10 分钟过期，兼顾"不每次全表扫描"与"后台改物品后能生效"
                if (_supplyCacheTime == default || SEnvir.Now - _supplyCacheTime > TimeSpan.FromMinutes(10))
                {
                    _cachedRedPotion = null;
                    _cachedBluePotion = null;
                    _cachedAmulet = null;
                    _cachedPoison = null;
                    _supplyCacheTime = SEnvir.Now;
                }
                int grant = cfg.PotionGrantCount;
                if (grant > 0)
                {
                    var red = _cachedRedPotion ??= SEnvir.ItemInfoList.Binding
                        .Where(x => x != null && x.ItemType == ItemType.Consumable && x.Shape == 0 && x.Stats[Stat.Health] > 0)
                        .OrderByDescending(x => x.Stats[Stat.Health]).FirstOrDefault();
                    var blue = _cachedBluePotion ??= SEnvir.ItemInfoList.Binding
                        .Where(x => x != null && x.ItemType == ItemType.Consumable && x.Shape == 0 && x.Stats[Stat.Mana] > 0)
                        .OrderByDescending(x => x.Stats[Stat.Mana]).FirstOrDefault();
                    GrantBagPotion(p, red, grant);
                    GrantBagPotion(p, blue, grant);
                }

                if (p.Class == MirClass.Taoist)
                {
                    var amulet = _cachedAmulet ??= SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x != null && x.ItemType == ItemType.Amulet);
                    var poison = _cachedPoison ??= SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x != null && x.ItemType == ItemType.Poison);
                    GrantSlotItem(p, EquipmentSlot.Amulet, amulet, 1000);
                    GrantSlotItem(p, EquipmentSlot.Poison, poison, 1000);
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {p.Name} 补给失败：{ex.Message}");
            }
        }

        private static void GrantBagPotion(PlayerObject p, ItemInfo? info, int count)
        {
            if (info == null) return;

            // 背包里已有同类就不重复堆
            long have = 0;
            foreach (var it in p.Inventory)
                if (it != null && it.Info == info) have += it.Count;
            if (have >= count) return;

            UserItem item = SEnvir.CreateDropItem(info, 0);
            if (item == null) return;
            item.Count = count - have;

            if (!MoveToBag(p, item))
            {
                item.Delete();
            }
        }

        private static void GrantSlotItem(PlayerObject p, EquipmentSlot slot, ItemInfo? info, long count)
        {
            if (info == null) return;
            int idx = (int)slot;
            if (p.Equipment[idx] != null) return;

            UserItem item = SEnvir.CreateDropItem(info, 0);
            if (item == null) return;
            item.Count = count;
            item.Character = p.Character;
            item.Slot = idx + Globals.EquipmentOffSet;
            p.Equipment[idx] = item;
        }

        /// <summary>技能可用判定：已学会、等级>0、等级达标、冷却结束、MP 够。</summary>
        private static UserMagic? GetAvailable(PlayerObject p, MagicType magic)
        {
            if (!p.Magics.TryGetValue(magic, out var um) || um == null || um.Info == null) return null;
            if (um.Level <= 0 || p.Level < um.Info.NeedLevel1) return null;
            if (SEnvir.Now < um.Cooldown) return null;
            if (um.Cost > p.CurrentMP) return null;
            return um;
        }

        /// <summary>战士【武器通道】技能：由 Attack 包直接结算（Attack 只认这 7 个，其余写了也只会退化成平砍）。</summary>
        private static readonly HashSet<MagicType> WarriorWeaponSkills = new HashSet<MagicType>
        {
            MagicType.Slaying, MagicType.Thrusting, MagicType.HalfMoon, MagicType.DestructiveSurge,
            MagicType.FlamingSword, MagicType.DragonRise, MagicType.BladeStorm,
        };

        /// <summary>战士【魔法通道】技能：必须走 Magic 包，走 Attack 会被服务端整包忽略、客户端只看到普攻动作。
        /// 这是"日志里有施放、画面上全是平砍"的真因（3.0.0.62 修）。</summary>
        private static readonly HashSet<MagicType> WarriorMagicSkills = new HashSet<MagicType>
        {
            MagicType.SeismicSlam,    // 天雷锤
            MagicType.SwirlingBlade,  // 旋风斩
            MagicType.MaelstromBlade, // 屠龙斩
            MagicType.SwiftBlade,     // 快刀斩麻
            MagicType.Fetter,         // 泰山压顶
            MagicType.Might,          // 破血狂杀（Magic 第二 switch：自身增伤 buff）
            MagicType.ShoulderDash,   // 野蛮冲撞（Magic → ShoulderDashEnd，对撞到的目标结算伤害）
            MagicType.Assault,        // 狂暴冲撞
        };

        /// <summary>战士刀刀到肉的单体近战技能（贴身优先，范围技后置）。</summary>
        private static readonly HashSet<MagicType> WarriorMeleeSkills = new HashSet<MagicType>
        {
            MagicType.Slaying, MagicType.Thrusting, MagicType.HalfMoon, MagicType.FlamingSword,
            MagicType.DragonRise, MagicType.BladeStorm, MagicType.DestructiveSurge, MagicType.SwiftBlade,
        };

        /// <summary>刺客【武器通道】技能：Attack 内部真正认的 6 个（Karma 是反击被动，不主动放）。
        /// Massacre 讨伐 068 补了 Attack 入口，走 hasMassacre 无视防御。</summary>
        private static readonly HashSet<MagicType> AssassinAttackSkills = new HashSet<MagicType>
        {
            MagicType.FullBloom, MagicType.WhiteLotus, MagicType.RedLotus,
            MagicType.SweetBrier, MagicType.FlameSplash,
            MagicType.Massacre,
        };

        /// <summary>刺客【魔法通道】技能：只在 Magic 里有实现、Attack 里没有的。
        /// 原来刺客一刀切走 Attack，这些技能 attackMagic 被忽略，等于永远放不出来。</summary>
        private static readonly HashSet<MagicType> AssassinMagicSkills = new HashSet<MagicType>
        {
            MagicType.Abyss,          // 深渊苦海
            MagicType.PoisonousCloud, // 鬼雾
            MagicType.HellFire,       // 惩罚（Magic 17069：CanAttackTarget 后按目标结算）
            MagicType.DanceOfSwallow, // 鹰击蝶舞（Magic 17106 → DanceOfSwallowEnd）
            MagicType.FlashOfLight,   // 一闪（Magic 17130：正前方 2~3 格直线 AOE，本来就有实现）
        };

        /// <summary>技能轮换窗口：刚放过的技能在这段时间内先让位给别的招（秒）。</summary>
        private const double SkillRotateSeconds = 1.5;

        /// <summary>技能门槛诊断：每个假人每个技能只记一次"等级不够"，方便定位技能为何不施放。</summary>
        private static readonly HashSet<string> SkillLevelWarned = new HashSet<string>();

        private static MagicType? PickSkill(BotEntry b, MapObject? target = null)
        {
            var p = b.Player!;
            var queue = GetAttackQueue(p.Class);

            // 诊断：该职业全部攻击技能的可放状态（未学会 / 等级不足 / 模式被过滤），每人每技能只记一次
            // 3.0.0.91：原来每次出手都全量扫 MagicInfoList（数千条）。日志本来就"每人每技能仅一次"，
            // 改为每个假人只跑一次（等级/转生变化时重置），行为等价、CPU 大降。
            if (!b.SkillDiagDone)
            {
                b.SkillDiagDone = true;
                foreach (var info in SEnvir.MagicInfoList.Binding)
                {
                    if (info == null || info.Class != p.Class) continue;
                    if (GetSkillCategory(info.Magic) != MagicCategory.Offensive) continue;

                    string? why = null;

                    if (!p.Magics.TryGetValue(info.Magic, out var um) || um == null || um.Info == null)
                        why = "未学会";
                    else if (p.Level < info.NeedLevel1)
                        why = $"需要 {info.NeedLevel1} 级（当前 {p.Level} 级）";
                    else if ((info.Mode == MagicMode.Pose || info.Mode == MagicMode.Direction)
                             && info.Magic != MagicType.ThunderKick
                             && info.Magic != MagicType.FlashOfLight
                             && info.Magic != MagicType.Massacre)
                        why = $"模式 {info.Mode}，不在自动队列";

                    // 3.0.0.96：告警去重集合改为挂在假人条目上（int 键，随假人回收，不再全局只增）
                    if (why != null && b.SkillWarned.Add((int)info.Magic))
                        SEnvir.Log($"[BOT][技能] {b.Name}({p.Class}) {info.Name} {why}");
                }
            }

            // 3.0.0.96：改用每假人复用列表 + 两遍入列，等价于原来的 Where 过滤 + OrderByDescending，
            // 不再每次出手分配 3~4 个 List 与迭代器。
            var list = b.SkillWork;
            list.Clear();

            bool meleeFirst = p.Class == MirClass.Warrior && target != null
                && Functions.Distance(p.CurrentLocation, target.CurrentLocation) <= 1;

            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var mt in queue)
                {
                    // 战士：只留"真能放出来"的技能（武器通道 + 魔法通道）
                    if (p.Class == MirClass.Warrior
                        && !(WarriorWeaponSkills.Contains(mt) || WarriorMagicSkills.Contains(mt))) continue;
                    // 刺客：只留"真能放出来"的（武器通道 + 魔法通道）
                    if (p.Class == MirClass.Assassin
                        && !(AssassinAttackSkills.Contains(mt) || AssassinMagicSkills.Contains(mt))) continue;

                    if (meleeFirst)
                    {
                        bool melee = WarriorMeleeSkills.Contains(mt);
                        if (pass == 0 && !melee) continue;
                        if (pass == 1 && melee) continue;
                    }
                    else if (pass == 1) continue;

                    list.Add(mt);
                }
            }

            // 轮换：上一次刚放过的技能挪到队尾，逼它换招；其它技能全在冷却时仍会回落到它。
            if (b.LastSkill != null && SEnvir.Now - b.LastSkillTime < TimeSpan.FromSeconds(SkillRotateSeconds))
            {
                int idx = list.IndexOf(b.LastSkill.Value);
                if (idx >= 0 && list.Count > 1)
                {
                    var last = list[idx];
                    list.RemoveAt(idx);
                    list.Add(last);
                }
            }

            foreach (var mt in list)
            {
                // 分类闸口：非攻击型永不进攻击队列；若分类表被改动导致混入，记 WARN（此日志正常应永不出现）。
                if (GetSkillCategory(mt) != MagicCategory.Offensive)
                {
                    string bad = p.Magics.TryGetValue(mt, out var badUm) && badUm?.Info != null ? badUm.Info.Name : mt.ToString();
                    SEnvir.Log($"[BOT][WARN] 技能分类异常：{bad} 被当作攻击");
                    continue;
                }
                if (GetAvailable(p, mt) == null) continue;
                // 范围技能（Block）误伤保护：只在【打怪】时生效，半径收到 1 格。
                // 原来对打人也无条件生效，而法师主力技能（地狱魔焰/火墙/冰咆哮）几乎全是 Block 型，
                // 只要落点两格内路过一个白名，法师就一发技能都放不出来 —— 玩家观感就是"假人不出技能"。
                if (target is MonsterObject && IsBlockSkill(mt) && HasWhitePlayerAround(p, target.CurrentLocation, 1)) continue;
                b.LastSkill = mt;
                b.LastSkillTime = SEnvir.Now;
                return mt;
            }
            return null;
        }

        private static bool IsBlockSkill(MagicType mt)
        {
            // 3.0.0.91：原来每次候选技能都全表扫 MagicInfoList（数千条），战斗时每秒上万次比较。
            // 技能 Mode 运行期不变，按技能缓存一次即可。
            if (_blockSkillCache.TryGetValue(mt, out bool cached)) return cached;
            bool block = SEnvir.MagicInfoList.Binding.FirstOrDefault(x => x.Magic == mt)?.Mode == MagicMode.Block;
            _blockSkillCache[mt] = block;
            return block;
        }

        private static readonly Dictionary<MagicType, bool> _blockSkillCache = new Dictionary<MagicType, bool>();

        /// <summary>落点周围 radius 格内是否有白名真人（假人/宝宝不算）。</summary>
        private static bool HasWhitePlayerAround(PlayerObject self, Point location, int radius)
        {
            var map = self?.CurrentMap;
            if (map == null) return false;

            foreach (var cell in map.GetCells(location, 0, radius, _scanCellsTiny))
            {
                if (cell?.Objects == null) continue;
                foreach (var ob in cell.Objects)
                {
                    if (ob is not PlayerObject other) continue;
                    if (other == self || other.IsBot || other.Dead) continue;
                    if (IsWhiteName(other)) return true;
                }
            }
            return false;
        }

        /// <summary>按服务端真实规则判定名字颜色：红名 PKPoint≥RedPoint；黄名 PKPoint≥50 或 Brown>0；其余白名。</summary>
        private static bool IsRedName(PlayerObject p) => p.Stats[Stat.PKPoint] >= global::Server.Envir.Config.RedPoint;
        private static bool IsYellowName(PlayerObject p) => !IsRedName(p) && (p.Stats[Stat.PKPoint] >= 50 || p.Stats[Stat.Brown] > 0);
        private static bool IsWhiteName(PlayerObject p) => !IsRedName(p) && !IsYellowName(p);

        /// <summary>日常喝药：血低喝红；法师/道士 MP 低于阈值喝蓝，战士 MP 低于 20% 也补一口。</summary>
        private static void DrinkRoutine(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;

            int hpPct = p.CurrentHP * 100 / Math.Max(1, p.Stats[Stat.Health]);
            if (hpPct < 50) DrinkPotion(b, wantMana: false);

            int mpPct = p.CurrentMP * 100 / Math.Max(1, p.Stats[Stat.Mana]);
            int threshold = p.Class == MirClass.Wizard || p.Class == MirClass.Taoist
                ? cfg.ManaPotionThresholdPct : 20;
            if (mpPct < threshold) DrinkPotion(b, wantMana: true);
        }

        private static void EnsureBotSupplies(BotEntry b)
        {
            var p = b.Player;
            if (p == null || p.Character == null) return;
            if (p.Class != MirClass.Taoist) return;

            try
            {
                // 护身符 / 毒药槽：空或数量不足就补满到 1000（配合 PlayerObject 的假人免扣逻辑，实际永不减少）
                var amuletSlot = p.Equipment[(int)EquipmentSlot.Amulet];
                if (amuletSlot == null)
                {
                    var info = SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x != null && x.ItemType == ItemType.Amulet);
                    GrantSlotItem(p, EquipmentSlot.Amulet, info, 1000);
                    if (info != null) SEnvir.Log($"[BOT] {b.Name}(Taoist) 护身符槽为空，已补 1000");
                }
                else if (amuletSlot.Count < 100)
                {
                    amuletSlot.Count = 1000;
                }

                var poisonSlot = p.Equipment[(int)EquipmentSlot.Poison];
                if (poisonSlot == null)
                {
                    var info = SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x != null && x.ItemType == ItemType.Poison);
                    GrantSlotItem(p, EquipmentSlot.Poison, info, 1000);
                    if (info != null) SEnvir.Log($"[BOT] {b.Name}(Taoist) 毒药槽为空，已补 1000");
                }
                else if (poisonSlot.Count < 100)
                {
                    poisonSlot.Count = 1000;
                }
            }
            catch (Exception ex)
            {
                // 3.0.0.96：原来完全静默，道士补不上符/毒时会表现为“不放毒不召唤”且无任何线索
                if (SEnvir.Now >= b.NextSupplyWarn)
                {
                    b.NextSupplyWarn = SEnvir.Now.AddMinutes(1);
                    SEnvir.Log($"[BOT] {b.Name}(Taoist) 补给失败：{ex.Message}");
                }
            }
        }

        private static bool DrinkPotion(BotEntry b, bool wantMana)
        {
            var p = b.Player!;
            try
            {
                for (int i = 0; i < p.Inventory.Length; i++)
                {
                    var item = p.Inventory[i];
                    if (item == null || item.Info == null) continue;
                    if (item.Info.ItemType != ItemType.Consumable || item.Info.Shape != 0) continue;

                    bool hasMp = item.Info.Stats[Stat.Mana] > 0;
                    bool hasHp = item.Info.Stats[Stat.Health] > 0;
                    if (wantMana ? !hasMp : !hasHp) continue;

                    p.ItemUse(new CellLinkInfo { GridType = GridType.Inventory, Slot = i, Count = 1 });
                    b.PotionDrinks++;
                    SEnvir.Log($"[BOT] {b.Name}({p.Class}) 喝 {item.Info.ItemName}");
                    return true;
                }
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] {b.Name} 喝药异常：{ex.Message}");
            }
            return false;
        }

        /// <summary>道士自愈（目标为空时真人链路会把 ob 回落到自身）。</summary>
        private static bool TryCastHeal(BotEntry b)
        {
            var p = b.Player!;
            if (GetAvailable(p, MagicType.Heal) == null) return false;

            p.Magic(new C.Magic
            {
                Direction = p.Direction,
                Action = MirAction.Spell,
                Type = MagicType.Heal,
                Target = p.ObjectID,
                Location = p.CurrentLocation
            });
            b.SkillCasts++;
            SEnvir.Log($"[BOT] {b.Name}({p.Class}) 施放 治愈术 → 自身");
            return true;
        }

        // ---------------- 2.2.2 Q 常驻魔法盾 / 阴阳法环 ----------------

        private static void MaintainBuffs(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;
            int threshold = Math.Max(0, cfg.BuffRenewThresholdSeconds);

            bool wantShield = p.Class == MirClass.Wizard && cfg.KeepWizardShield;
            bool wantAura = p.Class == MirClass.Taoist && cfg.KeepTaoistAura;
            if (!wantShield && !wantAura) return;

            // 施法/断档节流：3s 内不重复尝试，避免每帧刷屏
            if (b.LastBuffCast != null && SEnvir.Now - b.LastBuffCast.Value < TimeSpan.FromSeconds(3)) return;

            if (wantShield)
            {
                var buff = p.Buffs.FirstOrDefault(x => x.Type == BuffType.MagicShield);
                if (buff == null || buff.RemainingTime.TotalSeconds < threshold)
                    CastSelfBuff(b, MagicType.MagicShield, BuffType.MagicShield, "魔法盾");
            }
            if (wantAura)
            {
                var buff = p.Buffs.FirstOrDefault(x => x.Type == BuffType.CelestialLight);
                if (buff == null || buff.RemainingTime.TotalSeconds < threshold)
                    CastSelfBuff(b, MagicType.CelestialLight, BuffType.CelestialLight, "阴阳法环");
            }
        }

        private static void CastSelfBuff(BotEntry b, MagicType mt, BuffType bt, string label)
        {
            var p = b.Player!;
            var um = GetAvailable(p, mt);
            if (um == null)
            {
                b.BuffGapNote = $"{label} 断档（缺蓝）";
                if (b.LastBuffCast == null || SEnvir.Now - b.LastBuffCast.Value > TimeSpan.FromSeconds(5))
                {
                    SEnvir.Log($"[BOT] {b.Name} {label} 断档（MP 不足，喝药 {b.PotionDrinks} 次）");
                    b.LastBuffCast = SEnvir.Now;
                }
                return;
            }

            int mpBefore = p.CurrentMP;
            p.Magic(new C.Magic
            {
                Direction = p.Direction,
                Action = MirAction.Spell,
                Type = mt,
                Target = p.ObjectID,
                Location = p.CurrentLocation
            });
            b.SkillCasts++;
            b.LastBuffCast = SEnvir.Now;
            b.BuffGapNote = "";

            var buff = p.Buffs.FirstOrDefault(x => x.Type == bt);
            int rem = (int)(buff?.RemainingTime.TotalSeconds ?? 0);
            SEnvir.Log($"[BOT] {b.Name} {label} 已续（剩余 {rem}s，MP {mpBefore}→{p.CurrentMP}）");
        }

        // ---------------- 2.2.2 P 假人自动精炼 ----------------

        /// <summary>复用真人 NPCRefine 的成功率公式（假人不耗矿石/特殊件，quality 取配置固定档）。</summary>
        internal static (int Chance, int MaxChance) CalcRefineChance(UserItem weapon, RefineQuality quality)
            => CalcRefineChance(weapon.Level, quality);

        internal static (int Chance, int MaxChance) CalcRefineChance(int weaponLevel, RefineQuality quality)
        {
            int maxChance = global::Server.Envir.Config.武器精炼最大几率基数 - weaponLevel;
            int chance = global::Server.Envir.Config.武器精炼几率基数 - weaponLevel * 4;
            switch (quality)
            {
                case RefineQuality.Rush: maxChance -= 5; break;
                case RefineQuality.Quick: break;
                case RefineQuality.Standard: maxChance += 5; break;
                case RefineQuality.Careful: maxChance += 10; break;
                case RefineQuality.Precise: maxChance += 20; break;
            }
            maxChance = Math.Min(100, maxChance);
            chance = Math.Min(maxChance, chance);
            return (chance, maxChance);
        }

        private static RefineQuality ParseRefineQuality(string s)
        {
            if (Enum.TryParse<RefineQuality>((s ?? "").Trim(), true, out var q)) return q;
            return RefineQuality.Standard;
        }

        private static void ProcessForge(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;
            if (!cfg.BotWeaponForgeEnabled) return;
            if (cfg.BotWeaponForgeSuccessRate <= 0) return; // 0=只攒不锻（显式关闭自动精炼）
            if (SEnvir.Now < b.NextForgeTime) return;

            var weapon = p.Equipment[(int)EquipmentSlot.Weapon];
            if (weapon == null || weapon.Info == null) return;
            if (weapon.Refine != null) return;
            if ((weapon.Flags & UserItemFlags.NonRefinable) == UserItemFlags.NonRefinable) return;

            int limit = SEnvir.GetWeaponLimitLevel(weapon);
            if (weapon.Level >= limit) return;
            // 成长值满后真人链路才会置 Refinable 标志；标志就位才锻，不跳成长阶段
            if ((weapon.Flags & UserItemFlags.Refinable) != UserItemFlags.Refinable) return;

            var quality = ParseRefineQuality(cfg.BotWeaponForgeQuality);
            int actual = Math.Clamp(cfg.BotWeaponForgeSuccessRate, 0, 100);

            int roll = SEnvir.Random.Next(100);
            bool success = roll < actual;
            string qualityName = quality.ToString();

            b.NextForgeTime = SEnvir.Now.AddSeconds(ForgeCooldownSeconds);

            if (success)
            {
                // 复用真人 DC 档成功分支：武器攻击 +1，精炼等级 +1
                weapon.AddStat(Stat.MaxDC, 1, StatSource.Refine);
                weapon.Level++;
                weapon.StatsChanged();
                weapon.Flags &= ~UserItemFlags.Refinable;
                weapon.Flags |= UserItemFlags.Locked;
                b.LastForgeResult = $"成功 +{weapon.Level}";
                b.LastForgeTime = SEnvir.Now;
                SEnvir.Log($"[BOT] {b.Name} 武器 {weapon.Info.ItemName} 成长值满 → 锻造 成功 +1（当前 +{weapon.Level}）");
            }
            else
            {
                // 失败后果同真人：不保护不回滚，等级/属性无变化，仅清 Refinable、置 Locked
                weapon.Flags &= ~UserItemFlags.Refinable;
                weapon.Flags |= UserItemFlags.Locked;
                b.LastForgeResult = $"失败（{qualityName} 档，成功率 {actual}%，当前 +{weapon.Level}，无变化）";
                b.LastForgeTime = SEnvir.Now;
                SEnvir.Log($"[BOT] {b.Name} 武器 {weapon.Info.ItemName} 精炼 失败（{qualityName} 档，成功率 {actual}%，当前 +{weapon.Level}，无变化）");
            }
        }

        // ---------------- 2.2.2 R 真人死战模式 ----------------

        private static MapObject? ResolveVengeance(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;

            if (!cfg.VengeanceEnabled)
            {
                if (b.CombatMode != "Hunt") { b.CombatMode = "Hunt"; b.VengeanceTarget = null; }
                return null;
            }

            switch (b.CombatMode)
            {
                case "Cooldown":
                    if (b.CooldownUntil != null && SEnvir.Now < b.CooldownUntil) return null;
                    b.CombatMode = "Hunt";
                    b.CooldownUntil = null;
                    break;

                case "SafeWait":
                {
                    var t = b.VengeanceTarget;
                    if (t == null || t.Dead || t.Character == null || t.Character.Deleted || t.CurrentMap != p.CurrentMap)
                    {
                        EndVengeance(b, "目标死亡，恢复巡猎");
                        return null;
                    }
                    if (!t.InSafeZone && t.CurrentCell?.SafeZone == null)
                    {
                        b.CombatMode = "Vengeance";
                        b.SafeWaitSince = null;
                    }
                    else
                    {
                        if (b.SafeWaitSince == null) b.SafeWaitSince = SEnvir.Now;
                        if (SEnvir.Now - b.SafeWaitSince.Value > TimeSpan.FromSeconds(VengeanceSafeZoneWaitSeconds))
                        {
                            EnterCooldown(b, "目标进入安全区，守候超时");
                            return null;
                        }
                        b.State = "安全区守候";
                        StepToward(b, b.Home, true);
                        return null; // 边界外停手守候，不穿安全区、不攻击
                    }
                    break;
                }
            }

            var target = b.VengeanceTarget;
            if (b.CombatMode == "Vengeance" && target != null)
            {
                if (target.Dead || target.Character == null || target.Character.Deleted || !target.Visible)
                {
                    EndVengeance(b, "目标死亡，恢复巡猎");
                    return null;
                }
                if (target.CurrentMap != p.CurrentMap)
                {
                    EndVengeance(b, "目标换图离开");
                    return null;
                }
                if (target.InSafeZone || target.CurrentCell?.SafeZone != null)
                {
                    b.CombatMode = "SafeWait";
                    b.SafeWaitSince = SEnvir.Now;
                    SEnvir.Log($"[BOT] {b.Name} 目标进入安全区，边界守候 {VengeanceSafeZoneWaitSeconds}s");
                    return null;
                }
                if (b.VengeanceSince != null && SEnvir.Now - b.VengeanceSince.Value > TimeSpan.FromSeconds(cfg.VengeanceSeconds))
                {
                    EnterCooldown(b, "死战超时放弃");
                    return null;
                }
                int dist = Functions.Distance(p.CurrentLocation, target.CurrentLocation);
                if (!cfg.VengeanceChaseBeyondRadius && dist > cfg.FollowRadius)
                {
                    EnterCooldown(b, "追出活动半径，放弃");
                    return null;
                }
                b.TargetType = "死战";
                return target;
            }

            // 黄/红名进视野（未先动手）同样进死战
            var threat = FindNearestThreat(p, cfg.MaxTargetDistance);
            if (threat != null)
            {
                b.CombatMode = "Vengeance";
                b.VengeanceTarget = threat;
                b.VengeanceSince = SEnvir.Now;
                b.SafeWaitSince = null;
                b.CooldownUntil = null;
                string color = IsRedName(threat) ? "红名" : "黄名";
                SEnvir.Log($"[BOT] {b.Name} 视野内{color}玩家 {threat.Name} → 死战模式");
                b.TargetType = "死战";
                return threat;
            }
            return null;
        }

        private static void EndVengeance(BotEntry b, string reason)
        {
            SEnvir.Log($"[BOT] {b.Name} 死战结束：{reason}");
            b.VengeanceTarget = null;
            b.CombatMode = "Cooldown";
            b.VengeanceSince = null;
            b.SafeWaitSince = null;
            b.CooldownUntil = SEnvir.Now.AddSeconds(VengeanceCooldownSeconds);
        }

        private static void EnterCooldown(BotEntry b, string reason)
        {
            SEnvir.Log($"[BOT] {b.Name} {reason}");
            b.VengeanceTarget = null;
            b.CombatMode = "Cooldown";
            b.VengeanceSince = null;
            b.SafeWaitSince = null;
            b.CooldownUntil = SEnvir.Now.AddSeconds(VengeanceCooldownSeconds);
        }

        private static PlayerObject? FindNearestThreat(PlayerObject p, int radius)
        {
            var map = p.CurrentMap;
            if (map == null) return null;
            PlayerObject? best = null;
            int bestDist = int.MaxValue;
            foreach (var cell in map.GetCells(p.CurrentLocation, 0, radius, _scanCellsInner))
            {
                if (cell?.Objects == null) continue;
                foreach (var ob in cell.Objects)
                {
                    if (ob is not PlayerObject other) continue;
                    if (other == p || other.IsBot || other.Dead || !other.Visible) continue;
                    if (other.GameMaster || other.Character == null || other.Character.Deleted) continue;
                    if (p.InSafeZone || other.InSafeZone || other.CurrentCell?.SafeZone != null) continue;
                    if (!IsRedName(other) && !IsYellowName(other)) continue;
                    int d = Functions.Distance(p.CurrentLocation, other.CurrentLocation);
                    if (d < bestDist) { bestDist = d; best = other; }
                }
            }
            return best;
        }

        /// <summary>道士召唤宝宝（自我定位 Pose 技能）。</summary>
        private static bool TrySummon(BotEntry b)
        {
            var p = b.Player!;
            MagicType? mt = null;
            foreach (var s in TaoistSummonSkills)
            {
                if (GetAvailable(p, s) != null) { mt = s; break; }
            }
            if (mt == null) return false;

            p.Magic(new C.Magic
            {
                Direction = p.Direction,
                Action = MirAction.Spell,
                Type = mt.Value,
                Target = p.ObjectID,
                Location = p.CurrentLocation
            });
            b.SkillCasts++;
            SEnvir.Log($"[BOT] {b.Name}({p.Class}) 施放 {p.Magics[mt.Value].Info.Name}（召唤宝宝）");
            return true;
        }

        /// <summary>刺客召唤傀儡（SummonPuppet）：神机妙算 / 影魅乱舞 是它的加成被动，
        /// 只有真的召唤出来，960/440 这两个技能才有实际意义。</summary>
        private static bool TrySummonPuppet(BotEntry b)
        {
            var p = b.Player!;
            if (SEnvir.Now < b.NextSummonPuppet) return false;
            if (GetAvailable(p, MagicType.SummonPuppet) == null) return false;
            if (p.Pets.Count >= 4) return false;

            b.NextSummonPuppet = SEnvir.Now.AddSeconds(15);

            p.Magic(new C.Magic
            {
                Direction = p.Direction,
                Action = MirAction.Spell,
                Type = MagicType.SummonPuppet,
                Target = p.ObjectID,
                Location = p.CurrentLocation
            });
            b.SkillCasts++;
            SEnvir.Log($"[BOT] {b.Name}({p.Class}) 施放 {p.Magics[MagicType.SummonPuppet].Info.Name}（召唤分身）");
            return true;
        }

        /// <summary>按职业分派攻击目标：近战贴脸打、远程站桩施法、法师风筝、刺客打一下退半步。</summary>
        private static void EngageTarget(BotEntry b, MapObject target)
        {
            var p = b.Player!;
            var cfg = Config;

            if (target is PlayerObject playerTarget)
            {
                b.State = $"打人({playerTarget.Name})";
                if (IsRedName(playerTarget) || IsYellowName(playerTarget))
                {
                    string color = IsRedName(playerTarget) ? "红名" : "黄名";
                    SEnvir.Log($"[BOT] {b.Name}({p.Class}) 锁定 {color}玩家 {playerTarget.Name} lv{playerTarget.Level}");
                }
                else if (IsRetaliating(b, playerTarget))
                {
                    SEnvir.Log($"[BOT] {b.Name}({p.Class}) 锁定 白名(反击)玩家 {playerTarget.Name} lv{playerTarget.Level}");
                }
            }
            else if (target is MonsterObject monsterTarget)
            {
                string tname = monsterTarget.MonsterInfo?.MonsterName ?? "";
                b.State = string.IsNullOrEmpty(tname) ? "打怪" : $"打怪({tname})";
            }
            else
                b.State = "攻击";

            // 追击超时：同一目标接战超过 ChaseTimeoutSeconds 仍未接近 → 换目标，不死磕隔墙/对岸
            if (b.LastTarget != target)
            {
                b.LastTarget = target;
                b.EngageSince = SEnvir.Now;
            }
            else if (b.EngageSince != null && SEnvir.Now - b.EngageSince.Value > TimeSpan.FromSeconds(cfg.ChaseTimeoutSeconds))
            {
                SEnvir.Log($"[BOT] {b.Name} 追击 {target.Name} 超时 {cfg.ChaseTimeoutSeconds}s，换目标");
                b.LastTarget = null;
                b.EngageSince = null;
                b.CachedPath = null;
                return;
            }

            b.LastCombatTime = SEnvir.Now;
            if (b.IsBound) b.LastOwnerTargetTime = SEnvir.Now;

            int dist = Functions.Distance(p.CurrentLocation, target.CurrentLocation);
            var dir = Functions.DirectionFromPoint(p.CurrentLocation, target.CurrentLocation);

            switch (p.Class)
            {
                case MirClass.Warrior:
                    WarriorEngage(b, target, dist, dir);
                    break;
                case MirClass.Wizard:
                    WizardEngage(b, target, dist, dir);
                    break;
                case MirClass.Taoist:
                    TaoistEngage(b, target, dist, dir);
                    break;
                case MirClass.Assassin:
                    AssassinEngage(b, target, dist, dir);
                    break;
            }

            UpdateStuck(b, target);
        }

        private static bool Adjacent(PlayerObject p, MapObject target)
        {
            var dir = Functions.DirectionFromPoint(p.CurrentLocation, target.CurrentLocation);
            int ex = p.CurrentLocation.X + Functions.Move(Point.Empty, dir).X;
            int ey = p.CurrentLocation.Y + Functions.Move(Point.Empty, dir).Y;
            return ex == target.CurrentLocation.X && ey == target.CurrentLocation.Y;
        }

        /// <summary>战士出手：按技能通道分派。武器通道走 Attack（并替假人打开蓄力开关），魔法通道走 Magic。</summary>
        private static void WarriorUseSkill(BotEntry b, MapObject target, MagicType mt, MirDirection dir)
        {
            var p = b.Player!;

            if (WarriorMagicSkills.Contains(mt))
            {
                if (!p.CanCast) return;
                p.Magic(new C.Magic
                {
                    Direction = dir,
                    Action = MirAction.Spell,
                    Type = mt,
                    Target = target.ObjectID,
                    Location = target.CurrentLocation
                });
                b.SkillCasts++;
                LogCast(b, mt, target);
                return;
            }

            // 攻杀/烈火/翔空/莲月要靠"蓄力开关"（真人按技能键点亮），假人不按键就永远是关的，
            // 结果 attackMagic 传进去也被忽略、只剩平砍。这里每次出手前直接点亮。
            p.CanPowerAttack = true;
            p.CanFlamingSword = true;
            p.CanDragonRise = true;
            p.CanBladeStorm = true;

            p.Attack(dir, mt);
            b.SkillCasts++;
            LogCast(b, mt, target);
        }

        private static void WarriorEngage(BotEntry b, MapObject target, int dist, MirDirection dir)
        {
            var p = b.Player!;

            if (dist <= 1 && Adjacent(p, target))
            {
                // 出手时间锁没解开就本 tick 让位，避免"日志有攻击、画面无动作"
                if (!p.CanAttack) return;

                var mt = PickSkill(b, target);
                if (mt.HasValue)
                {
                    WarriorUseSkill(b, target, mt.Value, dir);
                }
                else
                {
                    p.Attack(dir, MagicType.None);
                    b.NormalAttacks++;
                }
                return;
            }

            StepToward(b, target.CurrentLocation, true);
        }

        private static void WizardEngage(BotEntry b, MapObject target, int dist, MirDirection dir)
        {
            var p = b.Player!;
            var cfg = Config;

            int mpPct = p.CurrentMP * 100 / Math.Max(1, p.Stats[Stat.Mana]);

            // 怪/人贴脸：先打一发，打不出去才后撤。
            // 原来这里无条件 StepAway，法师被贴身追时只会一直逃、永远不出手（表现为“法师假人不还手”）。
            if (dist <= cfg.WizardKiteDistance)
            {
                var closeMt = PickSkill(b, target);
                if (closeMt.HasValue && p.CurrentMP > 0)
                {
                    CastRanged(b, target, closeMt.Value);
                    return;
                }

                StepAway(b, target.CurrentLocation);
                return;
            }

            // 超出远程射程：走近到射程内。
            if (dist > cfg.RangedCastRange)
            {
                StepToward(b, target.CurrentLocation, true);
                return;
            }

            var mt = PickSkill(b, target);
            if (mt.HasValue)
            {
                CastRanged(b, target, mt.Value);
                return;
            }

            // 没技能可用：MP 耗尽且背包无蓝药 → 才允许贴身平砍兜底；其余情况原地等冷却，不主动贴脸。
            if (p.CurrentMP <= 0 && !HasPotion(p, true))
            {
                if (dist <= 1)
                {
                    p.Attack(dir, MagicType.None);
                    b.NormalAttacks++;
                    ThrottledFallbackLog(b, "MP 耗尽无药 → 平砍兜底");
                }
                else
                {
                    StepToward(b, target.CurrentLocation, true);
                }
                return;
            }

            // 技能全在冷却：贴脸时用平砍补一刀（法师平砍虽弱，也比原地站着不动、让玩家以为"假人不出手"强）；
            // 中远距离仍原地等冷却，不主动贴脸。
            if (dist <= 1 && p.CanAttack)
            {
                p.Attack(dir, MagicType.None);
                b.NormalAttacks++;
                return;
            }

            // 冷却中：在射程内就站住等，不追上去贴脸。
            if (mpPct >= cfg.ManaPotionThresholdPct && dist <= cfg.RangedCastRange) return;
            StepToward(b, target.CurrentLocation, true);
        }

        private static void TaoistEngage(BotEntry b, MapObject target, int dist, MirDirection dir)
        {
            var p = b.Player!;
            var cfg = Config;

            // 迷魂大法（323）：接战先控一手——目标未中迷魂、冷却与蓝量允许时先丢一次，再走正常输出
            if (target is MonsterObject charmTarget
                && charmTarget.PetOwner == null
                && charmTarget.MonsterInfo != null
                && !charmTarget.MonsterInfo.IsBoss
                && charmTarget.CurrentHP > 0
                && !charmTarget.PoisonList.Any(x => x.Type == PoisonType.Charm)
                && p.Magics.TryGetValue(MagicType.Scarecrow, out var charmMagic)
                && charmMagic != null && charmMagic.Info != null
                && charmMagic.Level > 0
                && p.Level >= charmMagic.Info.NeedLevel1
                && SEnvir.Now >= charmMagic.Cooldown
                && charmMagic.Cost <= p.CurrentMP)
            {
                CastRanged(b, target, MagicType.Scarecrow);
                return;
            }

            if (dist <= 1)
            {
                // 被贴脸也先还一手（符/毒），实在放不出来才后退。
                // 原来这里无条件 StepAway，道士被贴身追时只会一直跑，玩家观感就是"道士假人不打人"。
                var closeMt = PickSkill(b, target);
                if (closeMt.HasValue)
                {
                    CastRanged(b, target, closeMt.Value);
                    return;
                }

                if (p.CanAttack)
                {
                    p.Attack(dir, MagicType.None);
                    b.NormalAttacks++;
                    return;
                }

                StepAway(b, target.CurrentLocation);
                return;
            }

            if (dist > cfg.RangedCastRange)
            {
                StepToward(b, target.CurrentLocation, true);
                return;
            }

            var mt = PickSkill(b, target);
            if (mt.HasValue)
            {
                CastRanged(b, target, mt.Value);
                return;
            }

            // 符/毒用尽或技能冷却：原地等，不贴脸；实在贴脸了才平砍。
            if (dist <= 1)
            {
                p.Attack(dir, MagicType.None);
                b.NormalAttacks++;
            }
        }

        private static void AssassinEngage(BotEntry b, MapObject target, int dist, MirDirection dir)
        {
            var p = b.Player!;

            if (dist <= 1 && Adjacent(p, target))
            {
                var mt = PickSkill(b, target);
                if (mt.HasValue)
                {
                    if (AssassinMagicSkills.Contains(mt.Value))
                        CastRanged(b, target, mt.Value);
                    else
                    {
                        p.Attack(dir, mt.Value);
                        b.SkillCasts++;
                        LogCast(b, mt.Value, target);
                    }
                }
                else
                {
                    p.Attack(dir, MagicType.None);
                    b.NormalAttacks++;
                }

                // 打一下退半步，不原地平砍
                StepAway(b, target.CurrentLocation);
                return;
            }

            StepToward(b, target.CurrentLocation, true);
        }

        private static void CastRanged(BotEntry b, MapObject target, MagicType mt)
        {
            var p = b.Player!;

            // 魔法锁没解开时不要"假施放"：原来这里无条件调用 p.Magic 并写日志，
            // 实际只是塞进 DelayedAction 排队，玩家屏幕上什么都看不到，日志却在刷"施放"。
            if (!p.CanCast) return;

            var dir = Functions.DirectionFromPoint(p.CurrentLocation, target.CurrentLocation);

            p.Magic(new C.Magic
            {
                Direction = dir,
                Action = MirAction.Spell,
                Type = mt,
                Target = target.ObjectID,
                Location = target.CurrentLocation
            });
            b.SkillCasts++;
            LogCast(b, mt, target);
        }

        private static void LogCast(BotEntry b, MagicType mt, MapObject target)
        {
            var p = b.Player!;
            string mname = p.Magics.TryGetValue(mt, out var um) && um?.Info != null ? $"{um.Info.Name}({um.Level}级)" : mt.ToString();
            b.CurrentAttackSkill = mname;
            string tname = target is MonsterObject mon ? (mon.MonsterInfo?.MonsterName ?? "")
                : target is PlayerObject pl ? pl.Name : "";
            SEnvir.Log($"[BOT] {b.Name}({p.Class}) 施放 {mname} → {tname}");
        }

        /// <summary>假人打真人的结果取证：命中/闪避/格挡 + 实际伤害 + 目标剩余血量 + 目标防御属性。
        /// 每只假人 2 秒最多一条，避免刷屏。用来判断"打不到"是没打中、减伤到 0，还是根本没落到目标身上。</summary>
        /// <summary>3.0.0.96：最近一次按 PlayerObject 命中的假人条目（假人连续输出时免去每次线性扫 Entries）</summary>
        private static BotEntry? _lastPvpEntry;

        private static BotEntry? ResolveBotEntry(PlayerObject bot)
        {
            var cached = _lastPvpEntry;
            if (cached != null && ReferenceEquals(cached.Player, bot)) return cached;
            BotEntry? e;
            lock (Sync) e = Entries.FirstOrDefault(x => x.Player == bot);
            if (e != null) _lastPvpEntry = e;
            return e;
        }

        public static void LogPvPResult(PlayerObject? bot, PlayerObject? victim, int damage, string cause)
        {
            if (bot == null || victim == null || !bot.IsBot || victim.IsBot) return;
            try
            {
                var e = ResolveBotEntry(bot);
                if (e == null) return;
                if (e.LastHitLog != null && SEnvir.Now - e.LastHitLog.Value < TimeSpan.FromSeconds(2)) return;
                e.LastHitLog = SEnvir.Now;
                SEnvir.Log($"[BOT-PVP] {bot.Name}(lv{bot.Level}) → {victim.Name}(lv{victim.Level}) {cause} 伤害={damage}，目标 HP {victim.CurrentHP}/{victim.Stats[Stat.Health]}，距离={Functions.Distance(bot.CurrentLocation, victim.CurrentLocation)}｜目标防御 AC={victim.GetAC()} MR={victim.GetMR()} 减伤={victim.Stats[Stat.DamageReduction]}% 物抗={victim.Stats[Stat.PhysicalResistance]}");
            }
            catch (Exception ex) { SEnvir.Log($"[BOT-PVP] 记录异常：{ex.Message}"); }
        }

        /// <summary>魔法伤害在出手方就被目标魔防/抗性扣成 0 时记一条（传染这类走 MagicAttack 的技能不会进 Attacked，命中日志抓不到）。</summary>
        public static void LogPvPBlocked(PlayerObject? bot, MapObject? victim, int rawPower, Element element)
        {
            if (bot == null || victim == null || !bot.IsBot || !(victim is PlayerObject vp) || vp.IsBot) return;
            try
            {
                var e = ResolveBotEntry(bot);
                if (e == null) return;
                if (e.LastHitLog != null && SEnvir.Now - e.LastHitLog.Value < TimeSpan.FromSeconds(2)) return;
                e.LastHitLog = SEnvir.Now;
                SEnvir.Log($"[BOT-PVP] {bot.Name}(lv{bot.Level}) → {vp.Name}(lv{vp.Level}) 伤害被抗性清零 原始={rawPower} 元素={element}，目标 MR={vp.GetMR()} 减伤={vp.Stats[Stat.DamageReduction]}% 物抗={vp.Stats[Stat.PhysicalResistance]}，距离={Functions.Distance(bot.CurrentLocation, vp.CurrentLocation)}");
            }
            catch (Exception ex) { SEnvir.Log($"[BOT-PVP] 记录异常：{ex.Message}"); }
        }

        private static bool HasPotion(PlayerObject p, bool wantMana)
        {
            foreach (var item in p.Inventory)
            {
                if (item == null || item.Info == null) continue;
                if (item.Info.ItemType != ItemType.Consumable || item.Info.Shape != 0) continue;
                if (wantMana ? item.Info.Stats[Stat.Mana] > 0 : item.Info.Stats[Stat.Health] > 0) return true;
            }
            return false;
        }

        private static void ThrottledFallbackLog(BotEntry b, string reason)
        {
            var now = SEnvir.Now;
            if (b.LastFallbackLog != null && (now - b.LastFallbackLog.Value).TotalSeconds < 3) return;
            b.LastFallbackLog = now;
            SEnvir.Log($"[BOT] {b.Name}({b.Player!.Class}) {reason}");
        }

        /// <summary>朝远离威胁的方向退一格；被挡再左右试。</summary>
        // ---------------- 2.2.2 I 寻路（BFS，预算/缓存/节流） ----------------

        /// <summary>8 个方向的邻格偏移（与 MirDirection 0..7 对应）。</summary>
        private static readonly Point[] DirOffsets =
        {
            new(0, -1), new(1, -1), new(1, 0), new(1, 1),
            new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)
        };

        /// <summary>
        /// 同图 BFS 寻路。节点预算 ≤ budget、单次 ≤5ms；目标格可能被目标自身占位，
        /// BFS 把目标格视为可闭合，路径走到目标相邻格即止。返回不含起点的有序路径；不可达/超预算返回 null。
        /// 可走判定一律走 <see cref="PlayerObject.CanStandAt"/>（与 Move 同源）。
        /// </summary>
        // 3.0.0.93：寻路工作集复用。FindPath 在战斗里每秒调用几十次（选怪可达性 + 追击），
        // 原来每次 new HashSet / Dictionary / Queue（按预算数千节点 = 上百 KB 临时垃圾），
        // 是假人活动时分配速率的主要来源。全部改为 Clear 复用（Point 是结构体，无装箱）。
        private static readonly HashSet<Point> _pathVisited = new HashSet<Point>();
        private static readonly Dictionary<Point, Point> _pathParent = new Dictionary<Point, Point>();
        private static readonly Queue<Point> _pathQueue = new Queue<Point>();

        private static List<Point>? FindPath(PlayerObject p, Point start, Point goal, int budget, int deadlineMs = 5)
        {
            var map = p.CurrentMap;
            if (map == null) return null;
            if (start == goal) return new List<Point>();

            var visited = _pathVisited; visited.Clear(); visited.Add(start);
            var parent = _pathParent; parent.Clear();
            var queue = _pathQueue; queue.Clear();
            queue.Enqueue(start);
            int nodes = 0;
            DateTime deadline = SEnvir.Now.AddMilliseconds(deadlineMs);

            bool reached = false;
            while (queue.Count > 0 && nodes < budget && SEnvir.Now < deadline)
            {
                Point cur = queue.Dequeue();
                nodes++;

                if (cur == goal) { reached = true; break; }

                for (int d = 0; d < 8; d++)
                {
                    Point nxt = new Point(cur.X + DirOffsets[d].X, cur.Y + DirOffsets[d].Y);
                    if (visited.Contains(nxt)) continue;
                    // 3.0.0.96：先做边界检查再问 CanStandAt，越界点不再触发格子查询
                    if (nxt.X < 0 || nxt.Y < 0 || nxt.X >= map.Width || nxt.Y >= map.Height) continue;
                    if (nxt != goal && !p.CanStandAt(nxt)) continue; // 目标格自身占位不挡路

                    visited.Add(nxt);
                    parent[nxt] = cur;
                    queue.Enqueue(nxt);
                    if (nxt == goal) { reached = true; break; }
                }
                if (reached) break;
            }

            if (!reached || !parent.ContainsKey(goal)) return null;

            var path = new List<Point>();
            Point back = goal;
            while (back != start)
            {
                path.Add(back);
                back = parent[back];
            }
            path.Reverse();
            return path;
        }

        /// <summary>目标在预算内是否可到达（供选怪过滤隔墙/对岸目标，不死磕）。</summary>
        private static bool IsReachable(PlayerObject p, Point goal, int budget)
        {
            if (p.CurrentMap == null) return false;
            if (Functions.Distance(p.CurrentLocation, goal) <= 1) return true;
            // 3.0.0.96：可达性探测只给 1ms（原来沿用 5ms 预算，选怪时对多个候选逐次跑，最坏几十毫秒卡主线程）
            return FindPath(p, p.CurrentLocation, goal, budget, 1) != null;
        }

        private static void StepAway(BotEntry b, Point threat)
        {
            var p = b.Player!;
            var dir = Functions.DirectionFromPoint(threat, p.CurrentLocation);
            var before = p.CurrentLocation;

            p.Move(dir, 1);
            if (p.CurrentLocation != before) return;

            p.Move(Functions.ShiftDirection(dir, 1), 1);
            if (p.CurrentLocation != before) return;

            p.Move(Functions.ShiftDirection(dir, -1), 1);
        }

        /// <summary>卡住检测 + 分级脱困。连续 StuckTimeoutSeconds 无位移即判定卡住；一级随机走位，二级同图传送，三级换图。脱困最小间隔 EscapeDebounceSeconds 防抖。</summary>
        private static void UpdateStuck(BotEntry b, MapObject target)
        {
            var p = b.Player!;
            var cfg = Config;
            var here = p.CurrentLocation;

            bool moved = b.PrevLocation == null || b.PrevLocation.Value != here;
            if (moved)
            {
                b.StuckSince = null;
                b.LastProgressTime = SEnvir.Now;
                if (b.EscapeLevel > 0) b.EscapeLevel = 0;
            }
            b.PrevLocation = here;

            bool still = b.LastSeenLocation.HasValue && b.LastSeenLocation.Value == here;
            if (!still)
            {
                b.StuckSince = null;
                b.LastSeenLocation = here;
                return;
            }

            if (b.StuckSince == null)
            {
                b.StuckSince = SEnvir.Now;
                return;
            }

            double stuckSec = (SEnvir.Now - b.StuckSince.Value).TotalSeconds;
            if (stuckSec < cfg.StuckTimeoutSeconds) return;

            // 防抖：同一假人两次脱困最小间隔
            if (b.LastEscapeTime != null && SEnvir.Now - b.LastEscapeTime < TimeSpan.FromSeconds(cfg.EscapeDebounceSeconds)) return;

            EscapeGraded(b, target, stuckSec);
        }

        /// <summary>在 center 周边 [minR,maxR] 环带内找一个可站立、非安全区、无占位的格子；找不到返回 Point.Empty。</summary>
        private static Point FindStandableNear(PlayerObject p, Point center, int minR, int maxR, int attempts = 25)
        {
            var map = p.CurrentMap;
            if (map == null) return Point.Empty;
            for (int i = 0; i < attempts; i++)
            {
                double angle = SEnvir.Random.NextDouble() * Math.PI * 2;
                int dist = minR + SEnvir.Random.Next(Math.Max(1, maxR - minR + 1));
                int x = Math.Max(0, Math.Min(map.Width - 1, center.X + (int)Math.Round(Math.Cos(angle) * dist)));
                int y = Math.Max(0, Math.Min(map.Height - 1, center.Y + (int)Math.Round(Math.Sin(angle) * dist)));
                Point test = new Point(x, y);
                if (!p.CanStandAt(test)) continue;
                var cell = map.GetCell(test);
                if (cell == null || cell.SafeZone != null) continue;
                return test;
            }
            return Point.Empty;
        }

        /// <summary>分级脱困：一级方向走位 → 二级同图就近传送 → 三级放宽落点/换图练级。每级记日志，逐级升级。</summary>
        private static void EscapeGraded(BotEntry b, MapObject target, double stuckSec)
        {
            var p = b.Player!;
            var cfg = Config;
            var here = p.CurrentLocation;
            b.LastEscapeTime = SEnvir.Now;
            b.StuckCount++;

            // 一级：优先朝目标方向 ±90° 内随机走 1~3 步，其余方向兜底
            Point goal = target != null ? target.CurrentLocation : here;
            var baseDir = Functions.DirectionFromPoint(here, goal);
            // 3.0.0.96：静态复用缓冲 + 位图去重 + Fisher-Yates，去掉每次脱困的 List/Distinct/OrderBy 分配
            var candidates = _escapeDirs;
            int count = 0;
            int seen = 0;
            for (int s = -1; s <= 1; s++)
            {
                var dir = Functions.ShiftDirection(baseDir, s);
                int bit = 1 << (int)dir;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                candidates[count++] = dir;
            }
            for (int d = 0; d < 8; d++)
            {
                int bit = 1 << d;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                candidates[count++] = (MirDirection)d;
            }
            for (int i = count - 1; i > 0; i--)
            {
                int j = SEnvir.Random.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }

            for (int ci = 0; ci < count; ci++)
            {
                var dir = candidates[ci];
                var before = p.CurrentLocation;
                int steps = 1 + SEnvir.Random.Next(3);
                for (int s = 0; s < steps; s++)
                {
                    p.Move(dir, 1);
                    if (p.CurrentLocation == before) break;
                }
                if (p.CurrentLocation != before)
                {
                    b.EscapeLevel = 1;
                    b.StuckSince = SEnvir.Now;
                    b.LastSeenLocation = p.CurrentLocation;
                    b.LastProgressTime = SEnvir.Now;
                    b.CachedPath = null;
                    SEnvir.Log($"[BOT] {b.Name} 卡住 {stuckSec:F1}s（角落 {here.X},{here.Y}），随机脱困 → {p.CurrentLocation.X},{p.CurrentLocation.Y}");
                    return;
                }
            }

            // 二级：同图周边 5~10 格搜可站立点传送
            Point loc = FindStandableNear(p, here, 5, 10);
            if (loc != Point.Empty)
            {
                string err = p.Teleport(p.CurrentMap!, loc, beForced: true);
                if (string.IsNullOrEmpty(err))
                {
                    b.EscapeLevel = 2;
                    b.StuckSince = SEnvir.Now;
                    b.LastSeenLocation = p.CurrentLocation;
                    b.LastProgressTime = SEnvir.Now;
                    b.CachedPath = null;
                    SEnvir.Log($"[BOT] {b.Name} 一级脱困失败，二级就近传送 → {loc.X},{loc.Y}");
                    return;
                }
            }

            // 三级：连续失败或 30s 无进展 → 放宽到同图任意可站立点；仍不行走自动传送接口换图练级
            bool noProgress = b.LastProgressTime == null || (SEnvir.Now - b.LastProgressTime.Value).TotalSeconds >= 30;
            if (b.EscapeLevel >= 3 || noProgress)
            {
                Point wide = FindStandableNear(p, here, 1, 30, 40);
                if (wide != Point.Empty)
                {
                    string err = p.Teleport(p.CurrentMap!, wide, beForced: true);
                    if (string.IsNullOrEmpty(err))
                    {
                        b.EscapeLevel = 3;
                        b.StuckSince = SEnvir.Now;
                        b.LastSeenLocation = p.CurrentLocation;
                        b.LastProgressTime = SEnvir.Now;
                        b.CachedPath = null;
                        SEnvir.Log($"[BOT] {b.Name} 连续脱困失败，三级放宽落点 → {wide.X},{wide.Y}");
                        return;
                    }
                }

                if (ConsiderAutoTravel(b))
                {
                    b.EscapeLevel = 3;
                    SEnvir.Log($"[BOT] {b.Name} 三级脱困：同图无落点，换图练级");
                    return;
                }
            }

            // 还没到三级条件：记一次失败，下次脱困继续升级
            b.EscapeLevel = Math.Max(2, b.EscapeLevel + 1);
            b.LastTarget = null;
            SEnvir.Log($"[BOT] {b.Name} 脱困尝试未脱离（级别 {b.EscapeLevel}），清空目标重选");
        }

        /// <summary>假人死亡回调：2.2.1 口径——假人不掉落任何装备/物品，仅记死亡次数与日志。</summary>
        public static void NotifyBotDeath(PlayerObject bot)
        {
            if (bot == null) return;
            int eq = CountEquipment(bot);
            lock (Sync)
            {
                var e = Entries.FirstOrDefault(x => x.Player == bot);
                if (e != null)
                {
                    e.DeathCount++;
                    e.LastDeathTime = SEnvir.Now;
                    SEnvir.Log($"[BOT] {bot.Name} 死亡（假人不掉落，装备保留 {eq} 件）");
                    return;
                }
            }
            SEnvir.Log($"[BOT] {bot.Name} 死亡（假人不掉落，装备保留 {eq} 件）");
        }

        /// <summary>攻击模式状态机（3.0.0.97）：平时 Peace 只打怪，被真人攻击或锁定黄/红名时临时 All。
        /// 目的：让"不打白名"落到 AttackMode 这一层，范围技能（焰天火雨等按落点随机抓目标）也跟着受控。</summary>
        private static void SyncAttackMode(BotEntry b)
        {
            var p = b.Player;
            if (p == null) return;

            if (!Config.AttackPlayers)
            {
                if (p.AttackMode != AttackMode.Peace) p.AttackMode = AttackMode.Peace;
                return;
            }

            // 已经是 Peace 就不用往回收，切 All 只发生在"被攻击"和"选中黄红名"这两个时刻
            if (p.AttackMode == AttackMode.Peace) return;

            bool keepAll = false;

            lock (Sync)
            {
                var now = SEnvir.Now;
                if (b.Retaliation.Count > 0)
                {
                    List<PlayerObject>? stale = null;
                    foreach (var kv in b.Retaliation)
                    {
                        var h = kv.Key;
                        if (h == null || h.Node == null || h.Dead || now > kv.Value)
                        {
                            (stale ??= new List<PlayerObject>()).Add(h);
                            continue;
                        }
                        keepAll = true;
                    }
                    if (stale != null)
                        foreach (var h in stale)
                            if (h != null) b.Retaliation.Remove(h);
                }
            }

            if (!keepAll)
            {
                if (b.VengeanceTarget is PlayerObject vt && vt.Node != null && !vt.Dead && !vt.IsBot
                    && (IsRedName(vt) || IsYellowName(vt)))
                    keepAll = true;
                else if (b.LastTarget is PlayerObject lt && lt.Node != null && !lt.Dead && !lt.IsBot
                    && (IsRedName(lt) || IsYellowName(lt)))
                    keepAll = true;
            }

            if (!keepAll && p.AttackMode != AttackMode.Peace) p.AttackMode = AttackMode.Peace;
        }

        private static MapObject? FindTarget(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;
            var map = p.CurrentMap;
            if (map == null) return null;

            // 目标刷新降频到 1 秒一次；窗口内沿用当前目标，避免每帧局部扫描
            if (b.NextTargetCheck > SEnvir.Now) return b.LastTarget;
            b.NextTargetCheck = SEnvir.Now.AddMilliseconds(1000);

            // 3.0.0.91：候选表与格子表改为复用缓冲，消除每秒/每假人的大块临时分配
            var monsterCands = _monsterCands;
            var ryCands = _ryCands;
            monsterCands.Clear();
            ryCands.Clear();

            // 3.0.0.96：先一次性收集同图真人坐标；原来对每只怪做 7×7 格扫描（6 假人×每秒×几十候选×49 格）
            _humanPoints.Clear();
            foreach (var pl in SEnvir.Players)
            {
                if (pl == null || pl.IsBot || pl.Dead || pl.Character == null) continue;
                if (pl.CurrentMap != map) continue;
                _humanPoints.Add(pl.CurrentLocation);
            }

            var cells = map.GetCells(p.CurrentLocation, 0, cfg.MaxTargetDistance, _scanCellsOuter);
            foreach (var cell in cells)
            {
                if (cell?.Objects == null) continue;

                foreach (var ob in cell.Objects)
                {
                    if (ob is MonsterObject mon)
                    {
                        if (!cfg.AttackMonsters) continue;
                        if (mon.Dead || mon.CurrentHP <= 0) continue;
                        if (mon.PetOwner != null || mon.Master != null) continue;      // 别人的宝宝不打
                        if (mon.Level > p.Level + cfg.MaxTargetLevelGap) continue;
                        if (mon.CurrentCell?.SafeZone != null) continue;               // 安全区里的不打

                        int monDist = Functions.Distance(p.CurrentLocation, mon.CurrentLocation);
                        if (monDist > cfg.MaxTargetDistance) continue;

                        // 抢怪：真人（非假人）正在攻击的怪，或真人周围 6 格内的怪
                        PlayerObject? expPlayer = mon.EXPOwner;
                        bool nearWhitePlayer = false;
                        for (int hi = 0; hi < _humanPoints.Count; hi++)
                        {
                            if (Functions.Distance(_humanPoints[hi], mon.CurrentLocation) <= 6)
                            {
                                nearWhitePlayer = true;
                                break;
                            }
                        }

                        bool contested = cfg.ContestWhiteMonsters
                            && ((expPlayer != null && !expPlayer.IsBot) || nearWhitePlayer);

                        if (expPlayer != null && !expPlayer.IsBot && !contested) continue; // 开关关时真人怪不碰

                        monsterCands.Add((mon, monDist, contested));
                        continue;
                    }

                    if (ob is PlayerObject other)
                    {
                        if (!cfg.AttackPlayers) continue;
                        if (other == p || other.IsBot) continue;                       // 假人之间不内斗
                        if (other.Dead || other.CurrentHP <= 0 || !other.Visible) continue;
                        if (other.GameMaster) continue;
                        if (other.Character == null || other.Character.Deleted) continue;
                        if (p.InSafeZone || other.InSafeZone) continue;
                        if (other.CurrentCell?.SafeZone != null) continue;

                        bool red = IsRedName(other);
                        bool yellow = IsYellowName(other);
                        bool retaliating = !red && !yellow && IsRetaliating(b, other);

                        if (red || yellow)
                        {
                            // 黄/红名：已主动开红，绕过 MinTargetPlayerLevel 低等级保护
                            if (!cfg.AggroRedYellow) continue;
                        }
                        else
                        {
                            // 白名：不主动攻击；仅在反击时间窗内对先动手的玩家还手（2.2 既有规则不变）
                            if (!retaliating) continue;
                        }

                        // 注意：这里刻意不再套 PvPMaxLevelGap。
                        // 原来一律限"等级差 ≤3"，导致 35 级假人根本选不中 80+ 级玩家，
                        // 表现为"法师假人不打黄名""假人贴着玩家却不动手"。
                        // 黄红名和先动手的反击目标都不该看等级差。

                        int playerDist = Functions.Distance(p.CurrentLocation, other.CurrentLocation);
                        if (playerDist > cfg.MaxTargetDistance) continue;

                        if (red || yellow || retaliating)
                        {
                            ryCands.Add((other, playerDist, red ? "红名" : yellow ? "黄名" : "白名(反击)"));
                        }
                    }
                }
            }

            // 可达性过滤：隔墙/对岸目标不死磕，按距离就近挑同图可达的；优先级 黄/红名 > 抢怪 > 普通怪
            // 3.0.0.93：改为"按距离升序逐个试可达、命中即停"。原实现遍历候选时对每个更近的都跑一次 BFS，
            // 结果等价（都是距离最小的可达项），但最坏要跑 N 次寻路；升序版通常 1~2 次就命中。
            int budget = cfg.PathBudgetNodes;

            int ryCount = ryCands.Count;
            _ryTriedStamp++;
            if (_ryTriedStamp == int.MaxValue) { Array.Clear(_ryTried); _ryTriedStamp = 1; }
            for (int pass = 0; pass < ryCount; pass++)
            {
                int idx = -1, bestD = int.MaxValue;
                for (int i = 0; i < ryCount; i++)
                {
                    if (_ryTried.Length <= i) Array.Resize(ref _ryTried, i + 32);
                    if (_ryTried[i] == _ryTriedStamp) continue;
                    var c = ryCands[i];
                    if (c.dist < bestD) { bestD = c.dist; idx = i; }
                }
                if (idx < 0) break;
                _ryTried[idx] = _ryTriedStamp;

                var pick = ryCands[idx];
                if (pick.plr == null) continue;
                if (!IsReachable(p, pick.plr.CurrentLocation, budget)) continue;

                b.TargetType = pick.color;
                // 3.0.0.97：黄名/红名/反击中的真人目标，出手前先把模式切到 All，否则 Peace 下打不出去
                if (p.AttackMode != AttackMode.All) p.AttackMode = AttackMode.All;
                return pick.plr;
            }

            int monCount = monsterCands.Count;
            _monTriedStamp++;
            if (_monTriedStamp == int.MaxValue) { Array.Clear(_monTried); _monTriedStamp = 1; }

            // 第一轮只试"抢怪"候选：保持原有"抢怪优先于普通怪"的优先级不变
            for (int pass = 0; pass < monCount; pass++)
            {
                int idx = -1, bestD = int.MaxValue;
                for (int i = 0; i < monCount; i++)
                {
                    if (_monTried.Length <= i) Array.Resize(ref _monTried, i + 32);
                    if (_monTried[i] == _monTriedStamp) continue;
                    var c = monsterCands[i];
                    if (!c.contest) continue;
                    if (c.dist < bestD) { bestD = c.dist; idx = i; }
                }
                if (idx < 0) break;
                _monTried[idx] = _monTriedStamp;

                var pick = monsterCands[idx];
                if (pick.mob == null) continue;
                if (!IsReachable(p, pick.mob.CurrentLocation, budget)) continue;

                b.TargetType = "抢怪";
                PlayerObject? owner = pick.mob.EXPOwner;
                string ownerName = owner != null && !owner.IsBot ? owner.Name : "附近玩家";
                SEnvir.Log($"[BOT] {b.Name} 抢怪 {pick.mob.Name}（玩家 {ownerName} 正在攻击）");
                return pick.mob;
            }

            // 第二轮：普通怪，同样按距离升序、命中即停
            for (int pass = 0; pass < monCount; pass++)
            {
                int idx = -1, bestD = int.MaxValue;
                for (int i = 0; i < monCount; i++)
                {
                    var c = monsterCands[i];
                    if (c.contest) continue;
                    if (_monTried.Length <= i) Array.Resize(ref _monTried, i + 32);
                    if (_monTried[i] == _monTriedStamp) continue;
                    if (c.dist < bestD) { bestD = c.dist; idx = i; }
                }
                if (idx < 0) break;
                _monTried[idx] = _monTriedStamp;

                var pick = monsterCands[idx];
                if (pick.mob == null) continue;
                if (!IsReachable(p, pick.mob.CurrentLocation, budget)) continue;

                b.TargetType = "怪";
                return pick.mob;
            }

            b.TargetType = "无";
            return null;
        }

        /// <summary>是否在反击时间窗内（顺手清理已过期的反击关系）</summary>
        private static bool IsRetaliating(BotEntry b, PlayerObject other)
        {
            var dict = b.Retaliation;
            if (dict.Count > 0)
            {
                // 3.0.0.91：去掉 Keys.ToList() 的每次分配，改用复用缓冲收集过期键
                DateTime now = SEnvir.Now;
                foreach (var kv in dict)
                {
                    if (kv.Value <= now) _retaliationExpired.Add(kv.Key);
                }
                for (int i = 0; i < _retaliationExpired.Count; i++) dict.Remove(_retaliationExpired[i]);
                _retaliationExpired.Clear();
            }
            return dict.TryGetValue(other, out var until) && until > SEnvir.Now;
        }

        private static void Wander(BotEntry b)
        {
            var p = b.Player!;
            var cfg = Config;

            // 绑定假人按活动半径作软边界（半径内自由散开，超半径由 FollowOwner 回防）；基础假人沿用漫游半径
            int softRadius = b.IsBound ? cfg.FollowRadius : cfg.WanderRadius;
            if (Functions.Distance(p.CurrentLocation, b.Home) > softRadius)
            {
                StepToward(b, b.Home);
                return;
            }

            // 每只假人各自的方向与停留窗口（2~6 秒随机），避免同步动作/整齐列队
            if (SEnvir.Now >= b.NextWanderChange)
            {
                b.WanderDir = (MirDirection)SEnvir.Random.Next(8);
                b.NextWanderChange = SEnvir.Now.AddSeconds(2 + SEnvir.Random.Next(5));
            }

            // 2.2.3：巡逻/游走也跑（RunWander 默认开）；关掉时保持步行 1 格
            int step = cfg.RunEnabled && cfg.RunWander ? 2 : 1;
            p.Move(b.WanderDir, step);
        }

        /// <summary>2.2.2 F：按跑步配置返回本次位移格数；chase=追击/赶路，false=步行场景。距离>1 的逐格墙/水/不可走校验由 PlayerObject.Move 内置完成。</summary>
        private static int RunDistance(BotEntry b, bool chase)
        {
            var cfg = Config;
            if (!cfg.RunEnabled) return 1;
            if (cfg.RunChaseOnly && !chase) return 1;
            return 2;
        }

        /// <summary>朝目标移动；优先走 BFS 寻路结果（缓存+节流），撞墙再退回左右绕行。chase=追击/赶路可跑。</summary>
        private static void StepToward(BotEntry b, Point target, bool chase = false)
        {
            var p = b.Player!;
            var cfg = Config;
            var here = p.CurrentLocation;

            List<Point>? path = null;
            bool cacheValid = b.CachedPath != null && b.CachedPath.Count > 0
                && b.PathStart == here && b.PathGoal == target && SEnvir.Now < b.PathExpire;

            if (cacheValid)
            {
                path = b.CachedPath;
            }
            else if (SEnvir.Now >= b.NextPathFind)
            {
                b.NextPathFind = SEnvir.Now.AddMilliseconds(cfg.PathThrottleMs);
                path = FindPath(p, here, target, cfg.PathBudgetNodes);
                b.CachedPath = path;
                b.PathStart = here;
                b.PathGoal = target;
                b.PathExpire = SEnvir.Now.AddSeconds(cfg.PathCacheSeconds);
            }

            int dist = RunDistance(b, chase);
            var before = here;

            if (path != null && path.Count > 0)
            {
                Point next = path[0];
                var dir = Functions.DirectionFromPoint(here, next);
                p.Move(dir, dist);

                if (p.CurrentLocation != before)
                {
                    path.RemoveAt(0);
                    if (dist == 2 && SEnvir.Now >= (b.LastRunLog ?? DateTime.MinValue).AddSeconds(3))
                    {
                        b.LastRunLog = SEnvir.Now;
                        SEnvir.Log($"[BOT] {b.Name} 奔跑追击/赶路");
                    }
                    return;
                }

                // 路径首格被挡：作废缓存，本 tick 落到绕行兜底
                b.CachedPath = null;
            }

            // 兜底：直线方向被挡，左右各试一次（安全优先，步行 1 格）
            var straight = Functions.DirectionFromPoint(here, target);
            p.Move(Functions.ShiftDirection(straight, 1), 1);
            if (p.CurrentLocation != before) return;

            p.Move(Functions.ShiftDirection(straight, -1), 1);
            if (p.CurrentLocation != before) return;

            p.Move(Functions.ShiftDirection(straight, 2), 1);
        }

        private static void TryChat(BotEntry b)
        {
            var cfg = Config;
            if (!cfg.Chat || cfg.ChatLines.Count == 0) return;
            if (SEnvir.Now < b.NextChat) return;

            b.NextChat = SEnvir.Now.AddSeconds(cfg.ChatIntervalSeconds + SEnvir.Random.Next(cfg.ChatIntervalSeconds));

            try
            {
                b.Player!.Chat(cfg.ChatLines[SEnvir.Random.Next(cfg.ChatLines.Count)]);
            }
            catch { }
        }

        // ---------------- 账号 / 角色 ----------------

        private static AccountInfo GetOrCreateAccount(string email, string charName)
        {
            var account = SEnvir.AccountInfoList.Binding.FirstOrDefault(x => x.EMailAddress == email);
            if (account != null)
            {
                // 老版本建出来的假人账号没有设备指纹，主循环统计在线设备时会把 null 当字典键直接崩服，这里补上
                if (string.IsNullOrEmpty(account.LastSum)) account.LastSum = "BOT";
                return account;
            }

            account = SEnvir.AccountInfoList.CreateNewObject();
            account.EMailAddress = email;
            account.Password = Encoding.UTF8.GetBytes("zircon-bot");
            account.RealPassword = account.Password;
            account.LastSum = "BOT";
            account.CreationDate = SEnvir.Now;
            account.CreationIP = "127.0.0.1";
            account.LastIP = "127.0.0.1";
            account.Activated = true;
            account.ActivationTime = SEnvir.Now;
            account.AllowGroup = true;
            account.AllowTrade = false;
            account.AllowGuild = false;

            SEnvir.Log($"[BOT] 已创建假人账号 {email}（角色 {charName}）");
            return account;
        }

        private static CharacterInfo? GetOrCreateCharacter(AccountInfo account, string name, MirClass cls, int level, MapInfo mapInfo, int rebirth = 0)
        {
            var character = account.Characters.FirstOrDefault(x => x.CharacterName == name && !x.Deleted);

            if (character == null)
            {
                // 2.2：旧版“路人01”这类角色迁移到新分配的名字；3.0.0.96：只迁移第一个，避免把账号下多个角色改成同名
                var other = account.Characters.FirstOrDefault(x => !x.Deleted && x.CharacterName != name);
                if (other != null)
                {
                    SEnvir.Log($"[BOT] 角色改名迁移：{other.CharacterName} -> {name}（账号 {account.EMailAddress}）");
                    other.CharacterName = name;
                    character = other;
                }

                if (character == null)
                {
                    character = SEnvir.CharacterInfoList.CreateNewObject();
                    character.CharacterName = name;
                    character.Account = account;
                    character.Class = cls;
                    character.Gender = cls == MirClass.Assassin || cls == MirClass.Wizard ? MirGender.Female : MirGender.Male;
                    character.HairType = 1;
                    character.HairColour = Color.FromArgb(255, 90, 60, 30);
                    character.ArmourColour = Color.FromArgb(255, 255, 255, 255);
                    character.CreationIP = "127.0.0.1";
                    character.CreationDate = SEnvir.Now;
                    character.CanDeathDrop = false;

                    SEnvir.Log($"[BOT] 已创建假人角色 {name}（{cls}）");
                }
            }

            // 每次上线按配置重置等级与位置（假人不做长期养成，等级走配置；装备保存在角色身上）
            character.Class = cls;

            // 地图可能有等级门槛（新手村上限、高级图下限），假人等级要落在允许区间内，否则 Spawn 直接失败
            int botLevel = level;
            if (mapInfo.MinimumLevel > botLevel) botLevel = mapInfo.MinimumLevel;
            if (mapInfo.MaximumLevel > 0 && mapInfo.MaximumLevel < botLevel) botLevel = mapInfo.MaximumLevel;
            character.Level = botLevel;

            // 3.0.0.106：绑定假人的转生次数由调用方按“跟随真人”传入；基础假人传 0，保持原样
            if (rebirth >= 0 && character.Rebirth != rebirth) character.Rebirth = rebirth;

            character.CurrentMap = mapInfo;
            character.CurrentLocation = PickSpawnPoint(mapInfo);
            character.Direction = (MirDirection)SEnvir.Random.Next(8);
            character.Deleted = false;

            // 新角色没有绑定点，StartGame() 会直接失败；这里按职业挑一个有效回城点，挑不到就随便给一个
            if (character.BindPoint == null || character.BindPoint.ValidBindPoints.Count == 0)
            {
                var zones = SEnvir.SafeZoneInfoList.Binding.Where(x => x.ValidBindPoints.Count > 0).ToList();

                if (zones.Count == 0)
                {
                    // 有些库的安全区 BindRegion 没有存坐标点（PointList 为空），这里直接用绑定地图上可走的位置补一份，
                    // 保证 SetBindPoint / TownRevive 能正常工作（只影响运行时，不落库）
                    var fallback = GetRuntimeBindZone();

                    if (fallback != null)
                    {
                        character.BindPoint = fallback;
                        return character;
                    }

                    SEnvir.Log($"[BOT] {name} 找不到任何可用回城点，假人无法上线（请检查 System.db 的安全区绑定区域）");
                    return null;
                }

                var match = zones.Where(x => IsClassZone(x, cls)).ToList();
                var pool = match.Count > 0 ? match : zones;
                character.BindPoint = pool[SEnvir.Random.Next(pool.Count)];
            }

            // 之前生成过的假人可能绑在别的地图上（自动选图改过一次），这里跟著当前选中的地图走，
            // 否则它们死了以后会被送回旧地图，一重启就散开了
            if (character.BindPoint != null && character.BindPoint.BindRegion != null &&
                character.BindPoint.BindRegion.Map != mapInfo)
            {
                var sameMap = SEnvir.SafeZoneInfoList.Binding
                    .Where(x => x.BindRegion != null && x.BindRegion.Map == mapInfo && x.ValidBindPoints.Count > 0)
                    .ToList();

                if (sameMap.Count > 0) character.BindPoint = sameMap[SEnvir.Random.Next(sameMap.Count)];
            }

            return character;
        }

        /// <summary>安全区没有存绑定坐标时的兜底：在绑定地图上随机取可走格子补进 ValidBindPoints（只在运行时有效，不落库）</summary>
        private static SafeZoneInfo? GetRuntimeBindZone()
        {
            if (_runtimeBindZoneResolved) return _runtimeBindZone;
            _runtimeBindZoneResolved = true;

            int total = 0, withBindRegion = 0, mapResolved = 0, gotPoints = 0;

            foreach (var zone in SEnvir.SafeZoneInfoList.Binding)
            {
                total++;

                if (zone.BindRegion == null)
                {
                    // 没有绑定区域就退化用安全区自己的区域，TownRevive 用的是 BindRegion
                    if (zone.Region != null) zone.BindRegion = zone.Region;
                }

                if (zone.BindRegion == null) continue;
                withBindRegion++;

                var map = SEnvir.GetMap(zone.BindRegion.Map);
                if (map == null) continue;
                mapResolved++;

                for (int i = 0; i < 100 && zone.ValidBindPoints.Count < 30; i++)
                {
                    var pt = map.GetRandomLocation();
                    if (map.GetCell(pt) == null) continue;
                    if (!zone.ValidBindPoints.Contains(pt)) zone.ValidBindPoints.Add(pt);
                }

                if (zone.ValidBindPoints.Count > 0)
                {
                    gotPoints++;
                    _runtimeBindZone = zone;
                    SEnvir.Log($"[BOT] 安全区绑定坐标为 0，运行时补了 {zone.ValidBindPoints.Count} 个回城点（{map.Info.Description}）");
                    break;
                }
            }

            if (_runtimeBindZone == null)
                SEnvir.Log($"[BOT] 回城点兜底失败：安全区 {total} 个，有绑定区域 {withBindRegion}，地图可解析 {mapResolved}，补点成功 {gotPoints}");

            return _runtimeBindZone;
        }

        private static bool IsClassZone(SafeZoneInfo zone, MirClass cls)
        {
            switch (cls)
            {
                case MirClass.Warrior: return (zone.StartClass & RequiredClass.Warrior) == RequiredClass.Warrior;
                case MirClass.Wizard: return (zone.StartClass & RequiredClass.Wizard) == RequiredClass.Wizard;
                case MirClass.Taoist: return (zone.StartClass & RequiredClass.Taoist) == RequiredClass.Taoist;
                case MirClass.Assassin: return (zone.StartClass & RequiredClass.Assassin) == RequiredClass.Assassin;
            }
            return false;
        }

        private static Point PickSpawnPoint(MapInfo mapInfo)
        {
            if (!SEnvir.Maps.TryGetValue(mapInfo, out var map)) return Point.Empty;

            for (int i = 0; i < 30; i++)
            {
                var pt = map.GetRandomLocation();
                var cell = map.GetCell(pt);
                if (cell == null) continue;
                if (cell.SafeZone != null) continue;      // 不在安全区正中间出生，往外走点
                return pt;
            }

            return map.GetRandomLocation();
        }

        private static MapInfo? ResolveMap(string name, out bool autoPicked)
        {
            autoPicked = false;

            var candidates = SEnvir.MapInfoList.Binding.Where(x => SEnvir.Maps.ContainsKey(x)).ToList();

            if (!string.IsNullOrWhiteSpace(name))
            {
                var hit = candidates.FirstOrDefault(x =>
                    string.Equals(x.Description, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(x.FileName, name, StringComparison.OrdinalIgnoreCase) ||
                    (x.Description != null && x.Description.Contains(name, StringComparison.OrdinalIgnoreCase)));

                if (hit != null) return hit;
            }

            // 自动挑：同一批假人必须落在同一张图上，否则 6 个人撒在 6 张图里，真人一个也碰不到。
            // 所以自动挑的结果缓存起来，只在启动/重建时重算一次。
            if (_autoMap != null && SEnvir.Maps.ContainsKey(_autoMap))
            {
                autoPicked = true;
                return _autoMap;
            }

            // 优先级：真人最多的图（让假人出现在有人看的地方）> 名字带比奇的图 > 任意带安全区的图
            var openMaps = candidates.Where(x => x.MaximumLevel == 0 && SEnvir.Maps[x].HasSafeZone).ToList();
            var pool = openMaps.Count > 0 ? openMaps : candidates;

            MapInfo? busiest = null;
            int busiestCount = 0;
            foreach (var info in pool)
            {
                int humans = SEnvir.Maps[info].Players.Count(x => !x.IsBot);
                if (humans > busiestCount)
                {
                    busiestCount = humans;
                    busiest = info;
                }
            }

            if (busiest != null)
            {
                autoPicked = true;
                _autoMap = busiest;
                return busiest;
            }

            var preferred = pool.FirstOrDefault(x => x.Description != null &&
                (x.Description.Contains("比奇") || x.Description.Contains("新手") || x.Description.Contains("村")));

            if (preferred != null)
            {
                autoPicked = true;
                _autoMap = preferred;
                return preferred;
            }

            foreach (var info in pool)
            {
                var map = SEnvir.Maps[info];
                if (map.HasSafeZone)
                {
                    autoPicked = true;
                    _autoMap = info;
                    return info;
                }
            }

            autoPicked = true;
            _autoMap = pool.FirstOrDefault() ?? candidates.FirstOrDefault();
            return _autoMap;
        }

        private static MirClass ParseClass(string value)
        {
            if (Enum.TryParse<MirClass>(value, true, out var cls)) return cls;
            return MirClass.Warrior;
        }

        /// <summary>
        /// 造一条“只有服务端这一头”的连接：本机回环 socket 对，服务端把这头当客户端，
        /// 另一头只读不写（把服务端发出来的包全部丢掉），这样 PlayerObject 的所有发包逻辑都不会空引用。
        /// </summary>
        private static SConnection CreateFakeConnection(out TcpClient peer)
        {
            // 3.0.0.96：listener 用 try/finally，Connect/Accept 抛异常时不再泄漏监听端口
            var listener = new TcpListener(IPAddress.Loopback, 0);
            TcpClient? peerClient = null;
            TcpClient? serverClient = null;
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;

                peerClient = new TcpClient { NoDelay = true };
                peerClient.Connect(IPAddress.Loopback, port);

                serverClient = listener.AcceptTcpClient();
                serverClient.NoDelay = true;
            }
            catch
            {
                try { peerClient?.Close(); } catch { }
                try { serverClient?.Close(); } catch { }
                throw;
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }

            peer = peerClient!;

            var conn = new SConnection(serverClient!, "127.0.0.1");
            conn.IsFakeBot = true;
            // 3.0.0.91：假人从不读自己收到的包，也从不依赖发包。直接丢弃所有出站包，
            // 省掉每帧 MemoryStream/序列化/socket 写与一个常驻 drain 线程。
            conn.DiscardOutgoing = true;
            conn.UpdateTimeOut();
            return conn;
        }

        // ---------------- 2.2 后台管理接口（装备面板 / 换装 / 下线 / 上线 / 删除） ----------------

        private static BotEntry? FindByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            lock (Sync)
            {
                return Entries.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>按名字在数据库里找假人角色（离线读库用）</summary>
        private static CharacterInfo? FindCharacterByName(string name)
        {
            return SEnvir.CharacterInfoList.Binding.FirstOrDefault(
                x => !x.Deleted && string.Equals(x.CharacterName, name, StringComparison.OrdinalIgnoreCase));
        }

        private static string StatText(Stats? stats)
        {
            if (stats == null) return "";
            var parts = new List<string>();
            AddRange(parts, "DC", stats[Stat.MinDC], stats[Stat.MaxDC]);
            AddRange(parts, "MC", stats[Stat.MinMC], stats[Stat.MaxMC]);
            AddRange(parts, "SC", stats[Stat.MinSC], stats[Stat.MaxSC]);
            AddRange(parts, "AC", stats[Stat.MinAC], stats[Stat.MaxAC]);
            AddRange(parts, "MR", stats[Stat.MinMR], stats[Stat.MaxMR]);
            if (stats[Stat.Health] > 0) parts.Add($"HP+{stats[Stat.Health]}");
            if (stats[Stat.Mana] > 0) parts.Add($"MP+{stats[Stat.Mana]}");
            return string.Join(" ", parts);
        }

        private static void AddRange(List<string> parts, string label, int min, int max)
        {
            if (min <= 0 && max <= 0) return;
            parts.Add(max > min ? $"{label}{min}~{max}" : $"{label}{max}");
        }

        private static string ReqText(ItemInfo? info)
        {
            if (info == null) return "";
            switch (info.RequiredType)
            {
                case RequiredType.Level: return $"需要等级 {info.RequiredAmount}";
                case RequiredType.MaxLevel: return $"等级 ≤ {info.RequiredAmount}";
                case RequiredType.RebirthLevel: return $"转生 ≥ {info.RequiredAmount}";
                case RequiredType.MaxRebirthLevel: return $"转生 ≤ {info.RequiredAmount}";
                default: return "";
            }
        }

        /// <summary>读取假人装备面板：在线读实时数据，离线读库。</summary>
        public static GearPanelView? GetPanel(string name)
        {
            var entry = FindByName(name);
            CharacterInfo? character = entry?.Player?.Character ?? FindCharacterByName(name);
            if (character == null) return null;

            var panel = new GearPanelView
            {
                Name = character.CharacterName,
                Email = character.Account?.EMailAddress ?? "",
                Class = entry != null ? BotsModelClassName(entry.Player!.Class) : character.Class.ToString(),
                Level = character.Level,
                Rebirth = character.Rebirth,
                Online = entry?.Player != null,
                State = entry?.State ?? "离线"
            };

            if (entry?.Player != null)
            {
                var p = entry.Player;
                panel.Power = entry.Power;
                panel.Map = p.CurrentMap?.Info.Description ?? "";
                panel.IsBound = entry.IsBound;
                panel.OwnerKey = entry.BindingKey ?? "";

                foreach (EquipmentSlot slot in GearSlots)
                {
                    var view = new GearSlotView { Slot = slot, SlotName = slot.ToString() };
                    var item = p.Equipment[(int)slot];
                    if (item != null)
                    {
                        view.Equipped = true;
                        view.ItemName = item.Info.ItemName;
                        view.StatsText = StatText(item.Info.Stats) + (item.Stats != null ? " " + StatText(item.Stats) : "");
                        view.ReqText = ReqText(item.Info);
                    }
                    panel.Slots.Add(view);
                }

                for (int i = 0; i < p.Inventory.Length; i++)
                {
                    var item = p.Inventory[i];
                    if (item == null) continue;
                    panel.Bag.Add(new GearSlotView
                    {
                        Slot = SlotsFor(item.Info.ItemType).FirstOrDefault(),
                        SlotName = item.Info.ItemName,
                        ItemName = item.Info.ItemName,
                        StatsText = StatText(item.Info.Stats),
                        ReqText = ReqText(item.Info),
                        BagIndex = i
                    });
                }

                // 同槽位可穿候选（按职业/等级/负重粗筛过的 ItemInfo）
                foreach (EquipmentSlot slot in GearSlots)
                {
                    var list = new List<GearSlotView>();
                    foreach (var info in GetGearCandidates(p.Class, slot))
                    {
                        if (!CanWearInfo(p, info, slot)) continue;
                        list.Add(new GearSlotView
                        {
                            Slot = slot,
                            SlotName = info.ItemName,
                            ItemName = info.ItemName,
                            StatsText = StatText(info.Stats),
                            ReqText = ReqText(info)
                        });
                    }
                    panel.Candidates[(int)slot] = list.Take(20).ToList();
                }
            }
            else
            {
                // 离线读库：装备槽按 Item.Slot 还原
                foreach (EquipmentSlot slot in GearSlots)
                {
                    var view = new GearSlotView { Slot = slot, SlotName = slot.ToString() };
                    var item = character.Items.FirstOrDefault(x => x.Slot == (int)slot + Globals.EquipmentOffSet);
                    if (item != null)
                    {
                        view.Equipped = true;
                        view.ItemName = item.Info.ItemName;
                        view.StatsText = StatText(item.Info.Stats);
                        view.ReqText = ReqText(item.Info);
                    }
                    panel.Slots.Add(view);
                }

                foreach (var item in character.Items.Where(x => x.Slot >= 0 && x.Slot < Globals.InventorySize))
                {
                    panel.Bag.Add(new GearSlotView
                    {
                        Slot = SlotsFor(item.Info.ItemType).FirstOrDefault(),
                        SlotName = item.Info.ItemName,
                        ItemName = item.Info.ItemName,
                        StatsText = StatText(item.Info.Stats),
                        ReqText = ReqText(item.Info),
                        BagIndex = item.Slot
                    });
                }
            }

            return panel;
        }

        private static string BotsModelClassName(MirClass cls) => cls switch
        {
            MirClass.Warrior => "战士",
            MirClass.Wizard => "法师",
            MirClass.Taoist => "道士",
            MirClass.Assassin => "刺客",
            _ => cls.ToString()
        };

        /// <summary>把背包里指定格子的装备穿到指定槽位；旧装备退回背包。在线假人立即刷新属性/战力并发包。</summary>
        public static (bool Ok, string Message) WearFromBag(string name, int slot, int bagIndex)
        {
            try { return AdminExec("后台换装", () => WearFromBagCore(name, slot, bagIndex)); }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台换装失败 {name}：{ex.Message}");
                return (false, $"换装失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) WearFromBagCore(string name, int slot, int bagIndex)
        {
            var entry = FindByName(name);
            if (entry?.Player == null) return (false, "假人当前离线，无法换装（上线后再操作）");
            var p = entry.Player;

            try
            {
                if (bagIndex < 0 || bagIndex >= p.Inventory.Length) return (false, "背包格子无效");
                var item = p.Inventory[bagIndex];
                if (item == null) return (false, "背包该格子没有装备");

                if (!p.CanWearItem(item, (EquipmentSlot)slot)) return (false, "该角色当前穿不上这件装备（职业/等级/负重不符）");

                var old = p.Equipment[slot];
                p.Inventory[bagIndex] = old;
                if (old != null)
                {
                    old.Slot = bagIndex;
                    old.Character = p.Character;
                }

                p.Equipment[slot] = item;
                item.Slot = slot + Globals.EquipmentOffSet;
                item.Character = p.Character;

                p.RefreshStats();
                p.SendShapeUpdate();
                entry.Power = ComputePower(p);

                SEnvir.Log($"[BOT] 后台换装 {name}：槽位 {(EquipmentSlot)slot} 穿上 {item.Info.ItemName}（旧 {(old?.Info.ItemName ?? "无")}），战力 {entry.Power}");
                return (true, $"已穿上 {item.Info.ItemName}，战力 {entry.Power}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台换装失败 {name}：{ex.Message}");
                return (false, $"换装失败：{ex.Message}");
            }
        }

        /// <summary>把指定槽位装备脱下退回背包。</summary>
        public static (bool Ok, string Message) TakeOff(string name, int slot)
        {
            try { return AdminExec("后台脱下", () => TakeOffCore(name, slot)); }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台脱下失败 {name}：{ex.Message}");
                return (false, $"脱下失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) TakeOffCore(string name, int slot)
        {
            var entry = FindByName(name);
            if (entry?.Player == null) return (false, "假人当前离线，无法脱下（上线后再操作）");
            var p = entry.Player;

            try
            {
                var old = p.Equipment[slot];
                if (old == null) return (false, "该槽位本来就是空的");

                int bagIdx = -1;
                for (int i = 0; i < p.Inventory.Length; i++)
                {
                    if (p.Inventory[i] == null) { bagIdx = i; break; }
                }
                if (bagIdx < 0) return (false, "背包已满，脱不下来");

                p.Inventory[bagIdx] = old;
                old.Slot = bagIdx;
                old.Character = p.Character;
                p.Equipment[slot] = null;

                p.RefreshStats();
                p.SendShapeUpdate();
                entry.Power = ComputePower(p);

                SEnvir.Log($"[BOT] 后台脱下 {name}：{(EquipmentSlot)slot} {old.Info.ItemName}，战力 {entry.Power}");
                return (true, $"已脱下 {old.Info.ItemName}，战力 {entry.Power}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台脱下失败 {name}：{ex.Message}");
                return (false, $"脱下失败：{ex.Message}");
            }
        }

        /// <summary>从同槽位候选列表里挑一件穿上（后台直接发一件装备）。</summary>
        public static (bool Ok, string Message) EquipCandidate(string name, int slot, int candidateIndex)
        {
            try { return AdminExec("后台配发", () => EquipCandidateCore(name, slot, candidateIndex)); }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台配发失败 {name}：{ex.Message}");
                return (false, $"配发失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) EquipCandidateCore(string name, int slot, int candidateIndex)
        {
            var entry = FindByName(name);
            if (entry?.Player == null) return (false, "假人当前离线，无法换装（上线后再操作）");
            var p = entry.Player;

            try
            {
                var infoList = GetGearCandidates(p.Class, (EquipmentSlot)slot);
                var filtered = infoList.Where(x => CanWearInfo(p, x, (EquipmentSlot)slot)).ToList();
                if (candidateIndex < 0 || candidateIndex >= filtered.Count) return (false, "候选装备不存在");

                var info = filtered[candidateIndex];
                var item = SEnvir.CreateDropItem(info, 0);
                if (item == null) return (false, "装备创建失败");

                if (!p.CanWearItem(item, (EquipmentSlot)slot))
                {
                    item.Delete();
                    return (false, "该角色当前穿不上这件装备");
                }

                var old = p.Equipment[slot];
                if (old != null)
                {
                    if (!MoveToBag(p, old)) old.Delete();
                }

                item.Character = p.Character;
                item.Slot = slot + Globals.EquipmentOffSet;
                p.Equipment[slot] = item;

                p.RefreshStats();
                p.SendShapeUpdate();
                entry.Power = ComputePower(p);

                SEnvir.Log($"[BOT] 后台配发 {name}：{(EquipmentSlot)slot} {info.ItemName}，战力 {entry.Power}");
                return (true, $"已配发 {info.ItemName}，战力 {entry.Power}");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 后台配发失败 {name}：{ex.Message}");
                return (false, $"配发失败：{ex.Message}");
            }
        }

        /// <summary>下线：运行时从游戏移除，数据库记录保留，可再上线。</summary>
        public static (bool Ok, string Message) GoOffline(string name)
        {
            try { return AdminExec("后台下线", () => GoOfflineCore(name)); }
            catch (Exception ex)
            {
                return (false, $"下线失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) GoOfflineCore(string name)
        {
            try
            {
                var entry = FindByName(name);
                lock (Sync)
                {
                    if (entry != null) Entries.Remove(entry);
                    if (!_names.Offline.Contains(name)) _names.Offline.Add(name);
                }
                // 3.0.0.96：Destroy/写盘移到锁外
                if (entry != null) Destroy(entry);
                SaveNames();

                SEnvir.Log($"[BOT] 后台下线 {name}（记录保留，可再上线）");
                return (true, $"已下线 {name}，角色与装备记录保留");
            }
            catch (Exception ex)
            {
                return (false, $"下线失败：{ex.Message}");
            }
        }

        /// <summary>再上线：基础假人按槽位重上；绑定假人按绑定记录恢复。</summary>
        public static (bool Ok, string Message) GoOnline(string name)
        {
            try { return AdminExec("后台上线", () => GoOnlineCore(name)); }
            catch (Exception ex)
            {
                return (false, $"上线失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) GoOnlineCore(string name)
        {
            try
            {
                lock (Sync) _names.Offline.Remove(name);
                SaveNames();

                // 已有在线记录则不重复上
                if (FindByName(name) != null) return (true, $"{name} 已在在线");

                // 找持久化记录
                string? baseSlot = _names.Base.FirstOrDefault(x => string.Equals(x.Value, name, StringComparison.OrdinalIgnoreCase)).Key;
                string? boundUid = _names.Bound.FirstOrDefault(x => string.Equals(x.Value, name, StringComparison.OrdinalIgnoreCase)).Key;

                if (boundUid != null)
                {
                    foreach (var kv in _bindings)
                    {
                        var rec = kv.Value.FirstOrDefault(r => r.Uid == boundUid);
                        if (rec == null) continue;

                        var parts = kv.Key.Split('|');
                        string ownerEmail = parts.Length > 0 ? parts[0] : "";
                        string ownerCharName = parts.Length > 1 ? parts[1] : "";
                        SpawnBound(rec, kv.Key, ownerEmail, ownerCharName, null);
                        return (true, $"已重新上线绑定假人 {name}");
                    }
                }

                if (baseSlot != null && int.TryParse(baseSlot, out int slot))
                {
                    SpawnSlot(slot);
                    return (true, $"已重新上线 {name}");
                }

                return (false, "找不到该假人的持久化记录");
            }
            catch (Exception ex)
            {
                return (false, $"上线失败：{ex.Message}");
            }
        }

        /// <summary>彻底删除：运行时对象 + 账号/角色绑定 + 名字/装备/绑定关系。只允许删 bot 开头的内部账号，绝不碰真人数据。</summary>
        public static (bool Ok, string Message) DeleteBot(string name)
        {
            try { return AdminExec("后台删除", () => DeleteBotCore(name)); }
            catch (Exception ex)
            {
                return (false, $"删除失败：{ex.Message}");
            }
        }

        private static (bool Ok, string Message) DeleteBotCore(string name)
        {
            try
            {
                var character = FindCharacterByName(name);
                if (character == null)
                {
                    // 运行时可能还在但库记录延迟，先查在线条目
                    var onlineEntry = FindByName(name);
                    if (onlineEntry?.Player?.Character != null) character = onlineEntry.Player.Character;
                }

                if (character == null) return (false, "找不到该假人角色");
                var account = character.Account;
                if (account == null) return (false, "该角色没有绑定账号，拒绝删除");

                // 安全闸：只允许删除内部假人账号（bot 开头），真人账号一律不动
                if (!account.EMailAddress.StartsWith("bot", StringComparison.OrdinalIgnoreCase))
                    return (false, $"账号 {account.EMailAddress} 不是假人内部账号，拒绝删除，避免误伤真人数据");

                var entry = FindByName(name);
                lock (Sync)
                {
                    if (entry != null) Entries.Remove(entry);
                }
                // 3.0.0.96：Destroy 移到锁外
                if (entry != null) Destroy(entry);

                // 排行榜移除
                SEnvir.QuitRanking(character);

                // 清角色身上的道具 / 技能
                foreach (var item in character.Items.ToList())
                {
                    try { item.Delete(); } catch (Exception ex) { SEnvir.Log($"[BOT] 删除假人 {name} 角色道具失败：{ex.Message}"); }
                }
                foreach (var magic in character.Magics.ToList())
                {
                    try { magic.Delete(); } catch (Exception ex) { SEnvir.Log($"[BOT] 删除假人 {name} 角色技能失败：{ex.Message}"); }
                }

                // 清账号仓库道具
                foreach (var item in account.Items.ToList())
                {
                    try { item.Delete(); } catch (Exception ex) { SEnvir.Log($"[BOT] 删除假人 {name} 仓库道具失败：{ex.Message}"); }
                }

                character.Deleted = true;

                // 清持久化名字 / 绑定 / 下线标记
                string? baseSlotKey;
                lock (Sync)
                {
                    var baseKv = _names.Base.FirstOrDefault(x => string.Equals(x.Value, name, StringComparison.OrdinalIgnoreCase));
                    baseSlotKey = baseKv.Key;
                    if (baseSlotKey != null) _names.Base.Remove(baseSlotKey);

                    var boundKv = _names.Bound.FirstOrDefault(x => string.Equals(x.Value, name, StringComparison.OrdinalIgnoreCase));
                    string? boundUid = boundKv.Key;
                    if (boundUid != null) _names.Bound.Remove(boundUid);

                    _names.Offline.Remove(name);

                    foreach (var kv in _bindings.ToList())
                    {
                        kv.Value.RemoveAll(r => r.Name == name || r.Uid == boundUid);
                        if (kv.Value.Count == 0) _bindings.Remove(kv.Key);
                    }

                    SaveNames();
                    SaveBindings();
                }

                // 基础假人删除后同步减少配置数量并落盘，避免下一轮 Rebuild/Reconcile 又补一个替换假人；
                // 绑定假人只删绑定记录，不动基础数量。
                if (baseSlotKey != null)
                {
                    Config.Count = Math.Max(0, Config.Count - 1);
                    PersistConfigFile();
                }

                // 删除账号记录（级联清理其余关联）
                try { account.Delete(); } catch (Exception ex) { SEnvir.Log($"[BOT] 账号 {account.EMailAddress} 级联删除异常：{ex.Message}"); }

                SEnvir.Log($"[BOT] 后台彻底删除假人 {name}（账号 {account.EMailAddress}）");
                return (true, $"已彻底删除假人 {name} 及其账号/角色/装备记录");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 删除假人失败 {name}：{ex.Message}");
                return (false, $"删除失败：{ex.Message}");
            }
        }

        #region 2.2.2 J/K：批量新增 / 批量下线删除 / 强制落库

        /// <summary>后台批量新增请求（J）。数量模式二选一：随机 min~max，或固定 fixed。</summary>
        public sealed class BatchAddRequest
        {
            public bool RandomCount { get; set; }
            public int FixedCount { get; set; }
            public int MinCount { get; set; }
            public int MaxCount { get; set; }
            /// <summary>Random/Warrior/Wizard/Taoist/Assassin/Mixed</summary>
            public string ClassMode { get; set; } = "Random";
            public bool LevelByHuman { get; set; }
            public int FixedLevel { get; set; }
            public int LevelCenter { get; set; }
            public int LevelRange { get; set; } = 3;
            public string MapName { get; set; } = "";
        }

        public sealed class BatchAddResult
        {
            public bool Ok { get; set; }
            public string Message { get; set; } = "";
            public int Requested { get; set; }
            public int Created { get; set; }
            public int Capacity { get; set; }
            public int Current { get; set; }
            public List<string> Names { get; set; } = new List<string>();
        }

        private sealed class BatchSpawnItem
        {
            public string Uid = "";
            public string Email = "";
            public MirClass Class;
            public int Level;
            public MapInfo? Map;
            public string Name = "";
        }

        private static readonly Queue<BatchSpawnItem> _batchQueue = new Queue<BatchSpawnItem>();
        private static int _batchSeq;
        private static DateTime _nextBatchTick = DateTime.MinValue;
        private const int BatchPerTick = 5;
        private static readonly TimeSpan BatchTickGap = TimeSpan.FromMilliseconds(200);

        // 当前批次元信息与已生成汇总（用于验收日志：指定/随机、职业分解、等级）
        private static bool _batchRandom;
        private static int _batchMin, _batchMax, _batchRequested;
        private static readonly List<BatchSpawnItem> _batchCreated = new List<BatchSpawnItem>();

        private static string ClassShort(MirClass cls) => cls switch
        {
            MirClass.Warrior => "战",
            MirClass.Wizard => "法",
            MirClass.Taoist => "道",
            MirClass.Assassin => "刺",
            _ => cls.ToString()
        };

        /// <summary>当前假人总数（在线 + 已持久化离线 + 绑定），用于容量闸。</summary>
        public static int CurrentBotTotal => ListAll().Count;

        /// <summary>J：接收批量新增请求，先做容量/重名校验，再把生成任务放入主线程作业队列（不在请求线程建角色）。</summary>
        public static BatchAddResult EnqueueBatchAdd(BatchAddRequest req)
        {
            var cfg = Config;
            int capacity = cfg.MaxBotCount;
            int current = CurrentBotTotal;

            var result = new BatchAddResult { Capacity = capacity, Current = current };

            if (current >= capacity)
            {
                result.Ok = false;
                result.Message = $"已达上限 {capacity}，请先下线/删除再新增（当前 {current}）";
                SEnvir.Log($"[BOT] 批量新增拒绝：{result.Message}");
                return result;
            }

            int count;
            _batchRandom = req.RandomCount;
            _batchMin = Math.Max(1, req.MinCount);
            _batchMax = Math.Max(_batchMin, req.MaxCount);
            if (req.RandomCount)
            {
                count = SEnvir.Random.Next(_batchMin, _batchMax + 1);
                SEnvir.Log($"[BOT] 批量新增 随机 {_batchMin}~{_batchMax} → 取 {count} 个");
            }
            else
            {
                count = req.FixedCount;
            }
            count = Math.Max(1, Math.Min(count, capacity - current));
            _batchRequested = count;
            lock (Sync) _batchCreated.Clear();

            // 等级基准：随最高在线真人 ±LevelRange；无真人取 LevelCenter（默认 35）
            int baseLevel;
            var onlineHumans = SEnvir.Players.Where(p => p != null && !p.IsBot && p.Character != null).ToList();
            if (req.LevelByHuman && onlineHumans.Count > 0)
                baseLevel = onlineHumans.Max(p => p.Level);
            else if (req.LevelByHuman)
                baseLevel = req.LevelCenter > 0 ? req.LevelCenter : 35;
            else
                baseLevel = req.FixedLevel > 0 ? req.FixedLevel : cfg.Level;

            MapInfo? mapInfo = ResolveMap(req.MapName, out _) ?? ResolveMap(cfg.MapName, out _);
            if (mapInfo == null)
            {
                result.Ok = false;
                result.Message = "找不到可用地图，未新增";
                return result;
            }

            var items = new List<BatchSpawnItem>();
            lock (Sync)
            {
                for (int i = 0; i < count; i++)
                {
                    _batchSeq++;
                    string uid = $"batch{_batchSeq:D4}";
                    string email = $"botx{_batchSeq:D3}@zircon.local";

                    var cls = PickBatchClass(req.ClassMode);
                    int level = ClampLevel(baseLevel + SEnvir.Random.Next(-req.LevelRange, req.LevelRange + 1));
                    string name = AllocateName(uid);

                    items.Add(new BatchSpawnItem { Uid = uid, Email = email, Class = cls, Level = level, Map = mapInfo, Name = name });
                    _names.Base[uid] = name;
                }

                foreach (var it in items) _batchQueue.Enqueue(it);
                SaveNames();
            }

            result.Ok = true;
            result.Requested = count;
            result.Message = $"已排队新增 {count} 个，正在生成…";
            SEnvir.Log($"[BOT] 批量新增 排队 {count} 个（当前 {current}/{capacity}，基准等级 {baseLevel}±{req.LevelRange}，地图 {mapInfo.Description}）");
            return result;
        }

        private static MirClass PickBatchClass(string mode)
        {
            switch ((mode ?? "").Trim().ToLowerInvariant())
            {
                case "warrior": case "战士": return MirClass.Warrior;
                case "wizard": case "法师": return MirClass.Wizard;
                case "taoist": case "道士": return MirClass.Taoist;
                case "assassin": case "刺客": return MirClass.Assassin;
                default:
                    var classes = new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin };
                    return classes[SEnvir.Random.Next(classes.Length)];
            }
        }

        /// <summary>主循环每 tick 调用：主线程亲和地从队列取出少量假人生成（禁止后台线程建角色）。</summary>
        private static void ProcessBatchQueue()
        {
            if (SEnvir.Now < _nextBatchTick) return;

            // 3.0.0.96：出队与后台 Enqueue 共用 Sync，避免 Queue 扩容时并发读写抛异常/丢项
            List<BatchSpawnItem> batch;
            lock (Sync)
            {
                if (_batchQueue.Count == 0) return;
                _nextBatchTick = SEnvir.Now.Add(BatchTickGap);
                batch = new List<BatchSpawnItem>(Math.Min(BatchPerTick, _batchQueue.Count));
                for (int i = 0; i < BatchPerTick && _batchQueue.Count > 0; i++)
                    batch.Add(_batchQueue.Dequeue());
            }

            int created = 0;
            int failed = 0;
            var names = new List<string>();

            foreach (var it in batch)
            {
                try
                {
                    var entry = SpawnBot(it.Uid, it.Email, it.Name, it.Class, it.Level, it.Map!, null, "", "", false);
                    if (entry != null)
                    {
                        created++; names.Add(it.Name);
                        lock (Sync) _batchCreated.Add(it);
                    }
                    else failed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    SEnvir.Log($"[BOT] 批量新增 {it.Name} 生成异常：{ex.Message}");
                    lock (Sync) _names.Base.Remove(it.Uid);
                }
            }

            if (created > 0)
            {
                SEnvir.Log($"[BOT] 批量新增 本批完成 {created} 个（失败 {failed}）：{string.Join("、", names)}");
            }

            // 整批队列排空后：创建类操作立即落库一次（K），不参与 200~500ms 防抖；整批仅一次全量落库，避免逐只 fsync。
            bool drained;
            lock (Sync) drained = _batchQueue.Count == 0;
            if (drained)
            {
                // 验收汇总日志：指定数量带职业分解与等级；随机数量记录取值。
                lock (Sync)
                {
                    var made = _batchCreated.ToList();
                    if (!_batchRandom && made.Count > 0)
                    {
                        int w = made.Count(x => x.Class == MirClass.Warrior);
                        int wiz = made.Count(x => x.Class == MirClass.Wizard);
                        int tao = made.Count(x => x.Class == MirClass.Taoist);
                        int ass = made.Count(x => x.Class == MirClass.Assassin);
                        int lv = made[0].Level;
                        SEnvir.Log($"[BOT] 批量新增 指定 {_batchRequested} 个 → 实际 {made.Count} 个（战{w}法{wiz}道{tao}刺{ass}，lv{lv}）");
                    }
                    else if (_batchRandom)
                    {
                        SEnvir.Log($"[BOT] 批量新增 随机 {_batchMin}~{_batchMax} → 取 {made.Count} 个");
                    }
                }

                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    SEnvir.ForceFlushSave();
                    sw.Stop();
                    SEnvir.Log($"[SAVE] 批量新增落库完成 {created} 个，耗时 {sw.ElapsedMilliseconds}ms");
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[SAVE] 批量新增落库异常：{ex.Message}");
                }
            }
        }

        /// <summary>S：主循环每 tick 处理一条待放基础假人；未到计划时间继续等，单条失败跳过不阻塞队列。</summary>
        private static void ProcessStartupQueue()
        {
            StartupSpawnItem it;
            lock (Sync)
            {
                if (_startupQueue.Count == 0) return;
                it = _startupQueue.Peek();
                if (SEnvir.Now < it.Due) return;
                it = _startupQueue.Dequeue();
            }
            try
            {
                if (it.Map == null)
                {
                    _startupSpawned++;
                    SEnvir.Log($"[BOT] 基础假人 {it.PlanIndex}/{_startupPlanTotal} {it.Name} 失败：找不到可用地图");
                    return;
                }

                var entry = SpawnBot(it.Uid, it.Email, it.Name, it.Class, it.Level, it.Map, null, "", "", false);
                _startupSpawned++;
                if (entry != null)
                {
                    int secs = (int)(SEnvir.Now - _startupBaseTime).TotalSeconds;
                    SEnvir.Log($"[BOT] 基础假人 {it.PlanIndex}/{_startupPlanTotal} {it.Name} 已上线（启动后 {secs}s）");
                }
                else
                {
                    SEnvir.Log($"[BOT] 基础假人 {it.PlanIndex}/{_startupPlanTotal} {it.Name} 失败：生成返回空");
                }
            }
            catch (Exception ex)
            {
                _startupSpawned++;
                SEnvir.Log($"[BOT] 基础假人 {it.PlanIndex}/{_startupPlanTotal} {it.Name} 失败：{ex.Message}");
            }
        }

        /// <summary>J：批量下线，逐个走既有安全下线路径，返回每条结果。</summary>
        public static List<(string Name, bool Ok, string Message)> BatchOffline(IEnumerable<string> names)
        {
            var results = new List<(string, bool, string)>();
            foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                var r = GoOffline(n.Trim());
                results.Add((n.Trim(), r.Ok, r.Message));
            }
            return results;
        }

        /// <summary>J：批量彻底删除，逐个走既有“只允许 bot 账号”安全闸，绝不碰真人。</summary>
        public static List<(string Name, bool Ok, string Message)> BatchDelete(IEnumerable<string> names)
        {
            var results = new List<(string, bool, string)>();
            foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                var r = DeleteBot(n.Trim());
                results.Add((n.Trim(), r.Ok, r.Message));
            }
            return results;
        }

        /// <summary>K：后台“立即保存全部假人数据”——所有在线假人数据随全量会话落库 + 队列排空；异步语义由 SaveQueue 后台线程承载，不阻塞主循环。</summary>
        public static (bool Ok, string Message) ForceSaveAll()
        {
            try
            {
                var online = Entries.Where(x => x.Player != null).ToList();
                var (count, ms) = SEnvir.ForceFlushSave();
                foreach (var e in online)
                    SEnvir.Log($"[SAVE] 假人 {e.Name} 强制落库 {ms}ms");
                SEnvir.Log($"[SAVE] 队列 flush 完成 {count} 项");
                return (true, $"已保存全部数据（队列 {count} 项，{ms}ms，在线 {online.Count}）");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[SAVE] 强制保存全部异常：{ex.Message}");
                return (false, $"保存失败：{ex.Message}");
            }
        }

        #endregion

        #region 仅测试用：模拟真人上线 / 下线（ZIRCON_BOTTEST=1 才可用）

        /// <summary>测试开关关闭时拒绝一切模拟真人操作。</summary>
        public static bool TestModeAvailable => IsTestMode;

        /// <summary>模拟一个真人上线，走完整的 OnHumanEnter 匹配流程。</summary>
        public static (bool Ok, string Message) TestEnterHuman(int level, string mapName, int rebirth = 0)
        {
            if (!IsTestMode) return (false, "测试开关未开启（需环境变量 ZIRCON_BOTTEST=1），生产环境禁止模拟真人");
            try
            {
                var cfg = Config;
                var mapInfo = ResolveMap(mapName, out _);
                if (mapInfo == null) return (false, "找不到可用地图");

                string email = "testhuman@zircon.local";
                var account = SEnvir.AccountInfoList.Binding.FirstOrDefault(x => x.EMailAddress == email);
                if (account == null)
                {
                    account = SEnvir.AccountInfoList.CreateNewObject();
                    account.EMailAddress = email;
                    account.Password = Encoding.UTF8.GetBytes("zircon-test");
                    account.RealPassword = account.Password;
                    account.LastSum = "TEST";
                    account.CreationDate = SEnvir.Now;
                    account.Activated = true;
                    account.Identify = AccountIdentity.Normal;
                }

                var character = account.Characters.FirstOrDefault(x => !x.Deleted && x.CharacterName == "测试真人");
                if (character == null)
                {
                    character = SEnvir.CharacterInfoList.CreateNewObject();
                    character.CharacterName = "测试真人";
                    character.Account = account;
                    character.Class = MirClass.Warrior;
                    character.Gender = MirGender.Male;
                    character.HairType = 1;
                    character.CreationIP = "127.0.0.1";
                    character.CreationDate = SEnvir.Now;
                }

                character.Level = ClampLevel(level);
                character.Rebirth = Math.Max(0, rebirth);
                character.CurrentMap = mapInfo;
                character.CurrentLocation = PickSpawnPoint(mapInfo);
                character.Deleted = false;
                if (character.BindPoint == null || character.BindPoint.ValidBindPoints.Count == 0)
                {
                    var zones = SEnvir.SafeZoneInfoList.Binding.Where(x => x.ValidBindPoints.Count > 0).ToList();
                    if (zones.Count > 0) character.BindPoint = zones[SEnvir.Random.Next(zones.Count)];
                }

                var connection = CreateFakeConnection(out var peer);
                connection.Account = account;
                connection.Stage = GameStage.Game;
                SEnvir.Connections.Add(connection);

                var player = new PlayerObject(character, connection) { IsBot = false };
                player.StartGame();
                if (player.Character == null || player.CurrentMap == null)
                    return (false, "测试真人上线失败（出生点不可用）");

                lock (Sync) _testHumans.Add(player);
                OnHumanEnter(player);

                return (true, $"测试真人已上线：{player.Name} lv{player.Level} 转{player.Character.Rebirth}（{player.CurrentMap.Info.Description}）");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 测试真人上线失败：{ex.Message}");
                return (false, $"上线失败：{ex.Message}");
            }
        }

        /// <summary>模拟当前测试真人下线，走 OnHumanLeave 带走绑定假人。</summary>
        public static (bool Ok, string Message) TestLeaveHuman()
        {
            if (!IsTestMode) return (false, "测试开关未开启（需环境变量 ZIRCON_BOTTEST=1）");
            try
            {
                PlayerObject? player;
                lock (Sync)
                {
                    player = _testHumans.FirstOrDefault();
                    if (player != null) _testHumans.Remove(player);
                }

                if (player == null) return (false, "当前没有测试真人在线");

                OnHumanLeave(player);
                try { player.StopGame(); } catch { }
                try { player.Connection?.Disconnect(); } catch { }

                return (true, "测试真人已下线，绑定假人已带走");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 测试真人下线失败：{ex.Message}");
                return (false, $"下线失败：{ex.Message}");
            }
        }

        /// <summary>仅测试用：把指定假人直接拉到满级，供下一个 AI 节拍触发自动转生（生产开关关闭后不可用）。</summary>
        public static (bool Ok, string Message) TestForceMaxLevel(string name)
        {
            if (!IsTestMode) return (false, "测试开关未开启（需环境变量 ZIRCON_BOTTEST=1）");
            try
            {
                var entry = FindByName(name);
                if (entry?.Player == null) return (false, "假人当前离线，无法测试满级转生");
                int max = global::Server.Envir.Config.MaxLevel <= 0 ? 200 : global::Server.Envir.Config.MaxLevel;
                entry.Player.Level = max;
                SEnvir.Log($"[BOT] 测试触发：{name} 已拉到满级 {max}，等待自动转生判定");
                return (true, $"已将 {name} 拉到满级 {max}，下一节拍判定转生");
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 测试拉满级失败 {name}：{ex.Message}");
                return (false, $"失败：{ex.Message}");
            }
        }

        // ---------------- 2.2.1 补测专用（ZIRCON_BOTTEST=1 才可用，生产关闭） ----------------

        /// <summary>扫描某位置周围 radius 格内的地面掉落物（ObjectType.Item），供假人不掉落取证。</summary>
        private static List<object> ScanGroundItems(Map? map, Point loc, int radius)
        {
            var list = new List<object>();
            if (map == null) return list;
            foreach (var cell in map.GetCells(loc, 0, radius))
            {
                if (cell?.Objects == null) continue;
                foreach (var ob in cell.Objects)
                {
                    if (ob.Race != ObjectType.Item) continue;
                    var io = ob as ItemObject;
                    list.Add(new
                    {
                        name = io?.Item?.Info?.ItemName ?? ob.Name,
                        x = ob.CurrentLocation.X,
                        y = ob.CurrentLocation.Y
                    });
                }
            }
            return list;
        }

        /// <summary>补测 A：把指定在线假人经真实 ChangeHP 扣血致死路径击杀一次，返回前后地面物品/装备件数取证。</summary>
        public static object TestKillBot(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            try
            {
                var entry = FindByName(name);
                if (entry?.Player == null) return new { ok = false, message = "假人当前离线，无法测试" };
                var p = entry.Player;
                if (p.Dead) return new { ok = false, message = "假人已死亡，等待复活后再杀" };
                var map = p.CurrentMap;
                var loc = p.CurrentLocation;
                int eqBefore = CountEquipment(p);
                int hpBefore = p.CurrentHP;
                var groundBefore = ScanGroundItems(map, loc, 3);

                p.ChangeHP(-Math.Max(1, p.CurrentHP));   // 走真实扣血→Die() 链路，不直接调 Die()

                var groundAfter = ScanGroundItems(map, loc, 3);
                int eqAfter = CountEquipment(p);
                return new
                {
                    ok = true,
                    name = p.Name,
                    loc = $"{loc.X},{loc.Y}",
                    hpBefore,
                    eqBefore,
                    eqAfter,
                    groundBefore = groundBefore.Count,
                    groundAfter = groundAfter.Count,
                    groundItems = groundAfter,
                    deathCount = entry.DeathCount,
                    dead = p.Dead
                };
            }
            catch (Exception ex)
            {
                SEnvir.Log($"[BOT] 补测击杀假人失败 {name}：{ex.Message}");
                return new { ok = false, message = $"失败：{ex.Message}" };
            }
        }

        /// <summary>补测 A：扫描指定假人/测试真人周围地面物品。</summary>
        public static object TestScanGround(string name, int radius = 3)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            PlayerObject? target = null;
            lock (Sync)
            {
                var e = FindByName(name);
                target = e?.Player;
                if (target == null) target = _testHumans.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            }
            if (target == null) return new { ok = false, message = "找不到目标" };
            var items = ScanGroundItems(target.CurrentMap, target.CurrentLocation, radius);
            return new { ok = true, name = target.Name, loc = $"{target.CurrentLocation.X},{target.CurrentLocation.Y}", radius, count = items.Count, items };
        }

        /// <summary>补测 B：把测试真人 PK 点设到指定值（服务端真实 Stats[Stat.PKPoint]），返回颜色判定。</summary>
        public static object TestSetHumanPk(int point)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            PlayerObject? h;
            lock (Sync) h = _testHumans.FirstOrDefault();
            if (h == null) return new { ok = false, message = "当前没有测试真人在线" };
            h.Stats[Stat.Brown] = 0;
            // PK 点在服务端走 PKPoint 增益（同 IncreasePKPoints），直接写 base Stats 不落盘
            Stats pkTmp = new Stats();
            pkTmp.Values.Add(Stat.PKPoint, Math.Max(0, point));
            h.BuffAdd(BuffType.PKPoint, TimeSpan.MaxValue, pkTmp, false, false, global::Server.Envir.Config.PKPointTickRate);
            string color = IsRedName(h) ? "红名" : IsYellowName(h) ? "黄名" : "白名";
            return new
            {
                ok = true,
                name = h.Name,
                level = h.Level,
                pk = h.Stats[Stat.PKPoint],
                color,
                loc = $"{h.CurrentLocation.X},{h.CurrentLocation.Y}",
                inSafe = h.InSafeZone,
                map = h.CurrentMap?.Info.Description
            };
        }

        /// <summary>补测 B：读取测试真人当前状态（等级/PK/颜色/位置）。</summary>
        public static object TestHumanInfo()
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            PlayerObject? h;
            lock (Sync) h = _testHumans.FirstOrDefault();
            if (h == null) return new { ok = false, message = "当前没有测试真人在线" };
            string color = IsRedName(h) ? "红名" : IsYellowName(h) ? "黄名" : "白名";
            return new { ok = true, name = h.Name, level = h.Level, pk = h.Stats[Stat.PKPoint], color, loc = $"{h.CurrentLocation.X},{h.CurrentLocation.Y}", inSafe = h.InSafeZone };
        }

        /// <summary>补测 B：把测试真人登记为某假人的先攻击者，验证反击时间窗内还手（仅测试模式）。</summary>
        public static object TestRecordRetaliation(string botName)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            var entry = FindByName(botName);
            PlayerObject? h;
            lock (Sync) h = _testHumans.FirstOrDefault();
            if (entry?.Player == null || h == null) return new { ok = false, message = "假人或测试真人不在线" };
            NotifyAttacked(entry.Player, h);
            return new { ok = true, bot = entry.Name, attacker = h.Name, windowSeconds = Config.RetaliationWindowSeconds };
        }

        /// <summary>E17 抽样：按等级/档位/覆盖成功率做 N 次掷骰，返回理论概率与实际成功次数（只读，不改角色）。</summary>
        public static object TestForgeRolls(int rolls, int level, string quality, int overrideRate)
        {
            rolls = Math.Max(1, Math.Min(1000, rolls));
            var q = ParseRefineQuality(quality);
            var baseChance = CalcRefineChance(level, q);
            int chance = overrideRate > 0 ? Math.Min(100, overrideRate) : baseChance.Chance;
            var rnd = new System.Random();
            int success = 0;
            for (int i = 0; i < rolls; i++)
            {
                if (rnd.Next(1, 101) <= chance) success++;
            }
            return new { ok = true, rolls, level, quality = q.ToString(), chance, maxChance = baseChance.MaxChance, success, successRate = Math.Round(100.0 * success / rolls, 1) };
        }

        /// <summary>补测 B：把测试真人传送到指定坐标（仅测试模式），返回位置与安全区状态。</summary>
        public static object TestMoveHuman(int x, int y)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            PlayerObject? h;
            lock (Sync) h = _testHumans.FirstOrDefault();
            if (h == null) return new { ok = false, message = "当前没有测试真人在线" };
            var cell = h.CurrentMap?.GetCell(new Point(x, y));
            if (cell == null) return new { ok = false, message = "目标坐标不可走" };
            h.Teleport(h.CurrentMap, new Point(x, y), false, true);
            return new { ok = true, name = h.Name, loc = $"{h.CurrentLocation.X},{h.CurrentLocation.Y}", inSafe = h.InSafeZone, safeZone = h.CurrentCell?.SafeZone?.Index ?? -1 };
        }

        /// <summary>补测 B：列出全部在线假人与测试真人的位置/安全区/颜色（只读诊断）。</summary>
        public static object TestLocate()
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启" };
            var list = new List<object>();
            lock (Sync)
            {
                foreach (var e in Entries)
                {
                    var p = e.Player;
                    if (p == null) continue;
                    list.Add(new
                    {
                        name = e.Name,
                        cls = p.Class.ToString(),
                        level = p.Level,
                        online = true,
                        loc = $"{p.CurrentLocation.X},{p.CurrentLocation.Y}",
                        inSafe = p.InSafeZone,
                        state = e.State,
                        targetType = e.TargetType,
                        equipmentCount = CountEquipment(p),
                        deathCount = e.DeathCount
                    });
                }
                foreach (var h in _testHumans)
                {
                    string color = IsRedName(h) ? "红名" : IsYellowName(h) ? "黄名" : "白名";
                    list.Add(new
                    {
                        name = h.Name,
                        cls = h.Class.ToString(),
                        level = h.Level,
                        online = true,
                        loc = $"{h.CurrentLocation.X},{h.CurrentLocation.Y}",
                        inSafe = h.InSafeZone,
                        state = "测试真人",
                        targetType = color,
                        pk = h.Stats[Stat.PKPoint]
                    });
                }
            }
            return new { ok = true, list };
        }

        // ---------------- 2.2.2 取证补测专用（ZIRCON_BOTTEST=1，生产关闭） ----------------

        /// <summary>诊断：职业/等级/MP/药水/技能/buff 清单（只读，不落库）。</summary>
        public static object TestBotDiagnose(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };

            var skills = p.Magics.Select(kv => new
            {
                magic = kv.Key.ToString(),
                name = kv.Value?.Info?.Name,
                level = kv.Value?.Level ?? 0,
                cost = kv.Value?.Cost ?? 0,
                needLevel1 = kv.Value?.Info?.NeedLevel1 ?? 0
            }).OrderBy(x => x.name).ToList();

            var inv = new List<object>();
            for (int i = 0; i < p.Inventory.Length; i++)
            {
                var it = p.Inventory[i];
                if (it?.Info == null) continue;
                inv.Add(new
                {
                    slot = i,
                    type = it.Info.ItemType.ToString(),
                    shape = it.Info.Shape,
                    name = it.Info.ItemName,
                    count = it.Count,
                    hp = it.Info.Stats[Stat.Health],
                    mp = it.Info.Stats[Stat.Mana]
                });
            }

            var buffs = p.Buffs.Select(b => new { type = b.Type.ToString(), remaining = (int)b.RemainingTime.TotalSeconds }).ToList();

            return new
            {
                ok = true,
                name = p.Name,
                cls = p.Class.ToString(),
                level = p.Level,
                hp = p.CurrentHP,
                maxHp = p.Stats[Stat.Health],
                mp = p.CurrentMP,
                maxMp = p.Stats[Stat.Mana],
                drinks = entry.PotionDrinks,
                gapNote = entry.BuffGapNote,
                skills,
                inv,
                buffs
            };
        }

        /// <summary>测试模式：给指定在线假人背包补发药水（红/蓝），复用上线补给的药水解析规则。</summary>
        public static object TestGrantPotion(string name, bool wantMana, int count)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };
            count = Math.Clamp(count, 1, 200);

            ItemInfo? info;
            if (wantMana)
                info = SEnvir.ItemInfoList.Binding
                    .Where(x => x != null && x.ItemType == ItemType.Consumable && x.Shape == 0 && x.Stats[Stat.Mana] > 0)
                    .OrderByDescending(x => x.Stats[Stat.Mana]).FirstOrDefault();
            else
                info = SEnvir.ItemInfoList.Binding
                    .Where(x => x != null && x.ItemType == ItemType.Consumable && x.Shape == 0 && x.Stats[Stat.Health] > 0)
                    .OrderByDescending(x => x.Stats[Stat.Health]).FirstOrDefault();

            if (info == null) return new { ok = false, message = "库里没有对应药水" };
            GrantBagPotion(p, info, count);
            return new { ok = true, name = p.Name, potion = info.ItemName, count, wantMana, mp = p.CurrentMP, maxMp = p.Stats[Stat.Mana] };
        }

        /// <summary>测试模式：按职业+等级补齐缺失技能并回填运行时字典（处理存档角色漏学技能）。</summary>
        public static object TestEnsureSkills(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };
            int before = p.Magics.Count;
            EnsureSkills(p.Character, p.Class, p.Level);
            EnsurePlayerSkills(p);
            return new { ok = true, name = p.Name, skillsBefore = before, skillsAfter = p.Magics.Count };
        }

        /// <summary>测试模式：读取某假人死战状态机字段（只读）。</summary>
        public static object TestBotState(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };

            static int AgeSec(DateTime? t) => t == null ? -1 : (int)(SEnvir.Now - t.Value).TotalSeconds;

            return new
            {
                ok = true,
                name = p.Name,
                combatMode = entry.CombatMode,
                vengeanceTarget = entry.VengeanceTarget?.Name,
                vengeanceAgeSec = AgeSec(entry.VengeanceSince),
                safeWaitAgeSec = AgeSec(entry.SafeWaitSince),
                cooldownRemainingSec = entry.CooldownUntil == null ? -1 : Math.Max(0, (int)(entry.CooldownUntil.Value - SEnvir.Now).TotalSeconds),
                pendingCount = entry.PendingTargets.Count,
                state = entry.State,
                targetType = entry.TargetType,
                currentTarget = entry.LastTarget?.Name,
                inSafe = p.InSafeZone,
                loc = $"{p.CurrentLocation.X},{p.CurrentLocation.Y}",
                map = p.CurrentMap?.Info.Description
            };
        }

        /// <summary>测试模式：给假人账户挂马并走真实 Mount()（广播 S.ObjectMount）；1=Brown 2=White 3=Red 4=Black。</summary>
        public static object TestMountBot(string name, int horse)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };
            if (horse < 1 || horse > 4) return new { ok = false, message = "horse 1=Brown 2=White 3=Red 4=Black" };

            p.Character.Account.Horse = (HorseType)horse;
            bool canHorse = p.CurrentMap?.Info.CanHorse ?? false;
            if (!canHorse) p.CurrentMap.Info.CanHorse = true; // 测试模式临时放开地图骑马限制，不落盘
            p.Mount();

            return new
            {
                ok = true,
                name = p.Name,
                horse = p.Horse.ToString(),
                horseValue = (byte)p.Horse,
                accountHorse = p.Character.Account.Horse.ToString(),
                mapCanHorseOriginal = canHorse,
                packet = "S.ObjectMount"
            };
        }

        /// <summary>测试模式：下马（广播 S.ObjectMount，Horse=None）。</summary>
        public static object TestUnmountBot(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };
            p.RemoveMount();
            return new { ok = true, name = p.Name, horse = p.Horse.ToString(), horseValue = (byte)p.Horse, packet = "S.ObjectMount" };
        }

        /// <summary>测试模式：直接对背包槽位走真实 ItemUse，返回使用前后 Horse/HP/MP。</summary>
        public static object TestUseInventorySlot(string name, int slot)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null) return new { ok = false, message = "假人当前离线" };
            if (slot < 0 || slot >= p.Inventory.Length) return new { ok = false, message = "槽位越界" };
            var it = p.Inventory[slot];
            if (it?.Info == null) return new { ok = false, message = "槽位空" };

            var horseBefore = p.Horse.ToString();
            int hpBefore = p.CurrentHP, mpBefore = p.CurrentMP;
            p.ItemUse(new CellLinkInfo { GridType = GridType.Inventory, Slot = slot, Count = 1 });
            return new
            {
                ok = true,
                name = p.Name,
                item = it.Info.ItemName,
                type = it.Info.ItemType.ToString(),
                shape = it.Info.Shape,
                horseBefore,
                horseAfter = p.Horse.ToString(),
                hpBefore,
                hpAfter = p.CurrentHP,
                mpBefore,
                mpAfter = p.CurrentMP,
                loc = $"{p.CurrentLocation.X},{p.CurrentLocation.Y}",
                map = p.CurrentMap?.Info.Description
            };
        }

        /// <summary>测试模式：复现出场包 GuildName 取值与编码长度，证明无行会为空串（与真人无行会一致）。</summary>
        public static object TestPacketGuild(string name)
        {
            if (!IsTestMode) return new { ok = false, message = "测试开关未开启（需 ZIRCON_BOTTEST=1）" };
            var entry = FindByName(name);
            var p = entry?.Player;
            if (p == null)
            {
                lock (Sync) p = _testHumans.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            }
            if (p == null) return new { ok = false, message = "目标当前离线" };

            // 与 PlayerObject.GetInfoPacket 同一表达式
            string guild = p.Character.Account.GuildMember != null
                ? p.Character.Account.GuildMember.Guild.GuildName : string.Empty;

            // 走真实出场包构造（需要另一个在线对象作观察者；测试真人在线时用真人）
            PlayerObject? other;
            lock (Sync) other = _testHumans.FirstOrDefault(x => x != p);
            Library.Network.ServerPackets.ObjectPlayer? op = null;
            if (other != null) op = p.GetInfoPacket(other) as Library.Network.ServerPackets.ObjectPlayer;
            if (op == null) op = new Library.Network.ServerPackets.ObjectPlayer { Name = p.Name, GuildName = guild };

            byte[] bytes = op.GetPacketBytes();
            return new
            {
                ok = true,
                name = p.Name,
                guildName = op.GuildName,
                guildNameLength = op.GuildName.Length,
                packetBytes = bytes.Length,
                empty = op.GuildName.Length == 0,
                note = "长度前缀字符串：空串编码为长度前缀 0，无字符字节"
            };
        }

        #endregion
    }
}

