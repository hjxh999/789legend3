using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Models;
using Library;
using Library.Network.ClientPackets;
using Library.SystemModels;
using SlimDX;
using SlimDX.Direct3D9;
using C = Library.Network.ClientPackets;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class MapControl : DXControl
    {
        #region Properties
        private DateTime PathFinderTime;
        // 增加自动技能间隔检测
        private DateTime _nextAutoSkillTime = DateTime.MinValue;

        public static UserObject User => GameScene.Game.User;
        public PathFinder PathFinder { get; set; } = null;
        public List<Node> CurrentPath { get; set; } = null;
        public bool AutoPath
        {
            get
            {
                return _autoPath;
            }
            set
            {
                if (_autoPath == value)
                    return;
                _autoPath = value;
                if (!_autoPath)
                    CurrentPath = null;
                if (GameScene.Game == null || Config.开始挂机)
                    return;
                GameScene.Game.ReceiveChat(value ? "[寻路:开 (停止:鼠标左键或右键)]" : "[寻路:关]", MessageType.System);
            }
        }
        private bool _autoPath;

        public bool IsLongDistanceMode { get; set; } = false;
        
        // ！ 改进4：模式状态机
        private enum ShortDistanceMode
        {
            Mode1_ShortDistance,  // 模式1：短距离移动（寻找怪物）
            Mode2_Pathfind,       // 模式2：寻路模式（卡住时的寻路方案）
            Mode3_RandomJump      // 模式3：随机跳跃（模式2失败时的恢复）
        }
        
        private ShortDistanceMode _currentShortDistanceMode = ShortDistanceMode.Mode1_ShortDistance;
        
        // ！ 追踪上一次的挂机状态，只在状态改变时清除路径
        private bool _lastAutoAndroidState = false;
        
        // ！ 新增：用于跟踪是否应该清除AutoPath的标志
        // 用来解决pathfinding中检测到怪物需要立即停止的问题
        private bool _shouldClearAutoPath = false;
        
        // ！ 新增：后台常驻位置追踪和状态判断机制
        private enum CharacterStuckState
        {
            Standing = 0,  // 静止不动
            Moving = 1,    // 正常移动
            Stuck = 2      // 卡住（在小范围内反复）
        }
        
        private Point[] _positionHistory = new Point[3];  // 记录最近3个位置
        private DateTime _lastPositionRecordTime = DateTime.MinValue;
        private CharacterStuckState _currentCharacterState = CharacterStuckState.Moving;
        private const double POSITION_RECORD_INTERVAL = 1.0; // 每1秒记录一次位置
        
        private DateTime _lastAutoStateChangeTime = DateTime.MinValue;
        private const double STATE_CHANGE_DELAY = 1.0; // 1秒延迟

        // ！ 修复：AutoWalkPath 长距离模式 FindMonsterDenseArea 节流时间戳，避免每帧 O(N)+字典分配
        private DateTime _lastDenseAreaCheckTime = DateTime.MinValue;

        // ！ 修复（3.0.0.61）：怪物密集区目标"粘住"用。
        // 原版每 2 秒重算一次密集区，两只怪在相邻两个 5x5 格子里来回走时，
        // 目标点会在两处之间反复跳 → 角色走两步又掉头，表现为"原地来回徘徊"。
        private Point _huntDenseTarget = Point.Empty;
        private DateTime _huntDenseTargetTime = DateTime.MinValue;
        private const double HUNT_DENSE_HOLD_SECONDS = 6.0;   // 目标至少粘住 6 秒
        private const int HUNT_DENSE_SWITCH_RANGE = 8;        // 新密集区离旧目标超过 8 格才考虑换

        // ===== ！ ③ 挂机健壮性：卡位/卡死兜底、无怪换区、长挂自愈 =====
        private Point _lastMoveLocation = Point.Empty;              // 上一次真实坐标（用于"坐标长时间不变"判定）
        private DateTime _lastMoveTime = DateTime.MinValue;         // 上一次真实移动的时间
        private DateTime _targetInvalidSince = DateTime.MinValue;   // 目标"打不到"的起始时间
        private DateTime _noMonsterSince = DateTime.MinValue;       // 连续找不到怪的起始时间
        private DateTime _lastSelfHealTime = DateTime.MinValue;     // 上一次结构自愈时间
        private DateTime _hangStartTime = DateTime.MinValue;        // 本次挂机开始时间
        private int _stuckCount;                                    // 连续脱困次数（成功移动后清零）
        private int _escapeCount;                                   // 本次挂机脱困总次数
        private int _selfHealCount;                                 // 本次挂机自愈总次数
        private int _abandonCount;                                  // 本次挂机放弃无效目标次数
        private int _approachFailCount;                             // 连续"够不到目标且寻路失败"次数
        private int _pathBlockedTicks;                              // 寻路下一步被怪/人连续挡住的帧数（3.0.0.106-C04）
        private DateTime _forceLeaveUntil;                          // 3.0.0.106-C08b：强制离开期间不允许被近身怪打断

        // ===== ！ 修复（3.0.0.62）：徘徊检测 —— "坐标在动"不等于"在接近" =====
        // 旧判定只看坐标 6 秒没变。可当目标隔墙/够不到时，角色会在墙根一两格来回蹭，
        // 坐标一直在变被判成 Moving，于是一直追同一个够不到的目标或密集区，
        // 画面就是用户说的"原地反复徘徊"，且脱困计数始终是 0。
        private uint _paceWatchId;                                  // 正在监控的目标 ObjectID
        private int _paceBestDist = int.MaxValue;                   // 对这个目标已达成的最小距离
        private DateTime _paceBestTime = DateTime.MinValue;         // 达成最小距离的时间
        private int _paceCount;                                     // 本次挂机徘徊判定次数
        private int _paceExtension;                                 // 3.0.0.106-C08：因"正在绕路"而放宽徘徊判定的次数（每次目标最多 2 次）
        private int _denseFailCount;                                // 3.0.0.106-C08：密集区 A* 连续不可达次数（3 次改盲走）
        private readonly Dictionary<uint, DateTime> _paceBlacklist = new Dictionary<uint, DateTime>(); // 够不到的目标暂时拉黑
        private DateTime _paceBlacklistCleanTime = DateTime.MinValue;
        private int _denseBestDist = int.MaxValue;                  // 对当前密集区已达成的最小距离
        private DateTime _denseBestTime = DateTime.MinValue;

        // ===== 3.0.0.106-C05：长距离隔断地图的"假路" =====
        // 用户现场：上下层/断崖隔断，对面一群怪。客户端地图上这几格是"能走"，服务端却不让过，
        // 于是 A* 认为可达、角色沿路径走过去、被服务端原地弹回，来回抖；换一只对面的怪又从零开始。
        // 三层处理：① 绕太远的路直接判"不划算"；② 学到"这格服务端不放行"并永久绕开；③ 自身卡住强制走开。
        private bool[,] _serverBlocked;                              // 服务端拒绝过的格（本次进图内有效）
        private int _serverBlockedW, _serverBlockedH;
        private Point _moveProbeFrom = Point.Empty;                  // 最近一次移动请求的起点
        private Point _moveProbeTo = Point.Empty;                    // 最近一次移动请求的落点
        private DateTime _moveProbeTime = DateTime.MinValue;
        private readonly Dictionary<long, int> _moveFailCount = new Dictionary<long, int>(); // 落点 -> 被拒次数
        private int _lastMapIndex = -1;                              // 切图检测
        private int _selfStuckStreak;                                // 连续"6 秒没挪出 3x3"的次数
        private DateTime _selfStuckSince = DateTime.MinValue;
        private Point _selfStuckAnchor = Point.Empty;
        private int _areaFailCount;                                  // 3.0.0.106-C06：连续"这片打不到"的次数（跨目标累计）

        // ===== 3.0.0.106-C09：攻击超时永久拉黑（用户兜底口径：几秒打不到就永远不碰这只） =====
        // 前面几版都在修"为什么走不过去"，但怪堆里经常连路都没有、角色原地不动，
        // 徘徊判定又因为"正在绕路"被放宽 —— 结果就是耗着。这里加一条最硬的兜底：
        // 锁定某只怪起算 6 秒，还没进到 1 格（没打成），直接永久拉黑，本次挂机内不再选。
        // 只有一种情况放出来：那只怪自己走开了 3 格以上（位置变了，也许就通了）。
        private const double TARGET_ATTACK_TIMEOUT = 6.0;
        private uint _targetLockId;
        private DateTime _targetLockTime = DateTime.MinValue;
        private readonly Dictionary<uint, Point> _permaPos = new Dictionary<uint, Point>(); // 永久拉黑时它站的位置
        
        // ===== 3.0.0.106-C10：反复选中兜底 + 接近过程诊断 =====
        // 用户口径：同一只怪反复被选中 3 次以上还没打到，就永久拉黑。
        // 另外把"接近"分支的每条出口都打出来 —— 之前一直看不到日志，是因为大部分帧被
        // PathFinderTime 的 2 秒节流挡在门外，什么也没做也没记。
        private const int TARGET_SELECT_LIMIT = 3;
        private readonly Dictionary<uint, int> _selectCount = new Dictionary<uint, int>();
        private DateTime _approachLogTime = DateTime.MinValue;
        // 3.0.0.106-C11：接近目标的 A* 独立节流。
        // 不能再复用 PathFinderTime —— ProcessInput 里"目标在 9 格内"每帧把它推到 now+2s
        // （本意是拦住 ChangeAutoFightLocation 去远处找怪），结果把这里也锁死：
        // 目标永远在 9 格内 → 节流永远是 2.0s → A* 分支一帧都进不去 → 站着不动。
        private DateTime _approachTryTime = DateTime.MinValue;
        // 3.0.0.106-C12：隔断区登记。
        // 日志实证：鬼灵村 x=343 那堵竖墙，角色在西侧、怪在东侧，直线 4 格 A* 要绕 42~51 步。
        // 单只怪拉黑 30s 根本不够 —— 墙对面怪源源不断，拉黑一只顶上一只，观感就是原地徘徊。
        // 这里把"角色→目标"中点当作墙线中心记下来，半径内 120 秒内不再选怪，并强制离场。
        private readonly List<KeyValuePair<Point, DateTime>> _wallZones = new List<KeyValuePair<Point, DateTime>>();
        private DateTime _wallZoneLogTime = DateTime.MinValue;

        // ===== 3.0.0.106-C03：攻击位寻路 =====
        // 寻路终点不能是怪物脚下（怪占着格，走到那一步必被挡），也不能只取"朝自己的那一格"
        // （那格常是墙/角落）。改为"目标周围 8 格里地形可走的那几个"，一次 A* 找最近可达的。
        private readonly List<Point> _attackSlots = new List<Point>(8);
        private const double PACE_NO_PROGRESS_SECONDS = 5.0;        // 目标 5 秒没更近 → 判定够不到（3.0.0.106-C03 由 8s 收紧，攻击位预筛已在源头挡掉大部分）
        private const double PACE_BLACKLIST_SECONDS = 30.0;         // 拉黑时长
        private const double DENSE_NO_PROGRESS_SECONDS = 12.0;      // 密集区 12 秒没更近 → 换区

        private const double STUCK_NO_MOVE_SECONDS = 6.0;           // 坐标 6 秒没变 → 判定卡死
        private const double TARGET_ABANDON_SECONDS = 3.0;          // 目标 3 秒打不到 → 放弃重选
        private const double NO_MONSTER_RELOCATE_SECONDS = 25.0;    // 25 秒无怪 → 主动换区
        private const double SELF_HEAL_INTERVAL_SECONDS = 15.0;     // 地图结构自愈 + 挂机心跳间隔（3.0.0.62 由 60s 缩短，便于抓徘徊现场）
        private const int STUCK_TELEPORT_THRESHOLD = 3;             // 连续脱困 3 次且允许时用随机传送卷

        // ！ 参数化短距离怪物检测距离
        private const int SHORT_DISTANCE_DETECTION_RANGE = 9; // 战斗模式的怪物检测范围（格）

        // ！ 修复：开关型/被动型/特殊准备型技能不能作为挂机技能——UseMagic 对它们只切换状态或无操作，
        // 不会产生攻击行为，误选后挂机角色会站桩不攻击。用于技能下拉框过滤和 TryAutoSkill 兜底校验。
        public static readonly HashSet<MagicType> NonAutoSkillMagics = new HashSet<MagicType>
        {
            MagicType.Swordsmanship, MagicType.SpiritSword, MagicType.WillowDance, MagicType.VineTreeDance,
            MagicType.Thrusting, MagicType.HalfMoon, MagicType.FlamingSword, MagicType.DragonRise,
            MagicType.BladeStorm, MagicType.DemonicRecovery, MagicType.DestructiveSurge, MagicType.Endurance,
            MagicType.FlameSplash, MagicType.Xuanlonghuansha,
            MagicType.FullBloom, MagicType.WhiteLotus, MagicType.RedLotus, MagicType.SweetBrier, MagicType.Karma
        };

        // ！ 3.0.0.124-C48：新增的一批高阶技能在 System.db 的 MagicInfo 里 School 多数是 Passive/None。
        // 内挂「魔法」标签的表格是按 School 过滤的（只显示主动技能），这批技能会被整段挡掉：
        // 列表里看不到、设不了快捷键、也勾不了「锁人/锁怪」。这里给一份跨职业全集，
        // 已学过的就一律放行到「魔法」标签表格 / 技能Ⅰ·Ⅱ 下拉框 / 挂机技能下拉框。
        public static readonly HashSet<MagicType> NewActiveSkills = new HashSet<MagicType>
        {
            MagicType.ReigningStep,             // 120
            MagicType.RayOfLight,               // 231 混元掌
            MagicType.BurstOfEnergy,            // 232 透心链
            MagicType.ShieldOfPreservation,     // 233 魔光盾
            MagicType.RetrogressionOfEnergy,    // 234 焚魂魔功
            MagicType.FuryBlast,                // 235 魔爆术
            MagicType.TempestOfUnstableEnergy,  // 236 地狱魔焰
            MagicType.MirrorImage,              // 237 分身术
            MagicType.Scarecrow,                // 323 迷魂大法
            MagicType.ThunderKick,              // 324 横扫千军
            MagicType.DragonBreath,             // 325 神灵守护
            MagicType.MassTransparency,         // 326 隐魂术
            MagicType.OathOfThePerished,        // 331
            MagicType.Resolution,               // 422
            MagicType.ChangeOfSeasons,          // 423 心机一转
            MagicType.Release,                  // 424
            MagicType.TheNewBeginning,          // 427 心击一战
            MagicType.Stealth,                  // 435 隐身

            // P6 主线技能（2026-12-09 统一放行「魔法」标签表格 / 技能Ⅰ·Ⅱ / 挂机下拉）
            MagicType.CrushingWave,             // 126 魔魂天咒
            MagicType.Tianmofuti,               // 127 苍龙护体
            MagicType.SuperiorMagicShield,      // 242 护身法盾 / 道力魔盾
            MagicType.LiuxingHuoyu,             // 243 流星火雨
            MagicType.AugmentNeutralize,        // 341 群体锁魂术
            MagicType.DarkSoulPrison,           // 342 黑暗囚笼
            MagicType.Zhaohuandashen,           // 343 大圣召唤术
            MagicType.Concentration,            // 441 激励
            MagicType.SwordOfVengeance,         // 442 业火
            MagicType.Xuanlonghuansha           // 444 旋龙幻杀
        };
        public static bool IsNewActiveSkill(MagicType magic)
        {
            return NewActiveSkills.Contains(magic);
        }

        // ！ 3.0.0.78：以下新增主动技能在 System.db 的 MagicInfo 里 School 被标成 Passive/None，
        // 内挂「技能Ⅰ/技能Ⅱ」下拉框会按 School 过滤，导致这些能手动放的技能选不到。
        // 这里按职业给白名单：只放行到 技能Ⅰ/Ⅱ 下拉框，不改原有过滤逻辑，也不放进远战挂机技能列表。
        private static readonly HashSet<MagicType> WarriorExtraAutoSkills = new HashSet<MagicType>
        {
            MagicType.Assault,              // 狂暴冲撞
            MagicType.SwirlingBlade         // 旋风斩
        };
        private static readonly HashSet<MagicType> WizardExtraAutoSkills = new HashSet<MagicType>
        {
            MagicType.RayOfLight,               // 混元掌
            MagicType.BurstOfEnergy,            // 透心链
            MagicType.ShieldOfPreservation,     // 魔光盾
            MagicType.RetrogressionOfEnergy,    // 焚魂魔功
            MagicType.FuryBlast,                // 魔爆术
            MagicType.TempestOfUnstableEnergy,  // 地狱魔焰
            MagicType.MirrorImage               // 分身术
        };
        private static readonly HashSet<MagicType> TaoistExtraAutoSkills = new HashSet<MagicType>
        {
            MagicType.Scarecrow,            // 迷魂大法
            MagicType.ThunderKick,          // 横扫千军
            MagicType.DragonBreath,         // 神灵守护
            MagicType.MassTransparency      // 隐魂术
        };
        private static readonly HashSet<MagicType> AssassinExtraAutoSkills = new HashSet<MagicType>
        {
            MagicType.CalamityOfFullMoon,   // 满月饿狼
            MagicType.Rake,                 // 血盟
            MagicType.ElementalPuppet,      // 神机妙算
            MagicType.ChangeOfSeasons,      // 心机一转
            MagicType.BloodyFlower,         // 百花盛开
            MagicType.TheNewBeginning,      // 心击一战
            MagicType.AdventOfDemon,        // 修罗降临
            MagicType.AdventOfDevil,        // 罗刹降临
            MagicType.AdvancedBloodyFlower, // 高级百花盛开
            MagicType.Massacre              // 讨伐
        };
        public static bool IsExtraAutoSkill(MagicType magic, MirClass mirClass)
        {
            // C48：新增高阶技能不分职业，只要学过就放行
            if (NewActiveSkills.Contains(magic)) return true;

            switch (mirClass)
            {
                case MirClass.Warrior: return WarriorExtraAutoSkills.Contains(magic);
                case MirClass.Wizard: return WizardExtraAutoSkills.Contains(magic);
                case MirClass.Taoist: return TaoistExtraAutoSkills.Contains(magic);
                case MirClass.Assassin: return AssassinExtraAutoSkills.Contains(magic);
                default: return false;
            }
        }

        public DateTime ProtectTime
        {
            get
            {
                return GameScene.Game.BigPatchBox._ProtectTime;
            }
            set
            {
                GameScene.Game.BigPatchBox._ProtectTime = value;
            }
        }

        #region MapInformation

        public MapInfo MapInfo
        {
            get => _MapInfo;
            set
            {
                if (_MapInfo == value) return;

                MapInfo oldValue = _MapInfo;
                _MapInfo = value;

                OnMapInfoChanged(oldValue, value);
            }
        }
        private MapInfo _MapInfo;
        public event EventHandler<EventArgs> MapInfoChanged;

        /// <summary>3.0.0.175-C117：挂机改全图漫游。
        /// C116 把半径放到 60 格后实机仍是「在一块范围内逛，只是比原来大了」，确认期望是全图挂机。
        /// 「范围挂机」这三个按钮的本意只是「避开地图上下传图通道」，不该附带半径限制，
        /// 因此半径取地图级极大值：选怪过滤、随机漫游点、密度统计、越界回收统统不再受挂机中心约束，
        /// 只保留 GetHangYLimits 的通道避让。</summary>
        private const int HANG_FULL_MAP_RADIUS = 4096;
        private static int HangRadius => HANG_FULL_MAP_RADIUS;

        /// <summary>3.0.0.106-C23：跨图挂机中心待重置标志。</summary>
        private bool _recenterHangOnLocation;

        /// <summary>3.0.0.106-C23：新图落点到达后，把挂机中心落到落点，避免沿用旧图坐标乱跑。</summary>
        public void ApplyPendingHangRecenter(Point loc)
        {
            if (!_recenterHangOnLocation) return;

            _recenterHangOnLocation = false;

            if (!Config.范围挂机) return;

            Config.范围挂机坐标 = new Point(loc.X, loc.Y);
            Diag.Hang($"挂机中心跨图重置 → {loc}");
        }
        public void OnMapInfoChanged(MapInfo oValue, MapInfo nValue)
        {
            TextureValid = false;
            LoadMap();

            if (oValue != null)
            {
                if (nValue == null || nValue.Music != oValue.Music)
                    DXSoundManager.Stop(oValue.Music);
            }

            if (nValue != null)
                DXSoundManager.Play(nValue.Music);

            LLayer.UpdateLights();

            PathFinder = new PathFinder(this);

            if (GameScene.Game != null && GameScene.Game.BigPatchBox != null)
                GameScene.Game.AutoGuajiChanged();

            // 3.0.0.106-C23：跨图后挂机中心要落到新图落点，等 UserLocation 到达再重置
            if (Config.范围挂机) _recenterHangOnLocation = true;

            MapInfoChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Animation

        public int Animation
        {
            get => _Animation;
            set
            {
                if (_Animation == value) return;

                int oldValue = _Animation;
                _Animation = value;

                OnAnimationChanged(oldValue, value);
            }
        }
        private int _Animation;
        public event EventHandler<EventArgs> AnimationChanged;
        public void OnAnimationChanged(int oValue, int nValue)
        {
            AnimationChanged?.Invoke(this, EventArgs.Empty);
            TextureValid = false;
        }



        #endregion
        

        #region MouseLocation

        public Point MouseLocation
        {
            get => _MouseLocation;
            set
            {
                if (_MouseLocation == value) return;

                Point oldValue = _MouseLocation;
                _MouseLocation = value;

                OnMouseLocationChanged(oldValue, value);
            }
        }
        private Point _MouseLocation;
        public event EventHandler<EventArgs> MouseLocationChanged;
        public void OnMouseLocationChanged(Point oValue, Point nValue)
        {
            MouseLocationChanged?.Invoke(this, EventArgs.Empty);
            UpdateMapLocation();
        }

        #endregion

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (FLayer != null)
                FLayer.Size = Size;

            if (LLayer != null)
                LLayer.Size = Size;


            OffSetX = Size.Width/2/CellWidth;
            OffSetY = Size.Height/2/CellHeight;
        }

        public MouseButtons MapButtons;
        public Point MapLocation { get; set; }
        public bool Mining;
        public Point MiningPoint;
        public MirDirection MiningDirection;
        
        public Floor FLayer;
        private Light LLayer;

        public Cell[,] Cells;
        public int Width, Height;

        public List<DXControl> MapInfoObjects = new List<DXControl>();
        public List<MapObject> Objects = new List<MapObject>();
        public List<MirEffect> Effects { get; private set; } = new List<MirEffect>();

        public const int CellWidth = 48, CellHeight = 32;

        public int ViewRangeX = 12, ViewRangeY = 24;

        public static int OffSetX;
        public static int OffSetY;

        private Point TargetLocation;
        private DateTime UpdateTarget;
        #endregion

        public MapControl()
        {
            DrawTexture = true;

            BackColour = Color.Empty;
            
            FLayer = new Floor { Parent = this, Size = Size };
            LLayer = new Light { Parent = this, Location = new Point(-GameScene.Game.Location.X, -GameScene.Game.Location.Y), Size = Size };
            
            // ！ 进入游戏时关闭自动挂机
            Config.开始挂机 = false;
        }

        #region Methods

        protected override void OnClearTexture()
        {
            long _perfT0 = System.Diagnostics.Stopwatch.GetTimestamp();

            base.OnClearTexture();

            if (FLayer.TextureValid)
                DXManager.Sprite.Draw(FLayer.ControlTexture, Color.White);

            if (Config.DrawEffects)
            {
                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Floor) continue;

                    ob.Draw();
                }
            }

            DrawObjects();

            if (MapObject.MouseObject != null) // && MapObject.MouseObject != MapObject.TargetObject)
                MapObject.MouseObject.DrawBlend();

            // 3.0.0.57：名字循环加屏幕裁剪。原来对整张图 Objects 逐个 DrawName，
            // 怪物爆一地物品时屏幕外那几百件也每帧算位置并绘制，帧率直接掉下来。
            foreach (MapObject ob in Objects)
            {
                if (ob.Dead) continue;
                if (ob.DrawX < -CellWidth * 2 || ob.DrawX > Size.Width + CellWidth * 2) continue;
                if (ob.DrawY < -CellHeight * 6 || ob.DrawY > Size.Height + CellHeight * 6) continue;

                switch (ob.Race)
                {
                    case ObjectType.Player:
                        if (!Config.ShowPlayerNames) continue;

                        break;
                    case ObjectType.Item:
                        if (!Config.ShowItemNames || ob.CurrentLocation == MapLocation) continue;
                        // 3.0.0.58：物品名字的纹理是一次 new Texture + 8 向描边 DrawText，一个要几毫秒。
                        // 爆一地装备时上百个新名字挤在同一帧创建，画面直接卡住几秒。
                        // 这里给每帧「首次创建」限个额度，摊到后面十几帧建完，视觉上几乎无感。
                        if (!string.IsNullOrEmpty(ob.Name) && (ob.NameLabel == null || !ob.NameLabel.TextureValid))
                        {
                            if (_itemNameBudget <= 0) continue;
                            _itemNameBudget--;
                        }
                        if (!string.IsNullOrEmpty(ob.Title) && (ob.TitleNameLabel == null || !ob.TitleNameLabel.TextureValid))
                        {
                            if (_itemNameBudget <= 0) continue;
                            _itemNameBudget--;
                        }
                        break;
                    case ObjectType.NPC:
                        break;
                    case ObjectType.Spell:
                        break;
                    case ObjectType.Monster:
                        if (!Config.ShowMonsterNames) continue;
                        break;
                }

                ob.DrawName();
            }

            if (MapObject.MouseObject != null && MapObject.MouseObject.Race != ObjectType.Item)
                MapObject.MouseObject.DrawName();



            // 3.0.0.57：同上，聊天/毒/血条也只处理屏幕内的对象。
            foreach (MapObject ob in Objects)
            {
                if (ob.DrawX < -CellWidth * 2 || ob.DrawX > Size.Width + CellWidth * 2) continue;
                if (ob.DrawY < -CellHeight * 6 || ob.DrawY > Size.Height + CellHeight * 6) continue;

                ob.DrawChat();
                ob.DrawPoison();
                ob.DrawHealth();
            }

            if (Config.DrawEffects)
            {
                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Object || (ob.MapTarget.IsEmpty && ob.Target == User)) continue;

                    ob.Draw();
                }

                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Object || (ob.MapTarget.IsEmpty && ob.Target != User)) continue;

                    ob.Draw();
                }

                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Final) continue;

                    ob.Draw();
                }
            }

            if (Config.ShowDamageNumbers)
                foreach (MapObject ob in Objects)
                    ob.DrawDamage();

            if (MapLocation.X >= 0 && MapLocation.X < Width && MapLocation.Y >= 0 && MapLocation.Y < Height)
            {
                Cell cell = Cells[MapLocation.X, MapLocation.Y];
                int layer = 0;
                if (cell.Objects != null)
                    for (int i = cell.Objects.Count - 1; i >= 0; i--)
                    {
                        ItemObject ob = cell.Objects[i] as ItemObject;

                        ob?.DrawFocus(layer++);
                    }
            }

            DXManager.Sprite.Flush();
            DXManager.Device.SetRenderState(RenderState.SourceBlend, Blend.DestinationColor);
            DXManager.Device.SetRenderState(RenderState.DestinationBlend, Blend.BothInverseSourceAlpha);

            DXManager.Sprite.Draw(LLayer.ControlTexture, Color.White);

            DXManager.Sprite.End();
            DXManager.Sprite.Begin(SpriteFlags.AlphaBlend);

            // 3.0.0.161-C85：本帧整屏重绘耗时（见 Diag.Perf）
            {
                double perTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                double _perfMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _perfT0)*perTick;
                Client.Models.UserObject _u = GameScene.Game == null ? null : GameScene.Game.User;
                bool _mv = _u != null && (_u.CurrentAction == MirAction.Moving || _u.CurrentAction == MirAction.Pushed);
                Diag.Perf.Clear(_perfMs, _mv, QuadRenderer.QuadCount);
            }
        }
        public override void Draw()
        {
            if (!IsVisible || Size.Width == 0 || Size.Height == 0) return;

            _itemNameBudget = 4;

            FLayer.CheckTexture();
            LLayer.CheckTexture();
            
            //CreateTexture();
            OnBeforeDraw();

            DrawControl();
            
            DrawBorder();
            OnAfterDraw();
        }

        private List<MapObject>[] _ObjectBuckets;
        private List<MirEffect>[] _EffectBuckets;

        /// <summary>3.0.0.58：每帧允许新建的物品名字纹理数量（见 Draw 里的物品名字配额）。</summary>
        private int _itemNameBudget;

        // C79dbg：确认亚像素偏移是否真的非整数（每 400ms 落一行）

        private void DrawObjects()
        {
            int minX = Math.Max(0, User.CurrentLocation.X - OffSetX - 4), maxX = Math.Min(Width - 1, User.CurrentLocation.X + OffSetX + 4);
            int minY = Math.Max(0, User.CurrentLocation.Y - OffSetY - 4), maxY = Math.Min(Height - 1, User.CurrentLocation.Y + OffSetY + 25);

            int rowCount = maxY - minY + 1;
            int minDrawX = -(CellWidth * 16);
            int maxDrawX = ((OffSetX * 2) + 16) * CellWidth;

            if (_ObjectBuckets == null || _ObjectBuckets.Length < rowCount)
                _ObjectBuckets = new List<MapObject>[rowCount];
            if (_EffectBuckets == null || _EffectBuckets.Length < rowCount)
                _EffectBuckets = new List<MirEffect>[rowCount];

            for (int i = 0; i < rowCount; i++)
            {
                _ObjectBuckets[i]?.Clear();
                _EffectBuckets[i]?.Clear();
            }

            foreach (MapObject ob in Objects)
            {
                int renderY = ob.RenderY;
                if (renderY < minY || renderY > maxY) continue;
                if (ob.DrawX < minDrawX || ob.DrawX > maxDrawX) continue;

                int index = renderY - minY;
                if (_ObjectBuckets[index] == null) _ObjectBuckets[index] = new List<MapObject>();
                _ObjectBuckets[index].Add(ob);
            }

            if (Config.DrawEffects)
            {
                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Object || ob.Target == null || ob.Target == User) continue;

                    int renderY = ob.Target.RenderY;
                    if (renderY < minY || renderY > maxY) continue;
                    if (ob.DrawX < minDrawX || ob.DrawX > maxDrawX) continue;

                    int index = renderY - minY;
                    if (_EffectBuckets[index] == null) _EffectBuckets[index] = new List<MirEffect>();
                    _EffectBuckets[index].Add(ob);
                }
            }

            for (int i = 0; i < rowCount; i++)
            {
                List<MapObject> bucket = _ObjectBuckets[i];
                if (bucket == null) continue;

                for (int j = 0; j < bucket.Count; j++)
                {
                    if (bucket[j].Dead)
                        bucket[j].Draw();
                }
            }

            // 3.0.0.156-C80：地图大件图块（树/建筑等非整格图）改走自绘四边形，坐标保留小数得到真亚像素平移，
            // 采样在本阶段切 Linear；角色/怪物/UI 仍走 Sprite（整数坐标）并在阶段结束时切回 Point。
            // 注意：行内对象走 Sprite，Sprite.Begin 会把采样器打回 Point，所以每行都要重设一次（Begin 会清采样状态缓存）。
            for (int y = minY; y <= maxY; y++)
            {
                DXManager.Sprite.Flush();
                QuadRenderer.Begin();
                QuadRenderer.SetSampler(true);

                float drawYf = (y - User.CurrentLocation.Y + OffSetY + 1)*CellHeight - User.RenderOffY;

                for (int x = minX; x <= maxX; x++)
                {
                    float drawXf = (x - User.CurrentLocation.X + OffSetX)*CellWidth - User.RenderOffX;

                    Cell cell = Cells[x, y];

                    MirLibrary library;
                    LibraryFile file;

                    if (Libraries.KROrder.TryGetValue(cell.MiddleFile, out file) && file != LibraryFile.Tilesc && CEnvir.LibraryList.TryGetValue(file, out library))
                    {
                        int index = cell.MiddleImage - 1;

                        bool blend = false;
                        if (cell.MiddleAnimationFrame > 1 && cell.MiddleAnimationFrame < 255)
                        {
                            index += Animation%(cell.MiddleAnimationFrame & 0x4F);
                            blend = (cell.MiddleAnimationFrame & 0x50) > 0;
                        }

                        Size s = library.GetSize(index);

                        if ((s.Width != CellWidth || s.Height != CellHeight) && (s.Width != CellWidth*2 || s.Height != CellHeight*2))
                        {
                            if (!blend)
                                library.DrawQuad(index, drawXf, drawYf - s.Height, Color.White, 1F);
                            else
                                library.DrawQuad(index, drawXf, drawYf - s.Height, Color.White, 0.5F);
                        }
                    }



                    if (Libraries.KROrder.TryGetValue(cell.FrontFile, out file) && file != LibraryFile.Tilesc && CEnvir.LibraryList.TryGetValue(file, out library))
                    {
                        int index = cell.FrontImage - 1;

                        bool blend = false;
                        if (cell.FrontAnimationFrame > 1 && cell.FrontAnimationFrame < 255)
                        {
                            index += Animation % (cell.FrontAnimationFrame & 0x4F);
                            blend = (cell.MiddleAnimationFrame & 0x50) > 0;
                        }
                    
                        Size s = library.GetSize(index);


                        if ((s.Width != CellWidth || s.Height != CellHeight) && (s.Width != CellWidth*2 || s.Height != CellHeight*2))
                        {
                            if (!blend)
                                library.DrawQuad(index, drawXf, drawYf - s.Height, Color.White, 1F);
                            else
                                library.DrawQuad(index, drawXf, drawYf - s.Height, Color.White, 0.5F);
                        }
                    }
                }



                // 本行大件图块在本行对象之前提交，保证图块与对象的 z 交替顺序不变
                QuadRenderer.Flush();

                int rowIndex = y - minY;

                List<MapObject> rowObjects = _ObjectBuckets[rowIndex];
                if (rowObjects != null)
                {
                    for (int j = 0; j < rowObjects.Count; j++)
                    {
                        if (!rowObjects[j].Dead)
                            rowObjects[j].Draw();
                    }
                }

                if (Config.DrawEffects)
                {
                    List<MirEffect> rowEffects = _EffectBuckets[rowIndex];
                    if (rowEffects != null)
                    {
                        for (int j = 0; j < rowEffects.Count; j++)
                            rowEffects[j].Draw();
                    }
                }
            }

            // 地图阶段结束：提交剩余图块并把采样器切回 Point，角色/UI/文字必须保持像素边缘
            QuadRenderer.Flush();
            QuadRenderer.SetSampler(false);

            if (User.Opacity != 1f) return;
            float oldOpacity = MapObject.User.Opacity;
            MapObject.User.Opacity = 0.65F;

            MapObject.User.DrawBody(false);

            MapObject.User.Opacity = oldOpacity;
        }
        public void UpdateLights()
        { LLayer?.UpdateLights(); }

        private void LoadMap()
        {
            try
            {
                if (!File.Exists(Config.MapPath + MapInfo.FileName + ".map")) return;

                using (MemoryStream mStream = new MemoryStream(File.ReadAllBytes(Config.MapPath + MapInfo.FileName + ".map")))
                using (BinaryReader reader = new BinaryReader(mStream))
                {
                    mStream.Seek(22, SeekOrigin.Begin);
                    Width = reader.ReadInt16();
                    Height = reader.ReadInt16();

                    mStream.Seek(28, SeekOrigin.Begin);

                    Cells = new Cell[Width, Height];
                    for (int x = 0; x < Width; x++)
                        for (int y = 0; y < Height; y++)
                            Cells[x, y] = new Cell();

                    for (int x = 0; x < Width/2; x++)
                        for (int y = 0; y < Height/2; y++)
                        {
                            Cells[(x*2), (y*2)].BackFile = reader.ReadByte();
                            Cells[(x*2), (y*2)].BackImage = reader.ReadUInt16();
                        }

                    for (int x = 0; x < Width; x++)
                        for (int y = 0; y < Height; y++)
                        {
                            byte flag = reader.ReadByte();
                            Cells[x, y].MiddleAnimationFrame = reader.ReadByte();

                            byte value = reader.ReadByte();
                            Cells[x, y].FrontAnimationFrame = value == 255 ? 0 : value;
                            Cells[x, y].FrontAnimationFrame &= 0x8F; //Probably a Blend Flag

                            Cells[x, y].FrontFile = reader.ReadByte();
                            Cells[x, y].MiddleFile = reader.ReadByte();

                            Cells[x, y].MiddleImage = reader.ReadUInt16() + 1;
                            Cells[x, y].FrontImage = reader.ReadUInt16() + 1;

                            mStream.Seek(3, SeekOrigin.Current);

                            Cells[x, y].Light = (byte) (reader.ReadByte() & 0x0F)*2;

                            mStream.Seek(1, SeekOrigin.Current);

                            Cells[x, y].Flag = ((flag & 0x01) != 1) || ((flag & 0x02) != 2);
                        }
                }
            }
            catch (Exception ex)
            {
                CEnvir.SaveError(ex.ToString());
            }

            foreach (MapObject ob in Objects)
                if (ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
                    Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].AddObject(ob);
        }

        public override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            MouseLocation = e.Location;
        }
        public override void OnMouseDown(MouseEventArgs e)
        {

            base.OnMouseDown(e);

            if (GameScene.Game.Observer) return;

            MapButtons |= e.Button;

            if (e.Button == MouseButtons.Right)
            {
                if (Config.RightClickDeTarget && MapObject.TargetObject?.Race == ObjectType.Monster)
                    MapObject.TargetObject = null;
            }

            if (e.Button == MouseButtons.Middle)
            {
                if (Config.是否开启鼠标中间按钮自动使用坐骑)
                {
                    if (!GameScene.Game.Observer)
                    {
                        if (CEnvir.Now < User.NextActionTime || User.ActionQueue.Count > 0) return;
                        if (CEnvir.Now < User.ServerTime) return;

                        User.ServerTime = CEnvir.Now.AddSeconds(5);
                        CEnvir.Enqueue(new C.Mount());
                    }
                }
                else if (Config.是否开启鼠标中间按钮自动使用技能)
                {
                    if (!GameScene.Game.Observer)
                    {
                        switch (Config.鼠标中间按钮使用F几的技能)
                        {
                            case 1:
                                GameScene.Game.UseMagic(SpellKey.Spell01);
                                break;
                            case 2:
                                GameScene.Game.UseMagic(SpellKey.Spell02);
                                break;
                            case 3:
                                GameScene.Game.UseMagic(SpellKey.Spell03);
                                break;
                            case 4:
                                GameScene.Game.UseMagic(SpellKey.Spell04);
                                break;
                            case 5:
                                GameScene.Game.UseMagic(SpellKey.Spell05);
                                break;
                            case 6:
                                GameScene.Game.UseMagic(SpellKey.Spell06);
                                break;
                            case 7:
                                GameScene.Game.UseMagic(SpellKey.Spell07);
                                break;
                            case 8:
                                GameScene.Game.UseMagic(SpellKey.Spell08);
                                break;
                            case 9:
                                GameScene.Game.UseMagic(SpellKey.Spell09);
                                break;
                            case 10:
                                GameScene.Game.UseMagic(SpellKey.Spell10);
                                break;
                            case 11:
                                GameScene.Game.UseMagic(SpellKey.Spell11);
                                break;
                            case 12:
                                GameScene.Game.UseMagic(SpellKey.Spell12);
                                break;
                        }
                    }
                }
            }

            if (e.Button != MouseButtons.Left) return;


            DXItemCell cell = DXItemCell.SelectedCell;
            if (cell != null)
            {
                MapButtons &= ~e.Button;

                if (cell.GridType == GridType.Belt)
                {
                    cell.QuickInfo = null;
                    cell.QuickItem = null;
                    DXItemCell.SelectedCell = null;

                    ClientBeltLink link = GameScene.Game.BeltBox.Links[cell.Slot];
                    CEnvir.Enqueue(new C.BeltLinkChanged { Slot = link.Slot, LinkIndex = link.LinkInfoIndex, LinkItemIndex = link.LinkItemIndex }); //Update serve
                    return;
                }

                //if (cell.GridType == GridType.AutoPotion)
                //{
                //    cell.QuickInfo = null;
                //    cell.QuickItem = null;
                //    DXItemCell.SelectedCell = null;

                //    GameScene.Game.AutoPotionBox.Rows[cell.Slot].SendUpdate();
                //    return;
                //}


                // C163：选中的格子里已经没有物品（丢出后回包把格子清空、换装、重登残影）时，
                // 下面 cell.Item.Flags 就是裸空引用，点一下地图客户端就崩。
                if (cell.Item == null)
                {
                    DXItemCell.SelectedCell = null;
                    return;
                }

                if ((cell.Item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked || (cell.GridType != GridType.Inventory && cell.GridType != GridType.CompanionInventory))
                {
                    DXItemCell.SelectedCell = null;
                    return;
                }

                if (cell.Item.Count <= 1)
                {
                    // 只有1个，直接丢弃（记进自丢名单，免得被内挂自动捡回来）
                    BigPatchDialog.MarkSelfDrop(cell.Item.Index);
                    CEnvir.Enqueue(new C.ItemDrop
                    {
                        Link = new CellLinkInfo { GridType = cell.GridType, Slot = cell.Slot, Count = 1 }
                    });
                    cell.Locked = true;
                    DXItemCell.SelectedCell = null;
                    return;
                }

                // 多于1个，弹窗，默认最大值
                DXItemAmountWindow window = new DXItemAmountWindow("掉落物品", cell.Item);
                window.ConfirmButton.MouseClick += (o, a) =>
                {
                    if (window.Amount <= 0) return;

                    BigPatchDialog.MarkSelfDrop(cell.Item.Index);
                    CEnvir.Enqueue(new C.ItemDrop
                    {
                        Link = new CellLinkInfo { GridType = cell.GridType, Slot = cell.Slot, Count = window.Amount }
                    });

                    cell.Locked = true;
                };
                DXItemCell.SelectedCell = null;
                return;
            }

            if (GameScene.Game.GoldPickedUp)
            {
                MapButtons &= ~e.Button;
                DXItemAmountWindow window = new DXItemAmountWindow("掉落物品", new ClientUserItem(Globals.GoldInfo, User.Gold));

                window.ConfirmButton.MouseClick += (o, a) =>
                {
                    if (window.Amount <= 0) return;

                    CEnvir.Enqueue(new C.GoldDrop
                    {
                        Amount = window.Amount
                    });

                };

                GameScene.Game.GoldPickedUp = false;
                return;
            }
            
            if (CanAttack(MapObject.MouseObject))
            {
                MapObject.TargetObject = MapObject.MouseObject;

                if (MapObject.MouseObject.Race == ObjectType.Monster && ((MonsterObject) MapObject.MouseObject).MonsterInfo.AI >= 0) //Check if AI is guard
                {
                    MapObject.MagicObject = MapObject.TargetObject;
                    GameScene.Game.FocusObject = MapObject.MouseObject;
                }
                return;
            }

            MapObject.TargetObject = null;
            GameScene.Game.FocusObject = null;
            //GameScene.Game.OldTargetObjectID = 0;
        }
        public override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            switch (e.Button)
            {
                case MouseButtons.Left:
                    if (GameScene.Game.Observer) return;

                    GameScene.Game.AutoRun = false;
                    if (MapObject.MouseObject == null) return;
                    NPCObject npc = MapObject.MouseObject as NPCObject;
                    if (npc != null)
                    {
                        if (CEnvir.Now <= GameScene.Game.NPCTime) return;

                        GameScene.Game.NPCTime = CEnvir.Now.AddSeconds(1);

                        CEnvir.Enqueue(new C.NPCCall { ObjectID = npc.ObjectID });
                    }
                    break;
                case MouseButtons.Right:
                    GameScene.Game.AutoRun = false;

                    if (User.CurrentAction == MirAction.Standing)
                        GameScene.Game.CanRun = false;

                    if (!CEnvir.Ctrl) return;

                    PlayerObject player = MapObject.MouseObject as PlayerObject;

                    if (player == null || player == MapObject.User) return;
                    if (CEnvir.Now <= GameScene.Game.InspectTime && player.ObjectID == GameScene.Game.InspectID) return;

                    GameScene.Game.InspectTime = CEnvir.Now.AddMilliseconds(2500);
                    GameScene.Game.InspectID = player.ObjectID;
                    CEnvir.Enqueue(new C.Inspect { Index = player.CharacterIndex });
                    break;
            }
        }

        public void CheckCursor()
        {
            MapObject deadObject = null, itemObject = null;
            
            for (int d = 0; d < 4; d++)
            {
                for (int y = MapLocation.Y - d; y <= MapLocation.Y + d; y++)
                {
                    if (y >= Height) continue;
                    if (y < 0) break;
                    for (int x = MapLocation.X - d; x <= MapLocation.X + d; x++)
                    {
                        if (x >= Width) continue;
                        if (x < 0) break;

                        List<MapObject> list = Cells[x, y].Objects;
                        if (list == null) continue;

                        MapObject cellSelect = null;
                        for (int i = list.Count - 1; i >= 0; i--)
                        {
                            MapObject ob = list[i];

                            if (ob == MapObject.User || ob.Race == ObjectType.Spell || ((x != MapLocation.X || y != MapLocation.Y) && !ob.MouseOver(MouseLocation))) continue;

                            if (ob.Dead || (ob.Race == ObjectType.Monster && ((MonsterObject)ob).CompanionObject != null))
                            {
                                if (deadObject == null)
                                    deadObject = ob;
                                continue;
                            }
                            if (ob.Race == ObjectType.Item)
                            {
                                if (itemObject == null)
                                    itemObject = ob;
                                continue;
                            }
                            if (x == MapLocation.X && y == MapLocation.Y && !ob.MouseOver(MouseLocation))
                            {
                                if (cellSelect == null)
                                    cellSelect = ob;
                            }
                            else
                            {
                                MapObject.MouseObject = ob;
                                return;
                            }
                        }

                        if (cellSelect != null)
                        {
                            MapObject.MouseObject = cellSelect;
                            return;
                        }
                    }
                }
            }

            MapObject mouseOb = deadObject ?? itemObject;

            if (mouseOb == null)
            {
                if ((User.CurrentLocation.X == MapLocation.X && User.CurrentLocation.Y == MapLocation.Y) || User.MouseOver(MouseLocation))
                    mouseOb = User;
            }


            MapObject.MouseObject = mouseOb;
        }

        public void ProcessInput()
        {
            if (GameScene.Game.Observer) return;

            Diag.Input($"obs={GameScene.Game.Observer} user={(User==null?"null":"ok")} dead={(User==null?"-":User.Dead.ToString())} para={(User==null?"-":((User.Poison & PoisonType.Paralysis) == PoisonType.Paralysis).ToString())} buffs={(User==null?-1:User.Buffs.Count)} act={(User==null?"-":User.CurrentAction.ToString())} q={(User==null?-1:User.ActionQueue.Count)} magic={(User!=null && User.MagicAction!=null)}");

            // ！ 新增：统一的AutoPath清除机制
            // 在每帧开始检查是否需要清除pathfinding
            ClearAutoPathIfNeeded();

            // 3.0.0.106-C05：检查上一次移动是否被服务端拒绝（客户端可走、实际过不去的"假路"）
            UpdateMoveProbe();

            // ！ 修复：仅在挂机状态改变时清除路径，而不是每帧都清除
            if (!Config.开始挂机 && _lastAutoAndroidState)
            {
                // 挂机从打开切换到关闭，此时才清除挂机路径
                AutoPath = false;
                if (CurrentPath != null)
                {
                    CurrentPath.Clear();
                    CurrentPath = null;
                }
                // ！ 停止当前脚步
                if (User.CurrentAction == MirAction.Moving)
                {
                    User.AttemptAction(new ObjectAction(MirAction.Standing, User.Direction, User.CurrentLocation));
                }

                // ！ ③ 挂机结束：输出本次挂机统计（时长/脱困/放弃目标/自愈），便于判断挂机质量
                if (_hangStartTime != DateTime.MinValue)
                {
                    TimeSpan span = CEnvir.Now - _hangStartTime;
                    Diag.Hang($"挂机结束 时长={(int)span.TotalMinutes}分 脱困={_escapeCount} 放弃目标={_abandonCount} 自愈={_selfHealCount} 位置={User?.CurrentLocation} 图={MapInfo?.Index}");
                    if (_escapeCount > 0 || _abandonCount > 0 || _selfHealCount > 0)
                        GameScene.Game.ReceiveChat($"挂机结束：{(int)span.TotalMinutes} 分钟，脱困 {_escapeCount} 次，放弃目标 {_abandonCount} 次，结构自愈 {_selfHealCount} 次", MessageType.System);
                    _hangStartTime = DateTime.MinValue;
                }
            }
            else if (Config.开始挂机 && !_lastAutoAndroidState)
            {
                // ！ ③ 挂机开始：重置计数与看门狗基准
                _hangStartTime = CEnvir.Now;
                _escapeCount = 0;
                _abandonCount = 0;
                _stuckCount = 0;
                _selfHealCount = 0;
                _lastMoveTime = CEnvir.Now;
                _lastMoveLocation = User != null ? User.CurrentLocation : Point.Empty;
                _lastSelfHealTime = CEnvir.Now;
                _targetInvalidSince = DateTime.MinValue;
                _noMonsterSince = DateTime.MinValue;
                Diag.Hang($"挂机开始 位置={User?.CurrentLocation} 图={MapInfo?.Index} 范围挂机={Config.范围挂机} 挂机半径={HangRadius} 通道模式={Config.挂机范围模式}");
            }
            _lastAutoAndroidState = Config.开始挂机; // 记录本帧状态

            if (User == null || (User.Dead || (User.Poison & PoisonType.Paralysis) == PoisonType.Paralysis || User.Buffs.Any(x => x.Type == BuffType.DragonRepulse || x.Type == BuffType.FrostBite))) return; //Para or Frozen??


            if (User.MagicAction != null)
            {
                if (CEnvir.Now < MapObject.User.NextActionTime || MapObject.User.ActionQueue.Count != 0) return;

                //  if (QueuedMagic.Action == MirAction.Magic && (Spell)QueuedMagic.Extra[1] == Magic.ShoulderDash && !GameScene.Game.MoveFrame) return;

                MapObject.User.AttemptAction(User.MagicAction);
                User.MagicAction = null;
                Mining = false;
            }

            // 新增：自动选怪和寻路逻辑（目测来自国服大补帖 ProcessInput2）
            // C291（审查项 A-03）：「暂停辅助功能」原来只管自动技能，挂机主循环照跑。
            // 这里把选怪/寻路/走位/拾取整段都挂到暂停开关上，暂停时立刻停手。
            if (Config.开始挂机 && !Config.暂停辅助功能)
            {
                // ！ ③ 挂机看门狗：坐标静止计时（供卡死判定用） + 每 60 秒地图结构自愈
                UpdateHangWatchdog();

                // 3.0.0.106-C05：不管目标换成谁，自身 6 秒没挪窝就放弃目标；连续两次主动走开
                WatchSelfStuck();

                // ！ 新增：检查是否有近身怪物，优先攻击
                // 这样即使在长距离pathfinding中也能快速响应近身怪物
                MapObject closestMonster = null;
                int closestDistance = int.MaxValue;
                
                foreach (MapObject obj in Objects)
                {
                    if (obj == null || obj.Dead || obj == User) continue;
                    if (obj.Race != ObjectType.Monster || !string.IsNullOrEmpty(obj.PetOwner)) continue;
                    // ！ 修复：跳过 AI<0 的不可攻击怪（如木桩/看板怪），与 SelectMonster 的 CanAttackTarget 标准一致
                    if (((MonsterObject)obj).MonsterInfo.AI < 0) continue;

                    int distance = Functions.Distance(User.CurrentLocation, obj.CurrentLocation);
                    if (distance < closestDistance)
                    {
                        closestDistance = distance;
                        closestMonster = obj;
                    }
                }
                
                // 如果发现近身怪物（3格以内），立即停止pathfinding并切换到战斗
                // 3.0.0.106-C06：正在"主动离开这片死区"的赶路途中不要被 2~3 格外的怪打断。
                // C04 起这里会立刻清 AutoPath，导致走开指令刚发出就被下面这段截掉，
                // 角色永远停在原地换目标；只有 1 格内（真能马上打）才允许打断赶路。
                if (closestMonster != null && closestDistance < 4
                    && (!(AutoPath && IsLongDistanceMode) || (closestDistance <= 1 && CEnvir.Now >= _forceLeaveUntil)))
                {
                    // ！ 修复（3.0.0.61）：同样加粘滞。两只怪都在 3 格内时，
                    // "最近的那只"每帧都可能变，原版会导致目标每帧跳、角色原地左右蹭。
                    MapObject cur = GameScene.Game.TargetObject;
                    bool needSwitch = cur == null || cur.Dead
                        || Functions.Distance(User.CurrentLocation, cur.CurrentLocation) >= 4
                        || closestDistance + 1 < Functions.Distance(User.CurrentLocation, cur.CurrentLocation)
                        // 3.0.0.106-C04：身边 1 格就有能打的怪，而当前目标还在 2 格以外 —— 先打身边的。
                        // 被一群怪围住时，外面那只再近也走不过去，只盯着它就会"不打也不动"。
                        || (closestDistance <= 1 && Functions.Distance(User.CurrentLocation, cur.CurrentLocation) > 1);

                    if (needSwitch)
                    {
                        GameScene.Game.TargetObject = closestMonster;
                        _shouldClearAutoPath = true; // 标记需要清除pathfinding

                        // 3.0.0.106-C04：立刻把正在跑的那条"被围死走不动"的路径清掉。
                        // 只打标记的话，下一帧 AutoWalkPath 还会先接管，AndroidProcess 依然进不去。
                        if (AutoPath)
                        {
                            AutoPath = false;
                            CurrentPath = null;
                            IsLongDistanceMode = false;
                            PathFinderTime = DateTime.MinValue;
                            _pathBlockedTicks = 0;
                        }
                    }
                }
                // 否则按原逻辑选怪
                else if (GameScene.Game.TargetObject == null || GameScene.Game.TargetObject.Dead || !Functions.InRange(GameScene.Game.TargetObject.CurrentLocation, MapControl.User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                {
                    MapObject mapObject = null;

                    mapObject = SelectMonster();

                    int num;
                    if (mapObject != null)
                    {
                        int objectId1 = (int)mapObject.ObjectID;
                        uint? objectId2 = GameScene.Game.TargetObject?.ObjectID;
                        int valueOrDefault = (int)objectId2.GetValueOrDefault();
                        num = !(objectId1 == valueOrDefault & objectId2.HasValue) ? 1 : 0;
                    }
                    else
                        num = 0;
                    if (num != 0)
                        GameScene.Game.TargetObject = mapObject;
                    else
                    {
                        // ！ 改进：仅在1秒延迟后再执行下一次寻路计算，减少消耗
                        if (CEnvir.Now >= _lastAutoStateChangeTime.AddSeconds(STATE_CHANGE_DELAY))
                        {
                            ChangeAutoFightLocation();
                            _lastAutoStateChangeTime = CEnvir.Now;
                        }
                    }
                }
                else
                    AndroidProcess();
            }
            
            if (MapObject.TargetObject != null && !MapObject.TargetObject.Dead && ((MapObject.TargetObject.Race == ObjectType.Monster && string.IsNullOrEmpty(MapObject.TargetObject.PetOwner)) || (CEnvir.Shift || Config.免SHIFT)))
            {
                //if (Functions.Distance(MapObject.TargetObject.CurrentLocation, MapObject.User.CurrentLocation) ==  1 && CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                //{
                //    MapObject.User.AttemptAction(new ObjectAction(
                //        MirAction.Attack,
                //        Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation),
                //        MapObject.User.CurrentLocation,
                //        0, //Ranged Attack Target ID
                //        MagicType.None,
                //        Element.None));
                //    return;
                //}
                bool flag = true;
                
                // 修改：自动四花只在战斗状态下执行
                // ！ 注释：此处自动四花逻辑与 BigPatchDialog.CastFourFlowers（BigPatchDialog.cs:216-232）重复实现
                // 区别：此处有战斗状态检查（CombatTime 10秒内），CastFourFlowers 无此检查（每帧调用）
                // 维护时两处需同步修改
                if (Config.自动四花 && CEnvir.Now < User.CombatTime.AddSeconds(10))
                {
                    if (!User.Buffs.Any(x =>
                    {
                        if (x.Type != BuffType.FullBloom && x.Type != BuffType.WhiteLotus)
                            return x.Type == BuffType.RedLotus;

                        return true;
                    }))
                    {
                        GameScene.Game.UseMagic(MagicType.FullBloom);
                        flag = false;
                    }


                    if (User.Buffs.Any(x => x.Type == BuffType.FullBloom))
                    {
                        GameScene.Game.UseMagic(MagicType.WhiteLotus);
                        flag = false;
                    }

                    if (User.Buffs.Any<ClientBuffInfo>((Func<ClientBuffInfo, bool>)(x => x.Type == BuffType.WhiteLotus)))
                    {
                        GameScene.Game.UseMagic(MagicType.RedLotus);
                        flag = false;
                    }

                    if (User.Buffs.Any<ClientBuffInfo>((Func<ClientBuffInfo, bool>)(x => x.Type == BuffType.RedLotus)))
                    {
                        GameScene.Game.UseMagic(MagicType.SweetBrier);
                        flag = false;
                    }
                }

                if (Config.开始挂机)
                {
                    // ！ 修复：仅当目标进入战斗范围（9格）时才推迟寻路计时
                    // 否则目标在 9~25 格时 ChangeAutoFightLocation 会被 PathFinderTime 永久拦截，
                    // 角色既不寻路也不放技能（站桩），远程职业失去远程优势，被动怪场景会永久卡死
                    if (Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                        PathFinderTime = CEnvir.Now.AddSeconds(2.0);
                    // ！ 改进：使用"远程技能挂机"配置项替代职业判断
                    // if (Config.自动躲避 && ((User.Class == MirClass.Wizard || User.Class == MirClass.Taoist) && (double)Functions.Distance(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation) < 18.0))
                    if (Config.自动躲避 && (Config.是否远战挂机 && (double)Functions.Distance(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation) < 18.0))
                    {
                        MirDirection mirDirection1 = Functions.ShiftDirection(Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation), 4);
                        if (!CanMove(mirDirection1, 1))
                        {
                            MirDirection mirDirection2 = DirectionBest(mirDirection1, 1, MapObject.TargetObject.CurrentLocation);

                            if (mirDirection2 == mirDirection1)
                            {
                                if (mirDirection1 != User.Direction)
                                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, mirDirection1, MapObject.User.CurrentLocation, Array.Empty<object>()));

                                if (!Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                                    return;

                                if (Config.远战挂机是否使用技能)
                                    TryAutoSkill();
                                return;
                            }
                            mirDirection1 = mirDirection2;
                        }

                        if (GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                        {
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, mirDirection1, Functions.Move(MapObject.User.CurrentLocation, mirDirection1, 1), new object[2]
                            {
                                1,
                                MagicType.None
                            }));
                            return;
                        }
                    }

                    //if (GameScene.Game.AutoPoison()) return;

                    // ！ 改进：使用"远程技能挂机"配置项替代职业判断
                    //  if ((User.Class == MirClass.Taoist || User.Class == MirClass.Wizard) && Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                    if (Config.是否远战挂机 && Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                    {
                        // ！ 修复：TryAutoSkill 返回 false（技能未配置或为开关型技能）时不拦截，
                        // 继续走下方的普通攻击流程，避免挂机角色站桩不攻击
                        if (Config.远战挂机是否使用技能 && TryAutoSkill())
                            return;
                    }
                }

                int targetDistance = Functions.Distance(MapObject.TargetObject.CurrentLocation, MapObject.User.CurrentLocation);
                
                // ！ 新增：如果距离为0（重叠），尝试向任意可移动方向走一步
                if (targetDistance == 0 && GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                {
                    // 尝试所有8个方向，找到第一个可以移动的方向
                    for (int i = 0; i < 8; i++)
                    {
                        MirDirection tryDirection = (MirDirection)i;
                        if (CanMove(tryDirection, 1))
                        {
                            // 找到可移动的方向，执行移动
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, tryDirection, Functions.Move(MapObject.User.CurrentLocation, tryDirection, 1), new object[2]
                            {
                                1,
                                MagicType.None
                            }));
                            return;
                        }
                    }
                    // 如果所有方向都不能移动，至少改变朝向
                    MirDirection faceDirection = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation);
                    if (faceDirection != User.Direction)
                    {
                        MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, faceDirection, MapObject.User.CurrentLocation));
                    }
                    return;
                }
                // 距离为1则执行操作
                if (targetDistance == 1 && CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                {
                    // ！ 修复：复用 TryAutoSkill（含 None/黑名单/冷却/MP 检查），避免无效技能白调用
                    // 返回值不用管：false 时不放技能，true 时放了技能，下方平砍照常执行（原语义不变）
                    if (Config.开始挂机 && (flag && User.Class == MirClass.Assassin && Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE)))
                        TryAutoSkill();

                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Attack, Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation), MapObject.User.CurrentLocation, new object[3]
                    {
                        0,
                        MagicType.None,
                        Element.None
                    }));

                    return;
                }
            }
            else if(Config.开始挂机 && (PathFinderTime < CEnvir.Now && !GameScene.Game.MapControl.AutoPath))
            {
                int x;
                int y;

                if (Config.范围挂机)
                {
                    // ！ 修复：先将挂机中心点钳制到地图范围内，避免坐标越界时 Random.Next(min > max) 抛异常导致游戏崩溃
                    int centerX = Math.Min(Math.Max((int)Config.范围挂机坐标.X, 0), GameScene.Game.MapControl.Width - 1);
                    int centerY = Math.Min(Math.Max((int)Config.范围挂机坐标.Y, 0), GameScene.Game.MapControl.Height - 1);
                    int range = HangRadius;
                    int walkLoY = Math.Max(centerY - range, 0);
                    int walkHiY = Math.Min(centerY + range, GameScene.Game.MapControl.Height - 1);
                    // 3.0.0.106-C23：随机走位点也不落到上下通道区域
                    if (Config.挂机范围模式 > 0)
                    {
                        GetHangYLimits(out int topY, out int bottomY);
                        walkLoY = Math.Max(walkLoY, topY);
                        walkHiY = Math.Min(walkHiY, bottomY);
                        if (walkHiY < walkLoY) walkHiY = walkLoY;
                    }
                    x = CEnvir.Random.Next(Math.Max(centerX - range, 0), Math.Min(centerX + range, GameScene.Game.MapControl.Width - 1));
                    y = CEnvir.Random.Next(walkLoY, walkHiY);
                }
                else
                {
                    x = CEnvir.Random.Next(0, GameScene.Game.MapControl.Width - 1);
                    y = CEnvir.Random.Next(0, GameScene.Game.MapControl.Height - 1);
                }

                List<Node> path = GameScene.Game.MapControl.PathFinder.FindPath(MapObject.User.CurrentLocation, new Point(x, y));
                if (path != null && path.Count != 0)
                {
                    GameScene.Game.MapControl.CurrentPath = path;
                    GameScene.Game.MapControl.AutoPath = true;
                    // ！ 修复：设置 2 秒冷却，避免路径走完后立即重寻（依赖 ChangeAutoFightLocation 兜底语义混乱）
                    PathFinderTime = CEnvir.Now.AddSeconds(2.0);
                }
            }

            //If  auto run

            MirDirection direction = MouseDirection(), best;

            if (GameScene.Game.AutoRun)
            {
                if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip) 
                    return;

                Run(direction);
                return;
            }

            if (MouseControl == this)
            {
                switch (MapButtons)
                {
                    case MouseButtons.Left:
                        Mining = false;

                        if ((CEnvir.Shift || Config.免SHIFT) && MapObject.TargetObject == null)
                        {

                            if (CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                                MapObject.User.AttemptAction(new ObjectAction(
                                    MirAction.Attack, //RANDOMIZE
                                    direction,
                                    MapObject.User.CurrentLocation,
                                    0, //Ranged Attack Target ID
                                    MagicType.None,
                                    Element.None));
                            return;
                        }

                        if (CEnvir.Alt)
                        {
                            if (User.Horse == HorseType.None)
                                MapObject.User.AttemptAction(new ObjectAction(
                                MirAction.Harvest,
                                direction,
                                MapObject.User.CurrentLocation));
                            return;
                        }

                        if (MapLocation == MapObject.User.CurrentLocation)
                        {
                            if (CEnvir.Now <= GameScene.Game.PickUpTime) return;


                            CEnvir.Enqueue(new C.PickUp() { PickType = (byte)PickType.Sequence });
                            GameScene.Game.PickUpTime = CEnvir.Now.AddMilliseconds(250);

                            return;
                        }

                        if (MapObject.MouseObject != null && MapObject.MouseObject.Race != ObjectType.Item && !MapObject.MouseObject.Dead) break;

                        // 新增：停止自动寻路（来自 ProcessInput2）
                        if (AutoPath)
                            AutoPath = false;

                        ClientUserItem weap = GameScene.Game.Equipment[(int) EquipmentSlot.Weapon];
                        
                        if (MapInfo.CanMine && weap != null && weap.Info.Effect == ItemEffect.PickAxe)
                        {
                            MiningPoint = Functions.Move(User.CurrentLocation, direction);

                            if (MiningPoint.X >= 0 && MiningPoint.Y >= 0 && MiningPoint.X < Width && MiningPoint.Y < Height && Cells[MiningPoint.X, MiningPoint.Y].Flag)
                            {
                                Mining = true;
                                break;
                            }
                        }

                        bool _diagCanMove = CanMove(direction, 1);
                        Diag.Click($"dir={direction} canMove={_diagCanMove} moveFrame={GameScene.Game.MoveFrame} poison={User.Poison} userDir={User.Direction} act={User.CurrentAction} q={User.ActionQueue.Count} loc={User.CurrentLocation} map={(MapInfo==null?"null":MapInfo.GetType().Name)} size={Width}x{Height}");
                        if (!_diagCanMove)
                        {
                            // 鼠标点地寻路：正面是墙或怪时不要只原地转身，先按 A* 绕过障碍走过去。
                            // 怪/人只当临时障碍，终点吸附到最近空地，避免点到怪脚下永远无路。
                            if (MapLocation != User.CurrentLocation && Functions.Distance(MapLocation, User.CurrentLocation) > 1)
                            {
                                Point clickGoal = SnapToFreeCell(MapLocation, 3);
                                if (clickGoal != User.CurrentLocation)
                                {
                                    List<Node> clickPath = PathFinder.FindPath(User.CurrentLocation, clickGoal, BlockedByActorOnly);
                                    if (clickPath != null && clickPath.Count > 1)
                                    {
                                        CurrentPath = clickPath;
                                        AutoPath = true;
                                        IsLongDistanceMode = false;
                                        _pathBlockedTicks = 0;
                                        return;
                                    }
                                }
                            }

                            best = MouseDirectionBest(direction, 1);

                            if (best == direction)
                            {
                                if (direction != User.Direction)
                                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                                return;
                            }

                            direction = best;
                        }

                        if (GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction), 1, MagicType.None));
                        
                        return;
                    case MouseButtons.Right:

                        Mining = false;

                        // 新增：停止自动寻路（来自 ProcessInput2）
                        if (AutoPath)
                            AutoPath = false;

                        if (MapObject.MouseObject is PlayerObject && MapObject.MouseObject != MapObject.User && CEnvir.Ctrl) 
                            break;

                        if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip) 
                            break;
                        
                        int distanceToTarget = Functions.Distance(MapLocation, MapObject.User.CurrentLocation);
                        
                        // Shift+右键：只改变方向，不移动
                        if (CEnvir.Shift)
                        {
                            if (direction != User.Direction)
                                MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                            return;
                        }
                        
                        // 距离为1格时：走一格
                        if (distanceToTarget == 1)
                        {
                            if (!CanMove(direction, 1))
                            {
                                if (direction != User.Direction)
                                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                                return;
                            }
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction, 1), 1, MagicType.None));
                            return;
                        }
                        
                        // 其他情况：执行跑步
                        Run(direction);

                        return;
                }
            }

            if (Mining)
            {
                ClientUserItem weap = GameScene.Game.Equipment[(int)EquipmentSlot.Weapon];

                if (MapInfo.CanMine && weap != null && (weap.CurrentDurability > 0 || weap.Info.Durability == 0) && weap.Info.Effect == ItemEffect.PickAxe &&
                    MiningPoint.X >= 0 && MiningPoint.Y >= 0 && MiningPoint.X < Width && MiningPoint.Y < Height && Cells[MiningPoint.X, MiningPoint.Y].Flag &&
                    Functions.Distance(MiningPoint, MapObject.User.CurrentLocation) == 1  && User.Horse == HorseType.None)
                {
                    if (CEnvir.Now > User.AttackTime)
                        MapObject.User.AttemptAction(new ObjectAction(
                            MirAction.Mining,
                            Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MiningPoint),
                            MapObject.User.CurrentLocation,
                            false));
                }
                else
                {
                    Mining = false;
                }
            }

            // ！ 重要修复：先检查是否有 AutoPath，如果有则执行（不依赖 TargetObject）
            if (AutoPath)
            {
                AutoWalkPath();
                return;  // 执行完自动寻路后返回，不继续处理 TargetObject
            }

            if (MapObject.TargetObject == null || MapObject.TargetObject.Dead) return;

            if ((MapObject.TargetObject.Race == ObjectType.Player || !string.IsNullOrEmpty(MapObject.TargetObject.PetOwner)) 
                && (!CEnvir.Shift && !Config.免SHIFT)) 
                return;

            if (Functions.InRange(MapObject.TargetObject.CurrentLocation, MapObject.User.CurrentLocation, 1)) 
                return;

            direction = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation);

            if (!CanMove(direction, 1))
            {
                best = DirectionBest(direction, 1, MapObject.TargetObject.CurrentLocation);

                if (best != direction)
                {
                    direction = best;
                }
                // 如果 DirectionBest 也失败了，不要 return，让 Run() 方法用 FindWallBypass() 继续绕路
            }

            // 修改：向目标移动时使用跑步而不是走路
            if (GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                Run(direction, true);  // 启用绕墙逻辑，这样能左右晃绕过短墙

            // 新增：ForceAttack、DigEarth 和 AutoWalkPath（来自未知的 ProcessInput2）
            if (MapObject.TargetObject != null)
            {
                if (UpdateTarget < CEnvir.Now)
                {
                    UpdateTarget = CEnvir.Now.AddMilliseconds(200.0);
                    TargetLocation = MapObject.TargetObject.CurrentLocation;
                }
                if (ForceAttack(TargetLocation))
                    return;
            }

            DigEarth();
        }

        public void Run(MirDirection direction, bool bDetour = true)
        {
            int steps = 1;

            if (CEnvir.Now >= User.NextRunTime && User.BagWeight <= User.Stats[Stat.BagWeight] && User.WearWeight <= User.Stats[Stat.WearWeight])
            {
                steps++;
                if (User.Horse != HorseType.None)
                    steps++;
            }

            for (int i = 1; i <= steps; i++)
            {
                if (CanMove(direction, i)) continue;

                MirDirection best = direction;

                if (bDetour)
                {
                    // 骑马时的特殊处理：只有3步和1步，没有2步 
                    if (User.Horse != HorseType.None)
                    {
                        // 骑马时：如果3步不能走，直接走1步
                        if (i >= 3 && CanMove(direction, 3))
                        {
                            steps = 3;  // 保持3步
                            break;
                        }
                        else if (i >= 1 && CanMove(direction, 1))
                        {
                            steps = 1;  // 回退到1步
                            break;
                        }
                    }
                    else
                    {
                        // 非骑马时的原有逻辑：优先多步，再回退到少步
                        if (i >= 2 && CanMove(direction, 2))
                        {
                            steps = 4;
                            break;
                        }
                        else if (i >= 1 && CanMove(direction, 1))
                        {
                            steps = 1;
                            break;
                        }
                    }

                    // 跑不了才尝试45度逃脱
                    best = MouseDirectionBest(direction, 1);

                    // 如果45度还是挡住，尝试左右晃绕过短墙
                    if (best == direction)
                    {
                        best = FindWallBypass(direction);
                    }
                }

                if (best == direction)
                {
                    if (i == 1)
                    {
                        if (direction != User.Direction)
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                        return;
                    }

                    steps = i - 1;
                }
                else
                    steps = 1;

                direction = best;
                break;
            }

            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction, steps), steps, MagicType.None));
        }

        /// <summary>
        /// 绕过短墙：优先选择能移动的左右方向
        /// </summary>
        private MirDirection FindWallBypass(MirDirection frontDir)
        {
            MirDirection leftDir = Functions.ShiftDirection(frontDir, -1);    // 左转45度
            MirDirection rightDir = Functions.ShiftDirection(frontDir, 1);   // 右转45度

            // 交替尝试左右，如果能移动就返回（让下一帧继续判断前方）
            if (CanMove(leftDir, 1))
                return leftDir;

            if (CanMove(rightDir, 1))
                return rightDir;

            // 如果左右都挡住了，尝试更深的左右方向
            MirDirection farLeftDir = Functions.ShiftDirection(frontDir, -2);
            MirDirection farRightDir = Functions.ShiftDirection(frontDir, 2);

            if (CanMove(farLeftDir, 1))
                return farLeftDir;

            if (CanMove(farRightDir, 1))
                return farRightDir;

            // 都不行，返回原方向
            return frontDir;
        }

        public MirDirection MouseDirectionBest(MirDirection dir, int distance) //22.5 = 16
        {

            Point loc = Functions.Move(MapObject.User.CurrentLocation, dir, distance);

            if (loc.X >= 0 && loc.Y >= 0 && loc.X < Width && loc.Y < Height && !Cells[loc.X, loc.Y].Blocking()) return dir;
            

            PointF c = new PointF(OffSetX * CellWidth + CellWidth / 2F, OffSetY * CellHeight + CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = MouseLocation;
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            double ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (MouseLocation.X < c.X) angle = 360 - angle;

            MirDirection best = (MirDirection)(angle / 45F);

            if (best == dir)
                best = Functions.ShiftDirection(dir, 1);

            MirDirection next = Functions.ShiftDirection(dir, -((int)best - (int)dir));

            if (CanMove(best, distance))
                return best;

            if (CanMove(next, distance))
                return next;

            return dir;
        }
        public MirDirection DirectionBest(MirDirection dir, int distance, Point targetLocation) //22.5 = 16
        {
            Point loc = Functions.Move(MapObject.User.CurrentLocation, dir, distance);

            if (loc.X >= 0 && loc.Y >= 0 && loc.X < Width && loc.Y < Height && !Cells[loc.X, loc.Y].Blocking()) return dir;
            

            PointF c = new PointF(MapObject.OffSetX * MapObject.CellWidth + MapObject.CellWidth / 2F, MapObject.OffSetY * MapObject.CellHeight + MapObject.CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = new PointF((targetLocation.X - MapObject.User.CurrentLocation.X + MapObject.OffSetX) * MapObject.CellWidth + MapObject.CellWidth / 2F,
                (targetLocation.Y - MapObject.User.CurrentLocation.Y + MapObject.OffSetY) * MapObject.CellHeight + MapObject.CellHeight / 2F);
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            double ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (b.X < c.X) angle = 360 - angle;

            MirDirection best = (MirDirection)(angle / 45F);

            if (best == dir)
                best = Functions.ShiftDirection(dir, 1);

            MirDirection next = Functions.ShiftDirection(dir, -((int)best - (int)dir));

            if (CanMove(best, distance))
                return best;

            return CanMove(next, distance) ? next : dir;
        }

        public bool CanMove(MirDirection dir, int distance)
        {
            for (int i = 1; i <= distance; i++)
            {
                Point loc = Functions.Move(User.CurrentLocation, dir, i);

                if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y > Height) return false;

                if (Cells[loc.X, loc.Y].Blocking())
                    return false;
            }
            return true;
        }

        public MirDirection MouseDirection() //22.5 = 16
        {
            PointF p = new PointF(MouseLocation.X  / CellWidth, MouseLocation.Y / CellHeight);

            //If close proximity then co by co ords 
            if (Functions.InRange(new Point(OffSetX, OffSetY), Point.Truncate(p), 2))
                return Functions.DirectionFromPoint(new Point(OffSetX, OffSetY), Point.Truncate(p));

            PointF c = new PointF(OffSetX * CellWidth + CellWidth / 2F, OffSetY * CellHeight + CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = new PointF(MouseLocation.X, MouseLocation.Y);
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            float ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (MouseLocation.X < c.X) angle = 360 - angle;
            angle += 22.5F;
            if (angle > 360) angle -= 360;


            return (MirDirection)(angle / 45F);
        }

        public void AddObject(MapObject ob)
        {
            if (ob == null) return;

            Objects.Add(ob);
            ob.AddedToMap = true;

            if (ob.CurrentLocation.X >= 0 && ob.CurrentLocation.Y >= 0 && ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
                Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].AddObject(ob);

        }

        public void RemoveObject(MapObject ob)
        {
            if (ob == null) return;

            Objects.Remove(ob);
            ob.AddedToMap = false;

            // ！ ③ 修复：按对象自己登记的 CurrentCell 清格子。
            // 原版用 CurrentLocation 现算，对象位置刚变过就会清错格子，旧格子里留下幽灵引用；
            // 长时间挂同一张图时这些幽灵只增不减，Cell.Blocking()（CanMove、寻路邻居扩展都会线性扫描）
            // 越来越慢，直到整张图卡死，换图重建 Cells 才恢复。这里以 CurrentCell 为准，兜底才用坐标。
            Cell cell = ob.CurrentCell;
            if (cell != null)
            {
                cell.RemoveObject(ob);
            }
            else if (ob.CurrentLocation.X >= 0 && ob.CurrentLocation.Y >= 0 && ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
            {
                Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].RemoveObject(ob);
            }
        }

        public bool CanAttack(MapObject ob)
        {
            if (ob == null || ob == User || (ob is MonsterObject mon && mon.Dead)) return false;

            switch (ob.Race)
            {
                case ObjectType.Player:
                    break;
                case ObjectType.Monster:
                    MonsterObject mob = (MonsterObject) ob;

                    if (mob.MonsterInfo.AI < 0) return false;

                    break;
                default:
                    return false;
            }

            return !ob.Dead;
        }

        public void UpdateMapLocation()
        {
            if (User == null) return;


            GameScene.Game.MapControl.MapLocation = new Point((GameScene.Game.MapControl.MouseLocation.X - GameScene.Game.Location.X) / CellWidth - OffSetX + User.CurrentLocation.X,
                                                              (GameScene.Game.MapControl.MouseLocation.Y - GameScene.Game.Location.Y) / CellHeight - OffSetY + User.CurrentLocation.Y);
        }

        public bool HasTarget(Point loc)
        {
            if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y > Height) return false;

            Cell cell = Cells[loc.X, loc.Y];

            if (cell.Objects == null) return false;

            foreach (MapObject ob in cell.Objects)
                if (ob.Blocking) return true;

            return false;
        }
        public bool CanEnergyBlast(MirDirection direction)
        {
            return HasTarget(Functions.Move(MapObject.User.CurrentLocation, direction, 1));
        }

        public bool CanHalfMoon(MirDirection direction)
        {
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, -1)))) return true;
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, 1)))) return true;
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, 2)))) return true;

            return false;
        }

        public bool CanDestructiveBlow(MirDirection direction)
        {
            for (int i = 1; i < 8; i++)
                if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, i)))) return true;

            return false;
        }


        public bool ValidCell(Point location)
        {
            if (location.X < 0 || location.Y < 0 || location.X >= Width || location.Y >= Height) return false;

            return !Cells[location.X, location.Y].Flag;
        }
        public bool EmptyCell(Point loc)
        {
            return loc.X >= 0 && loc.Y >= 0 && loc.X < Width && loc.Y <= Height && !Cells[loc.X, loc.Y].Blocking();
        }

        /// <summary>
        /// 寻路专用可走判定：只看地形（Flag = 墙/水/不可站立），不看站在上面的怪和人。
        /// 为什么：内挂的目标点经常就是怪物密集区、怪物脚下，如果按 Blocking（含怪）算，
        /// 目标格永远不可达，FindPath 只能返回 null，角色就原地重算、反复徘徊。
        /// 实际迈步仍由 CanMove（含怪）把关，被怪挡住交给战斗逻辑处理。
        /// </summary>
        public bool EmptyCellForPath(Point loc)
        {
            if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y >= Height) return false;
            // 3.0.0.106-C05：本次进图内被服务端拒绝过的格，一律按不可走处理
            if (_serverBlocked != null && _serverBlockedW == Width && _serverBlockedH == Height
                && _serverBlocked[loc.X, loc.Y]) return false;
            return !Cells[loc.X, loc.Y].Flag;
        }

        /// <summary>地形可走，但当前格被怪/人占着（只挡一步，等它走开即可，不必重新算路）</summary>
        public bool BlockedByActorOnly(Point loc)
        {
            if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y >= Height) return false;
            Cell cell = Cells[loc.X, loc.Y];
            return !cell.Flag && cell.Blocking();
        }

        /// <summary>
        /// 3.0.0.106-C03：目标周围 8 格里地形可走的"攻击位"（返回复用缓冲，调用方不要长期持有）。
        /// </summary>
        private List<Point> CollectAttackSlots(Point target)
        {
            List<Point> slots = _attackSlots;
            slots.Clear();

            for (int d = 0; d < 8; d++)
            {
                Point p = Functions.Move(target, (MirDirection)d, 1);
                if (!EmptyCellForPath(p)) continue;
                slots.Add(p);
            }

            return slots;
        }

        /// <summary>3.0.0.106-C03：从当前位置能否真的走到目标的一个攻击位（选怪预筛，一次 A*）。</summary>
        private bool CanReachAttackSlot(MapObject target)
        {
            if (target == null || target.Dead) return false;
            if (Functions.Distance(User.CurrentLocation, target.CurrentLocation) <= 1) return true;

            List<Point> slots = CollectAttackSlots(target.CurrentLocation);
            if (slots.Count == 0) return false;

            bool reached;
            PathFinder.FindPathToAnyOf(User.CurrentLocation, slots, target.CurrentLocation, out reached);
            return reached;
        }

        /// <summary>3.0.0.106-C03：中心格不可走时，就近找一个可走格当终点（避免 A* 目标落在墙里）。</summary>
        private Point FindNearestWalkable(Point center, int maxR)
        {
            if (EmptyCellForPath(center)) return center;

            for (int r = 1; r <= maxR; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                        Point p = new Point(center.X + dx, center.Y + dy);
                        if (EmptyCellForPath(p)) return p;
                    }
                }
            }

            return center;
        }

        public ItemObject FindNearstItem()
        {
            int dis = 1000;
            ClientObjectData result = null;

            foreach (ClientObjectData ob in GameScene.Game.DataDictionary.Values)
            {
                if (GameScene.Game.MapControl.MapInfo == null) continue;
                if (ob.MapIndex != GameScene.Game.MapControl.MapInfo.Index) continue;
                if (ob.MonsterInfo != null) continue;
                if (ob.ItemInfo == null || !GameScene.Game.BigPatchBox.NeedPick(ob.ItemInfo)) continue;

                var dis0 = Functions.Distance(GameScene.Game.User.CurrentLocation, ob.Location);
                if (result != null && dis0 >= dis)
                    continue;

                result = ob;
                dis = dis0;
            }

            if (result == null) return null;

            return GameScene.Game.MapControl.Objects.FirstOrDefault(x => (int)x.ObjectID == result.ObjectID) as ItemObject;
        }
        public MapObject SelectMonsterTarget(MapObject currentTarget = null)
        {
            MapObject newTarget = null;
            int bestDistance = 100;

            foreach(var ob in Objects)
            {
                if (MapInfo == null || !(ob is MonsterObject mon)) continue;
                if (!string.IsNullOrEmpty(ob.PetOwner) || !GameScene.Game.CanAttackTarget(ob)) continue;
                if (IsPaceBlacklisted(ob.ObjectID)) continue;   // 3.0.0.62：够不到的怪先别选
                if (InWallZone(ob.CurrentLocation)) continue;   // 3.0.0.106-C12：隔断对面的怪不选
                if (currentTarget != null && ob == currentTarget) continue;

                if (Config.范围挂机 
                    && (mon.CurrentLocation.X < (int)(Config.范围挂机坐标.X - HangRadius) 
                    || mon.CurrentLocation.X > (int)(Config.范围挂机坐标.X + HangRadius) 
                    || mon.CurrentLocation.Y < (int)(Config.范围挂机坐标.Y - HangRadius) 
                    || mon.CurrentLocation.Y > (int)(Config.范围挂机坐标.Y + HangRadius)))
                    continue;

                // 3.0.0.106-C23：不选上下通道区域里的怪
                if (Config.挂机范围模式 > 0)
                {
                    GetHangYLimits(out int topY, out int bottomY);
                    if (mon.CurrentLocation.Y < topY || mon.CurrentLocation.Y > bottomY) continue;
                }

                int distance = Functions.Distance(User.CurrentLocation, mon.CurrentLocation);
                if (distance > 0 && distance < bestDistance)
                {
                    bestDistance = distance;
                    newTarget = ob;
                }
            }

            // ！ 修复：扩大挂机视野范围从9格增加到25格，避免频繁寻路
            if (bestDistance > 25)
                return null;

            // if (User.Class == MirClass.Assassin || User.Class == MirClass.Warrior)
            if (!Config.是否远战挂机)
            {
                MirDirection direction = Functions.DirectionFromPoint(newTarget.CurrentLocation, User.CurrentLocation);
                var distance = Functions.Distance(newTarget.CurrentLocation, User.CurrentLocation);
                Point target = Functions.Move(newTarget.CurrentLocation, direction, distance >= 2 ? 2 : 1);

                List<Node> path = GameScene.Game.MapControl.PathFinder.FindPath(MapObject.User.CurrentLocation, target);
                
                if (path == null || path.Count == 0 || (double)path.Count > bestDistance)
                    return null;

                path.Clear();
            }

            return newTarget;
        }

        public MapObject SelectMonster()
        {
            int num1 = 100;
            ClientObjectData minob = null;
            List<Node> nodeList = null;
            foreach (ClientObjectData clientObjectData in GameScene.Game.DataDictionary.Values)
            {
                int mapIndex = clientObjectData.MapIndex;
                int? index = GameScene.Game.MapControl?.MapInfo?.Index;
                int valueOrDefault = index.GetValueOrDefault();
                if (mapIndex == valueOrDefault & index.HasValue
                    && clientObjectData.ItemInfo == null
                    // ！ 注释：硬编码排除 MonsterInfo.Index==16（新手村非攻击性小动物，如鸡/鹿）
                    // 该怪物 AI>=0 但不应作为挂机目标，与下方 AI>=0 检查互补
                    && (clientObjectData.MonsterInfo != null && clientObjectData.MonsterInfo.Index != 16)
                    && !clientObjectData.Dead
                    && !IsPaceBlacklisted(clientObjectData.ObjectID)   // 3.0.0.62：够不到的怪先别选
                    && ((clientObjectData.MonsterInfo == null || !clientObjectData.Dead)
                    && string.IsNullOrEmpty(clientObjectData.PetOwner)
                    && (clientObjectData.MonsterInfo.AI >= 0 && clientObjectData.MapIndex == GameScene.Game.MapControl.MapInfo.Index)))
                {
                    if (Config.范围挂机)
                    {
                        // 3.0.0.106-C23：上下通道区里的怪不选
                        if (Config.挂机范围模式 > 0)
                        {
                            GetHangYLimits(out int limTop, out int limBottom);
                            if (clientObjectData.Location.Y < limTop || clientObjectData.Location.Y > limBottom) continue;
                        }

                        int x1 = clientObjectData.Location.X;
                        Point androidCoord = Config.范围挂机坐标;
                        int num2 = androidCoord.X - HangRadius;
                        int num3;

                        if (x1 >= num2)
                        {
                            int x2 = clientObjectData.Location.X;
                            androidCoord = Config.范围挂机坐标;
                            int num4 = androidCoord.X + HangRadius;
                            num3 = x2 > num4 ? 1 : 0;
                        }
                        else
                            num3 = 1;

                        if (num3 == 0)
                        {
                            int y1 = clientObjectData.Location.Y;
                            androidCoord = Config.范围挂机坐标;
                            int num4 = androidCoord.Y - HangRadius;
                            int num5;

                            if (y1 >= num4)
                            {
                                int y2 = clientObjectData.Location.Y;
                                androidCoord = Config.范围挂机坐标;
                                int num6 = androidCoord.Y + HangRadius;
                                num5 = y2 > num6 ? 1 : 0;
                            }
                            else
                                num5 = 1;

                            if (num5 != 0)
                                continue;
                        }
                        else
                            continue;
                    }
                    int num7 = Functions.Distance(GameScene.Game.User.CurrentLocation, clientObjectData.Location);

                    if (minob == null)
                    {
                        minob = clientObjectData;
                        num1 = num7;
                    }
                    else
                    {
                        if (num7 < num1)
                        {
                            num1 = num7;
                            minob = clientObjectData;
                        }
                        // ！ 注释（反编译残留）：此处对每个 9 格内怪物都 FindPath，nodeList 被反复覆盖，
                        // 最终保留的路径未必对应最近怪（num1/minob 才是最近怪）。逻辑混乱但功能可用，大改风险高，暂保留原行为
                        if ((User.Class == MirClass.Assassin || (uint)User.Class <= 0U) && Functions.InRange(clientObjectData.Location, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                        {
                            List<Node> path = PathFinder.FindPath(User.CurrentLocation, Functions.PointNearTarget(User.CurrentLocation, clientObjectData.Location, 1));

                            if (path != null && num7 + 25 >= path.Count)
                                nodeList = path;
                        }
                    }
                }
            }

            if (nodeList != null && nodeList.Count > 0)
            {
                CurrentPath = nodeList;
                AutoPath = true;
            }

            return Objects.FirstOrDefault<MapObject>((Func<MapObject, bool>)(x =>
            {
                int objectId1 = (int)x.ObjectID;
                uint? objectId2 = minob?.ObjectID;
                int valueOrDefault = (int)objectId2.GetValueOrDefault();
                return objectId1 == valueOrDefault & objectId2.HasValue;
            }));
        }
        public static bool CanAttackAction(MapObject target)
        {
            return target != null && !target.Dead && (target.Race == ObjectType.Monster && string.IsNullOrEmpty(target.PetOwner) || (CEnvir.Shift || Config.免SHIFT));
        }

        /// <summary>
        /// 3.0.0.106-C05：客户端地图说"能走"，服务端却不放行 —— 把这种格子学出来。
        /// 做法：每次自动寻路迈步前记下班点，1.2 秒后位置还停在原格、且不在移动动作里，
        /// 就认为这一步被服务端拒了；同一个落点被拒 2 次，本次进图内永久视为不可走。
        /// 于是一个"假可走"的断崖/阶梯格只骗得了两次，之后 A* 直接绕开，绕不开就判不可达弃选。
        /// </summary>
        private void UpdateMoveProbe()
        {
            // 切图：本地学到的地形只对当时那张图有效，换图必须清空
            int mapIndex = MapInfo != null ? MapInfo.Index : -1;
            if (mapIndex != _lastMapIndex)
            {
                _lastMapIndex = mapIndex;
                _serverBlocked = null;
                _serverBlockedW = 0;
                _serverBlockedH = 0;
                _moveFailCount.Clear();
                _moveProbeTime = DateTime.MinValue;
                _selfStuckStreak = 0;
                _selfStuckSince = DateTime.MinValue;
                _selfStuckAnchor = Point.Empty;
            }

            if (_moveProbeTime == DateTime.MinValue || User == null) return;
            if ((CEnvir.Now - _moveProbeTime).TotalMilliseconds < 1200) return;

            Point from = _moveProbeFrom;
            Point to = _moveProbeTo;
            _moveProbeTime = DateTime.MinValue;

            if (User.CurrentLocation != from) return;          // 走成了
            // 3.0.0.106-C07：不再用 CurrentAction == Moving 豁免。
            // 被服务端拒绝时客户端本地仍会摆出移动动作，1.2 秒窗口几乎每次都撞在 Moving 上，
            // 于是"客户端可走、服务端不放行"一格都学不到（C05/C06 实机一条地形校验都没出）。
            // 判定只看位置：1.2 秒后还站在起点，就是没走成。

            long key = ((long)to.X << 20) | (uint)to.Y;
            int n;
            _moveFailCount.TryGetValue(key, out n);
            n++;
            _moveFailCount[key] = n;
            // 3.0.0.106-C07：由"2 次"降到"1 次"。
            // 2 次设计是怕人多挤住误判，但实际这张图上被弹回一次就绝不会再成功，
            // 而等第二次要多花一整轮（十几秒），学不完一圈就又被判徘徊了。
            if (n < 1) return;

            _moveFailCount[key] = 0;

            if (_serverBlocked == null || _serverBlockedW != Width || _serverBlockedH != Height)
            {
                _serverBlockedW = Width;
                _serverBlockedH = Height;
                _serverBlocked = new bool[Width, Height];
            }

            if (to.X < 0 || to.Y < 0 || to.X >= Width || to.Y >= Height) return;
            if (_serverBlocked[to.X, to.Y]) return;

            _serverBlocked[to.X, to.Y] = true;
            Diag.HangForce($"地形校验：{to} 客户端可走但服务端不放行，本次进图内按不可走处理 图={mapIndex} 位置={from}");
        }

        /// <summary>
        /// 3.0.0.106-C05：自身卡点兜底。
        /// 不管目标换成谁，只要角色 6 秒没挪出 3x3 范围、又没在贴身打怪，就判定被困住：
        /// 放弃当前目标 + 拉黑，连续两次则主动找一个 15~30 格外的可走点走开。
        /// 这是"对面一群怪轮流被选中、角色一直原地徘徊"的最终止损。
        /// </summary>
        private void WatchSelfStuck()
        {
            if (User == null) return;

            DateTime now = CEnvir.Now;

            if (_selfStuckSince == DateTime.MinValue)
            {
                _selfStuckSince = now;
                _selfStuckAnchor = User.CurrentLocation;
                _selfStuckStreak = 0;
                return;
            }

            if (Functions.Distance(_selfStuckAnchor, User.CurrentLocation) > 2)
            {
                _selfStuckSince = now;
                _selfStuckAnchor = User.CurrentLocation;
                _selfStuckStreak = 0;
                return;
            }

            if ((now - _selfStuckSince).TotalSeconds < STUCK_NO_MOVE_SECONDS) return;

            _selfStuckSince = now;
            _selfStuckAnchor = User.CurrentLocation;

            MapObject t = GameScene.Game?.TargetObject;
            int dist = (t == null) ? -1 : Functions.Distance(User.CurrentLocation, t.CurrentLocation);

            // 3.0.0.175-C115：没有战斗目标、也没有寻路任务时，站着不动是"待机"，不是卡死。
            // 以前这里一律往下判卡，于是"附近暂时没怪"的空当里每 6 秒被判一次卡点、
            // 区域放弃、主动走开 6~12 格，走开后又没目标再被判卡再走开 ——
            // 这就是用户看到的"挂机在几十步范围内来回打转"（12-08 hanglog 里
            // 大量 目标=null 距离=-1 路径=0 自动=False 的自身卡点就是它）。
            if (t == null && !AutoPath && (CurrentPath == null || CurrentPath.Count == 0))
            {
                _selfStuckStreak = 0;
                return;
            }

            // 贴身打怪时不动是正常的
            // 3.0.0.175-C118：法师/道士会站在射程里原地施法，6 秒不挪动是正常输出，不能判成卡点。
            // 以前只豁免 dist<=1 的贴身平砍，于是远程施法每 6 秒被判一次卡，
            // _areaFailCount 攒满就触发「区域放弃 → 主动走开 6~30 格 → 再走回来」，
            // 这正是挂机"老在一小块地方来回逛"的直接来源（12-09 hanglog 里大量 动作=Spell 距离 7~9 的自身卡点）。
            if (t != null && !t.Dead
                && (dist <= 1
                    || User.CurrentAction == MirAction.Spell
                    || User.CurrentAction == MirAction.RangeAttack))
            {
                _selfStuckStreak = 0;
                return;
            }

            _selfStuckStreak++;
            _areaFailCount++;
            // 3.0.0.106-C08b：把"为什么不动"一并打出来，避免下次只能靠猜。
            // 路径/动作/帧/毒 四项足以区分：没路可走、走不动、被定身、被人占格。
            Diag.HangForce($"自身卡点：{STUCK_NO_MOVE_SECONDS:F0}s 没挪出 3x3 位置={User.CurrentLocation} 目标={(t == null ? "null" : t.Name + "@" + t.CurrentLocation)} 距离={dist} 连续={_selfStuckStreak} 区域失败={_areaFailCount} 路径={(CurrentPath == null ? 0 : CurrentPath.Count)} 自动={AutoPath} 动作={User.CurrentAction} 帧={GameScene.Game.MoveFrame} 毒={(int)User.Poison} 马={(int)User.Horse}");

            if (t != null)
                _paceBlacklist[t.ObjectID] = now.AddSeconds(PACE_BLACKLIST_SECONDS);

            GameScene.Game.TargetObject = null;
            GameScene.Game.MagicObject = null;
            AutoPath = false;
            CurrentPath = null;
            IsLongDistanceMode = false;
            PathFinderTime = DateTime.MinValue;
            _lastAutoStateChangeTime = DateTime.MinValue;
            _paceWatchId = 0;
            _paceBestDist = int.MaxValue;
            _paceBestTime = DateTime.MinValue;
            // 3.0.0.106-C06：故意不再清 _approachFailCount。
            // C05 在这里清零，把 AndroidProcess 的"攻击位不可达 2 次即拉黑"永远打断在 1，
            // 于是每 6 秒清一次目标、重选、再卡，形成无限循环（用户看到的"一直徘徊"）。
            _pathBlockedTicks = 0;

            // 走开不由"卡点次数"单独决定，交给区域级累计（见 TryLeaveArea）
            // 3.0.0.106-C07：先盲走。这张图的病根是"客户端判可走、服务端不让过"，
            // A* 在这类格子上给出的"可达"本身就是假的，用它找走开点会从一片死区走进另一片。
            if (_selfStuckStreak >= 2 && TryBlindEscape(_selfStuckStreak))
            {
                _selfStuckStreak = 0;
                return;
            }

            TryLeaveArea(now, "自身卡点");
        }

        /// <summary>
        /// 3.0.0.106-C07：不用寻路的物理脱困。
        /// 只做一件事——在当前格周围找一个客户端认为可走的相邻格，真的迈一步出去。
        /// 每 6~12 秒能挪一格，任何封锁区都会在几十秒内被趟开；
        /// 走失败的落点由 UpdateMoveProbe 记进 _serverBlocked，下一轮就换方向。
        /// </summary>
        private bool TryBlindEscape(int salt)
        {
            if (User == null || GameScene.Game == null) return false;
            if (!GameScene.Game.MoveFrame) return false;

            int start = salt & 7;

            for (int i = 0; i < 8; i++)
            {
                MirDirection dir = (MirDirection)((start + i) & 7);
                Point next = Functions.Move(User.CurrentLocation, dir, 1);

                if (next.X < 0 || next.Y < 0 || next.X >= Width || next.Y >= Height) continue;
                if (!EmptyCellForPath(next)) continue;
                if (!CanMove(dir, 1)) continue;

                User.AttemptAction(new ObjectAction(MirAction.Moving, dir, next, new object[2]
                {
                    1,
                    MagicType.None
                }));

                Diag.HangForce($"自身卡点：盲走脱困 {User.CurrentLocation} → {next} 方向={dir} 图={MapInfo?.Index}");
                return true;
            }

            Diag.HangForce($"自身卡点：盲走脱困失败，8 个方向均不可走 位置={User.CurrentLocation} 图={MapInfo?.Index}");
            return false;
        }

        /// <summary>
        /// 3.0.0.106-C06：区域级放弃。
        /// 隔断对面有一群怪时，单只拉黑没用 —— 换一只还是打不到，30 秒后黑名单过期又从头来。
        /// 只要"这片打不到"累计到 4 次（约 15~25 秒），就判定整片放弃，主动走开。
        /// 走开距离先用 6~12 格：太远的路（C05 用的 15~30 格，实测 A* 给出 77~115 步）
        /// 走过去要半分钟，途中又会被徘徊/卡点判定打断，等于永远在赶路。
        /// </summary>
        private void TryLeaveArea(DateTime now, string reason)
        {
            if (_areaFailCount < 4) return;

            _areaFailCount = 0;
            _selfStuckStreak = 0;

            int[] mins = { 6, 12, 20 };
            int[] maxs = { 12, 20, 30 };

            for (int i = 0; i < mins.Length; i++)
            {
                Point far = GenerateValidLongDistanceTarget(mins[i], maxs[i], 6);
                if (far == User.CurrentLocation) continue;

                List<Node> path = PathFinder.FindPath(User.CurrentLocation, far);
                if (path == null || path.Count < 2) continue;
                if (path[path.Count - 1].Location != far) continue;   // 只接受真能走到的点
                // 3.0.0.106-C12：离场点也必须"够近"。
                // 23:11~23:12 日志实证：隔断区里挑出来的离场点要绕 47~58 步，
                // 而 6 秒就判一次自身卡点，这条路永远走不完 —— 每轮都是"设 50 步 → 判卡 → 再设 50 步"。
                // 超过 20 步的点一律不要，宁可退回盲走，让角色贴着墙一格一格挪出来。
                if (path.Count - 1 > 20)
                {
                    Diag.HangForce($"离场点过远：{far} 需绕 {path.Count - 1} 步，跳过 位置={User.CurrentLocation} 图={MapInfo?.Index}");
                    continue;
                }

                CurrentPath = path;
                AutoPath = true;
                IsLongDistanceMode = true;
                PathFinderTime = now.AddSeconds(2.0);
                // 3.0.0.106-C08b：给"离开"一个 3 秒的不可打断窗口。
                // 怪堆里 1 格内几乎总有怪，ProcessInput 的近身优先会把刚设好的离开路径立刻清掉，
                // 角色于是钉在原地、每 6 秒判一次卡点、再离开、再被清 —— 22:42 那段就是这个死循环。
                // 3.0.0.106-C12：只延长不缩短 —— 隔断区登记已经给了 8 秒，这里别再砍回 3 秒
                if (now.AddSeconds(3.0) > _forceLeaveUntil) _forceLeaveUntil = now.AddSeconds(3.0);
                Diag.HangForce($"区域放弃（{reason}）：主动离开 → {far} 步数={path.Count - 1} 位置={User.CurrentLocation} 图={MapInfo?.Index}");
                return;
            }

            // 3.0.0.106-C07：连"远处可达点"都找不到，说明这片被假路围死了 —— 退回物理盲走
            _forceLeaveUntil = now.AddSeconds(2.0);
            Diag.HangForce($"区域放弃（{reason}）：附近 6~30 格找不到可走到的点，改盲走 位置={User.CurrentLocation} 图={MapInfo?.Index}");
            TryBlindEscape(reason.Length);
        }

        // ！ 新增：统一的AutoPath清除入口
        // 用于在以下情况清除pathfinding：
        // 1. 接近目标怪物1格时
        // 2. 进入战斗时
        // 3. 长距离寻路中检测到怪物进入范围时
        private void ClearAutoPathIfNeeded()
        {
            if (!_shouldClearAutoPath)
                return;

            _shouldClearAutoPath = false;
            AutoPath = false;
            if (CurrentPath != null)
            {
                CurrentPath.Clear();
                CurrentPath = null;
            }
        }

        // ！ 新增（3.0.0.62）：目标是否在"够不到黑名单"里
        private bool IsPaceBlacklisted(uint objectId)
        {
            if (_paceBlacklist.Count == 0)
                return false;

            DateTime until;
            if (!_paceBlacklist.TryGetValue(objectId, out until))
                return false;

            if (CEnvir.Now >= until)
            {
                _paceBlacklist.Remove(objectId);
                return false;
            }

            return true;
        }

        // 3.0.0.106-C12：隔断区（墙对面）判定与登记
        private bool InWallZone(Point p)
        {
            if (_wallZones.Count == 0)
                return false;

            DateTime now = CEnvir.Now;
            bool found = false;

            for (int i = _wallZones.Count - 1; i >= 0; i--)
            {
                if (now >= _wallZones[i].Value)
                {
                    _wallZones.RemoveAt(i);   // 过期自然失活
                    continue;
                }

                Point c = _wallZones[i].Key;
                if (Math.Abs(p.X - c.X) <= 8 && Math.Abs(p.Y - c.Y) <= 8)
                    found = true;
            }

            return found;
        }

        private void RegisterWallZone(Point a, Point b, string reason, int steps)
        {
            DateTime now = CEnvir.Now;
            Point mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);

            // 同一片别重复登记，否则列表会无限膨胀
            foreach (KeyValuePair<Point, DateTime> pair in _wallZones)
            {
                if (Math.Abs(pair.Key.X - mid.X) <= 6 && Math.Abs(pair.Key.Y - mid.Y) <= 6)
                    return;
            }

            _wallZones.Add(new KeyValuePair<Point, DateTime>(mid, now.AddSeconds(120.0)));

            // 3.0.0.106-C12：登记瞬间强制离场，并把不可打断窗口拉长到 8 秒。
            // 光把怪拉黑不够 —— C08b 的 3 秒窗口刚过，近身优先又会把离开路径清掉，
            // 角色退回墙根继续选下一只墙对面的怪。
            _forceLeaveUntil = now.AddSeconds(8.0);

            if (now >= _wallZoneLogTime)
            {
                _wallZoneLogTime = now.AddSeconds(2.0);
                Diag.HangForce($"隔断区登记：中心={mid} 半径=8 锁 120s 直线={Functions.Distance(a, b)} 需绕={steps} 原因={reason} 累计={_wallZones.Count} 位置={a}");
            }
        }
        // 目标 8 秒内从未更近（且还没贴身），就认为隔墙/被围/够不到：
        // 拉黑 30 秒、清掉目标与寻路，交给挂机主循环重新选怪，避免无限贴着同一处蹭。
        private void WatchTargetPace()
        {
            DateTime now = CEnvir.Now;

            // 黑名单到期清理，避免长挂后字典变脏
            if (now >= _paceBlacklistCleanTime)
            {
                _paceBlacklistCleanTime = now.AddSeconds(10.0);

                if (_paceBlacklist.Count > 0)
                {
                    List<uint> expired = null;

                    foreach (KeyValuePair<uint, DateTime> pair in _paceBlacklist)
                    {
                        if (now < pair.Value) continue;
                        if (expired == null) expired = new List<uint>();
                        expired.Add(pair.Key);
                    }

                    if (expired != null)
                        foreach (uint id in expired)
                            _paceBlacklist.Remove(id);
                }

                // 3.0.0.106-C09：永久拉黑（DateTime.MaxValue）不按时间解，只按"怪自己走开"解。
                if (_permaPos.Count > 0)
                {
                    List<uint> released = null;

                    foreach (KeyValuePair<uint, Point> pair in _permaPos)
                    {
                        MapObject ob = null;

                        foreach (MapObject o in Objects)
                        {
                            if (o == null || o.ObjectID != pair.Key) continue;
                            ob = o;
                            break;
                        }

                        // 怪不在了，或者自己挪了 3 格以上 —— 位置变了就不再算"够不到"
                        if (ob == null || ob.Dead || Functions.Distance(ob.CurrentLocation, pair.Value) >= 3)
                        {
                            if (released == null) released = new List<uint>();
                            released.Add(pair.Key);
                        }
                    }

                    if (released != null)
                    {
                        foreach (uint id in released)
                        {
                            _permaPos.Remove(id);
                            _paceBlacklist.Remove(id);
                        }

                        Diag.Hang($"永久拉黑解除 {released.Count} 只（怪已走开或消失） 剩余永久={_permaPos.Count} 位置={User.CurrentLocation} 图={MapInfo?.Index}");
                    }
                }

                // 保护：黑名单里堆了 12 只以上，说明这片根本打不到，再拉下去就会站着不动。
                // 清空重来一轮 —— 宁可多试两次，也不要彻底停摆。
                if (_paceBlacklist.Count > 12)
                {
                    Diag.HangForce($"黑名单过多（{_paceBlacklist.Count} 只），清空重试 位置={User.CurrentLocation} 图={MapInfo?.Index}");
                    _paceBlacklist.Clear();
                    _permaPos.Clear();
                    _targetLockId = 0;
                    _targetLockTime = DateTime.MinValue;
                }
            }

            MapObject target = GameScene.Game?.TargetObject;

            if (target == null || target.Dead)
            {
                _paceWatchId = 0;
                _paceBestDist = int.MaxValue;
                _paceBestTime = DateTime.MinValue;
                return;
            }

            int distance = Functions.Distance(User.CurrentLocation, target.CurrentLocation);

            // 3.0.0.106-C09：最硬的一条兜底 —— 锁定这只怪满 6 秒还没进到 1 格，直接永久拉黑。
            // 不看"距离开没缩小"、不看"是不是正在绕路"，因为怪堆里角色经常连路都没有、原地不动，
            // 而那些判定都会被放过，最后变成耗在原地。这里只认时间。
            if (_targetLockId != target.ObjectID)
            {
                _targetLockId = target.ObjectID;
                _targetLockTime = now;
            }
            else if (distance > 1
                && (User.CurrentAction == MirAction.Spell
                    || User.CurrentAction == MirAction.RangeAttack
                    || User.CurrentAction == MirAction.Attack))
            {
                // 3.0.0.175-C118：正在出招就说明已经在攻击位（远程/道士根本不会走到 1 格），
                // 刷新锁定计时，别把他们正在打的目标按"6 秒没进 1 格"永久拉黑。
                _targetLockTime = now;
            }
            else if (distance > 1 && (now - _targetLockTime).TotalSeconds >= TARGET_ATTACK_TIMEOUT)
            {
                _paceCount++;
                _paceBlacklist[target.ObjectID] = DateTime.MaxValue;
                _permaPos[target.ObjectID] = target.CurrentLocation;

                Diag.HangForce($"攻击超时：目标 {target.Name}@{target.CurrentLocation} 锁定 {TARGET_ATTACK_TIMEOUT:F0}s 仍未进入 1 格（当前 {distance} 格），永久拉黑 位置={User.CurrentLocation} 路径={(CurrentPath == null ? 0 : CurrentPath.Count)} 自动={AutoPath} 区域失败={_areaFailCount} 图={MapInfo?.Index}");

                GameScene.Game.TargetObject = null;
                GameScene.Game.MagicObject = null;

                _targetLockId = 0;
                _targetLockTime = DateTime.MinValue;
                _paceWatchId = 0;
                _paceBestDist = int.MaxValue;
                _paceBestTime = DateTime.MinValue;
                _paceExtension = 0;

                AutoPath = false;
                CurrentPath = null;
                IsLongDistanceMode = false;
                PathFinderTime = DateTime.MinValue;
                _lastAutoStateChangeTime = DateTime.MinValue;
                _pathBlockedTicks = 0;
                return;
            }

            if (target.ObjectID != _paceWatchId)
            {
                _paceWatchId = target.ObjectID;
                _paceBestDist = distance;
                _paceBestTime = now;
                _paceExtension = 0;

                // 3.0.0.106-C10：同一只怪被反复选中（换走又被选回来）也是徘徊的一种。
                // 隔岸两只怪最容易出现：打不到 A 就换 B，B 也打不到又换回 A，来回三次以上。
                int sel;
                if (!_selectCount.TryGetValue(target.ObjectID, out sel)) sel = 0;
                sel++;
                _selectCount[target.ObjectID] = sel;

                if (distance <= 1)
                {
                    // 一选中就能贴身，之前那份计数作废
                    _selectCount.Remove(target.ObjectID);
                }
                else if (sel >= TARGET_SELECT_LIMIT)
                {
                    _paceCount++;
                    _selectCount.Remove(target.ObjectID);
                    _paceBlacklist[target.ObjectID] = DateTime.MaxValue;
                    _permaPos[target.ObjectID] = target.CurrentLocation;

                    Diag.HangForce($"反复选中：目标 {target.Name}@{target.CurrentLocation} 第 {sel} 次被选中仍未打到（当前 {distance} 格），永久拉黑 位置={User.CurrentLocation} 图={MapInfo?.Index}");

                    GameScene.Game.TargetObject = null;
                    GameScene.Game.MagicObject = null;

                    _targetLockId = 0;
                    _targetLockTime = DateTime.MinValue;
                    _paceWatchId = 0;
                    _paceBestDist = int.MaxValue;
                    _paceBestTime = DateTime.MinValue;

                    AutoPath = false;
                    CurrentPath = null;
                    IsLongDistanceMode = false;
                    PathFinderTime = DateTime.MinValue;
                    _lastAutoStateChangeTime = DateTime.MinValue;
                }

                return;
            }

            // 贴身就能打，不存在"接近不了"的问题
            if (distance <= 1)
            {
                _paceBestDist = distance;
                _paceBestTime = now;
                _paceExtension = 0;
                return;
            }

            if (distance < _paceBestDist)
            {
                _paceBestDist = distance;
                _paceBestTime = now;
                _paceExtension = 0;
                return;
            }

            // 3.0.0.175-C118：正在平砍/远程攻击/施法时，距离本来就不会变小（人站着输出），
            // 按"5 秒没更近"判徘徊会把正在打的目标拉黑，于是每 5 秒换一个目标、来回蹭。
            // 这一步只刷新计时，不判徘徊；等动作回到 Standing/Moving 再正常计时。
            if (!target.Dead
                && (User.CurrentAction == MirAction.Attack
                    || User.CurrentAction == MirAction.RangeAttack
                    || User.CurrentAction == MirAction.Spell))
            {
                _paceBestTime = now;
                return;
            }

            if ((now - _paceBestTime).TotalSeconds < PACE_NO_PROGRESS_SECONDS)
                return;

            // 3.0.0.106-C08：正在走一条"通往该目标"的绕路时，不要按直线距离判徘徊。
            // 鬼灵村(ID9_00) x=343 有一堵 y=207~216 的竖墙：角色在墙左、怪在墙右，
            // 直线 3 格，实际得往上绕到 y≈196 再横穿下来，30 多步。前 14 步距离一路上涨，
            // 5 秒的"没接近"必然误杀 —— 每次刚起步就被拉黑换目标，这才是用户看到的徘徊。
            // 这里用剩余步数估所需时间，走完之前不拉黑；最多放宽 2 次，避免路径被弹回时无限等。
            if (_paceExtension < 2 && AutoPath && CurrentPath != null && CurrentPath.Count > 1)
            {
                Point pathEnd = CurrentPath[CurrentPath.Count - 1].Location;

                if (Functions.Distance(pathEnd, target.CurrentLocation) <= 2)
                {
                    double need = (CurrentPath.Count - 1) * 0.75 + 2.0;

                    if ((now - _paceBestTime).TotalSeconds < need)
                    {
                        _paceExtension++;
                        _paceBestTime = now;
                        return;
                    }
                }
            }

            _paceCount++;
            _paceBlacklist[target.ObjectID] = now.AddSeconds(PACE_BLACKLIST_SECONDS);

            Diag.Hang($"徘徊：目标 {target.Name}@{target.CurrentLocation} {PACE_NO_PROGRESS_SECONDS:F0}s 未能接近（最近 {_paceBestDist} 格，当前 {distance} 格），拉黑 {PACE_BLACKLIST_SECONDS:F0}s 重选 位置={User.CurrentLocation} 图={MapInfo?.Index}");

            GameScene.Game.TargetObject = null;
            GameScene.Game.MagicObject = null;

            _paceWatchId = 0;
            _paceBestDist = int.MaxValue;
            _paceBestTime = DateTime.MinValue;
            _paceExtension = 0;

            AutoPath = false;
            CurrentPath = null;
            IsLongDistanceMode = false;
            PathFinderTime = DateTime.MinValue;
            _lastAutoStateChangeTime = DateTime.MinValue;
        }

        // ！ 新增：后台常驻位置追踪和卡住状态判断
        private void UpdateCharacterStuckState()
        {
            double timeSinceLastRecord = CEnvir.Now.Subtract(_lastPositionRecordTime).TotalSeconds;
            
            if (timeSinceLastRecord >= POSITION_RECORD_INTERVAL)
            {
                // 数组右移（丢弃最老的位置）
                _positionHistory[2] = _positionHistory[1];
                _positionHistory[1] = _positionHistory[0];
                _positionHistory[0] = User.CurrentLocation;
                _lastPositionRecordTime = CEnvir.Now;
                
                // 判断当前状态
                // 如果当前位置和前两个位置都相同，则为 Standing
                if (_positionHistory[0] == _positionHistory[1] && _positionHistory[1] == _positionHistory[2])
                {
                    _currentCharacterState = CharacterStuckState.Standing;
                }
                // 如果三个位置都在1格以内（距离 <= 1），则为 Stuck
                else if (Functions.Distance(_positionHistory[0], _positionHistory[1]) <= 1 &&
                         Functions.Distance(_positionHistory[1], _positionHistory[2]) <= 1)
                {
                    _currentCharacterState = CharacterStuckState.Stuck;
                }
                // 否则正常移动
                else
                {
                    _currentCharacterState = CharacterStuckState.Moving;
                }
                
                // ！ 每秒同时检查：是否有近身怪物需要优先攻击
                CheckAndPrioritizeNearbyMonster();
            }
        }
        
        /// <summary>
        /// ！ 新增：检查是否有更近的怪物需要优先攻击
        /// 逻辑：总是选择距离最近的怪物，每秒判断一次
        /// 如果当前目标距离为0（重叠），自动选择下一个最近的目标
        /// </summary>
        private void CheckAndPrioritizeNearbyMonster()
        {
            if (!Config.开始挂机)
                return;
            
            // 检查当前目标是否与玩家重叠（距离为0）
            if (GameScene.Game.TargetObject != null && !GameScene.Game.TargetObject.Dead)
            {
                int currentDistance = Functions.Distance(User.CurrentLocation, GameScene.Game.TargetObject.CurrentLocation);
                
                // 如果当前目标距离为0，清除目标以便选择新目标
                if (currentDistance == 0)
                {
                    GameScene.Game.TargetObject = null;
                }
            }
            
            // 查找最近的怪物（排除距离为0的怪物）
            MapObject nearestMonster = null;
            int nearestDistance = int.MaxValue;
            
            foreach (MapObject obj in Objects)
            {
                if (obj == null || obj.Dead || obj == User) continue;
                if (obj.Race != ObjectType.Monster || !string.IsNullOrEmpty(obj.PetOwner)) continue;
                // ！ 修复：跳过 AI<0 的不可攻击怪，与 SelectMonster 的 CanAttackTarget 标准一致
                if (((MonsterObject)obj).MonsterInfo.AI < 0) continue;
                if (IsPaceBlacklisted(obj.ObjectID)) continue;   // 3.0.0.62：够不到的怪先别选

                int distance = Functions.Distance(User.CurrentLocation, obj.CurrentLocation);
                
                // 只选择距离大于0的怪物（避免重叠的怪物）
                if (distance >= 1 && distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestMonster = obj;
                }
            }
            
            // 如果找到怪物，检查是否需要切换目标
            if (nearestMonster != null && nearestDistance <= SHORT_DISTANCE_DETECTION_RANGE)
            {
                MapObject current = GameScene.Game.TargetObject;

                // ！ 修复（3.0.0.61）：目标粘滞。
                // 原版每秒都切到"更近的怪"，两只怪距离相同时会在它们之间来回切，
                // 角色于是朝 A 走一步、再朝 B 走一步，原地打转。
                // 现在只有当前目标失效，或新怪明显更近（至少近 2 格）才换。
                bool currentInvalid = current == null || current.Dead
                    || Functions.Distance(User.CurrentLocation, current.CurrentLocation) > SHORT_DISTANCE_DETECTION_RANGE;
                bool clearlyCloser = current != null
                    && nearestDistance + 1 < Functions.Distance(User.CurrentLocation, current.CurrentLocation);

                if (currentInvalid || clearlyCloser)
                    GameScene.Game.TargetObject = PickReachableMonster(current, nearestMonster);
            }
        }

        /// <summary>
        /// 3.0.0.106-C03：换目标时先验证"能不能走到它的攻击位"。
        /// 墙对面/对岸的怪按距离往往最近，原来必被选中，走过去到不了又反复重选 → 来回徘徊。
        /// 最近那只不可达就拉黑，再退而验证第二、第三近的。
        /// </summary>
        private MapObject PickReachableMonster(MapObject current, MapObject nearest)
        {
            if (nearest == null) return current;

            if (CanReachAttackSlot(nearest))
                return nearest;

            // 够不到：拉黑 20 秒，避免每秒对同一只怪重复跑 A*
            _paceBlacklist[nearest.ObjectID] = CEnvir.Now.AddSeconds(PACE_BLACKLIST_SECONDS);
            Diag.Hang($"选怪：{nearest.Name}@{nearest.CurrentLocation} 攻击位不可达，跳过 位置={User.CurrentLocation}");

            MapObject second = null, third = null;
            int d2 = int.MaxValue, d3 = int.MaxValue;

            foreach (MapObject obj in Objects)
            {
                if (obj == null || obj.Dead || obj == User) continue;
                if (obj.Race != ObjectType.Monster || !string.IsNullOrEmpty(obj.PetOwner)) continue;
                if (((MonsterObject)obj).MonsterInfo.AI < 0) continue;
                if (IsPaceBlacklisted(obj.ObjectID)) continue;
                if (obj == nearest) continue;

                int d = Functions.Distance(User.CurrentLocation, obj.CurrentLocation);
                if (d < 1 || d > SHORT_DISTANCE_DETECTION_RANGE) continue;

                if (d < d2) { third = second; d3 = d2; second = obj; d2 = d; }
                else if (d < d3) { third = obj; d3 = d; }
            }

            if (second != null && CanReachAttackSlot(second)) return second;
            if (third != null && CanReachAttackSlot(third)) return third;

            return current;   // 都不行：保留原目标，交给徘徊检测兜底
        }

        // ！ 新增：计算怪物密度最高的区域，用于智能寻路
        /// <summary>
        /// 尝试生成一个有效的长距离寻路目标点
        /// 采用逐步扩大范围搜索的策略，确保目标点是可以到达的
        /// </summary>
        private Point GenerateValidLongDistanceTarget(int minDistance = 20, int maxDistance = 40, int maxAttempts = 5)
        {
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                int distance = CEnvir.Random.Next(minDistance, maxDistance);
                MirDirection dir = (MirDirection)CEnvir.Random.Next(8);
                
                Point targetPoint = Functions.Move(User.CurrentLocation, dir, distance);
                
                // 检查目标点是否在地图范围内
                if (targetPoint.X < 0 || targetPoint.Y < 0 || targetPoint.X >= Width || targetPoint.Y >= Height)
                    continue;

                // 地形本身不可站立（墙/水）就直接换方向，别拿一个必然走不到的点去算路
                if (!EmptyCellForPath(targetPoint))
                    continue;
                
                // 检查该点是否可以通过寻路到达
                List<Node> testPath = PathFinder.FindPath(User.CurrentLocation, targetPoint);
                if (testPath != null && testPath.Count > 0
                    && testPath[testPath.Count - 1].Location == targetPoint)
                {
                    return targetPoint; // 找到有效目标
                }
            }
            
            // 如果多次尝试都失败，返回当前位置附近的点（会直接返回不设置 AutoPath）
            return User.CurrentLocation;
        }

        /// <summary>
        /// 3.0.0.61：把目标点吸附到最近的"地形可站立"格。
        /// 密集区算出来的 5x5 格中心经常正好压在墙/水/石头上，用它当寻路终点必然走不到，
        /// 角色就一直在原地重算。吸附之后路径才是完整的。
        /// </summary>
        private Point SnapToWalkable(Point p, int maxRadius)
        {
            if (EmptyCellForPath(p)) return p;

            for (int r = 1; r <= maxRadius; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;

                        Point q = new Point(p.X + dx, p.Y + dy);
                        if (EmptyCellForPath(q)) return q;
                    }
                }
            }

            return p;
        }

        /// <summary>
        /// 点地寻路用：吸附到最近一个"地形可走且当前没人/怪站住"的格子。
        /// 点到的格子可能正好是墙，也可能正好站着一只怪，直接当终点会永远走不进去。
        /// </summary>
        private Point SnapToFreeCell(Point p, int maxRadius)
        {
            if (EmptyCellForPath(p) && !BlockedByActorOnly(p)) return p;

            for (int r = 1; r <= maxRadius; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;

                        Point q = new Point(p.X + dx, p.Y + dy);
                        if (EmptyCellForPath(q) && !BlockedByActorOnly(q)) return q;
                    }
                }
            }

            return p;
        }

        public Point FindMonsterDenseArea()
        {
            Dictionary<Point, int> densityMap = new Dictionary<Point, int>();
            Point userLoc = User.CurrentLocation;

            // ！ 后台常驻：每秒更新一次位置历史和卡住状态
            UpdateCharacterStuckState();

            // 统计每个区域的怪物数量
            foreach (ClientObjectData clientObjectData in GameScene.Game.DataDictionary.Values)
            {
                if (GameScene.Game.MapControl.MapInfo == null) continue;
                if (clientObjectData.MapIndex != GameScene.Game.MapControl.MapInfo.Index) continue;
                if (clientObjectData.ItemInfo != null) continue;
                if (clientObjectData.MonsterInfo == null || clientObjectData.Dead) continue;
                if (!string.IsNullOrEmpty(clientObjectData.PetOwner) || clientObjectData.MonsterInfo.AI < 0) continue;

                float distance = (float)Functions.Distance(userLoc, clientObjectData.Location);
                if (distance > 20.0f) continue; // 只考虑20格内的怪物

                // ！ 修复：范围挂机时只统计挂机范围内的怪物，避免密集区把角色引出挂机范围
                if (Config.范围挂机)
                {
                    int dx = Math.Abs(clientObjectData.Location.X - (int)Config.范围挂机坐标.X);
                    int dy = Math.Abs(clientObjectData.Location.Y - (int)Config.范围挂机坐标.Y);
                    if (dx > HangRadius || dy > HangRadius) continue;

                    // 3.0.0.106-C23：通道区里的怪不计入密度，避免把角色引向通道
                    if (Config.挂机范围模式 > 0)
                    {
                        GetHangYLimits(out int denTop, out int denBottom);
                        if (clientObjectData.Location.Y < denTop || clientObjectData.Location.Y > denBottom) continue;
                    }
                }

                // 将怪物位置按5x5格区域分组统计密度
                int gridX = clientObjectData.Location.X / 5;
                int gridY = clientObjectData.Location.Y / 5;
                Point gridKey = new Point(gridX, gridY);

                if (!densityMap.ContainsKey(gridKey))
                    densityMap[gridKey] = 0;
                densityMap[gridKey]++;
            }

            // 找到密度最高的区域
            Point bestGrid = Point.Empty;
            int maxDensity = 0;

            foreach (var kvp in densityMap)
            {
                if (kvp.Value > maxDensity)
                {
                    maxDensity = kvp.Value;
                    bestGrid = kvp.Key;
                }
            }

            if (maxDensity == 0) return Point.Empty; // 没有找到怪物

            // 转换回实际坐标（取区域中心）
            Point targetPoint = new Point(bestGrid.X * 5 + 2, bestGrid.Y * 5 + 2);

            // 确保目标点在合理范围内（5-15格之间）
            float distanceToTarget = (float)Functions.Distance(userLoc, targetPoint);
            if (distanceToTarget < 5.0f)
            {
                // 太近了，往外推一点
                MirDirection dir = Functions.DirectionFromPoint(userLoc, targetPoint);
                targetPoint = Functions.Move(userLoc, dir, 8);
            }
            else if (distanceToTarget > 15.0f)
            {
                // 太远了，拉近一点
                MirDirection dir = Functions.DirectionFromPoint(userLoc, targetPoint);
                targetPoint = Functions.Move(userLoc, dir, 12);
            }

            // 3.0.0.61：落点吸附到可站立格（原来可能正好落在墙里，寻路永远失败）
            return SnapToWalkable(targetPoint, 5);
        }

        /// <summary>
        /// ！ ③ 挂机看门狗（每帧调用，只有两次坐标比较，开销可忽略）
        /// 1) 记录"上一次真正发生位移的时间"，供 ChangeAutoFightLocation 判断坐标长时间不变
        /// 2) 每 60 秒做一次地图结构自愈，修复"同一张图挂几个小时后越来越卡、换图就恢复"
        /// </summary>
        private void UpdateHangWatchdog()
        {
            if (User == null) return;

            if (_lastMoveTime == DateTime.MinValue)
            {
                _lastMoveTime = CEnvir.Now;
                _lastMoveLocation = User.CurrentLocation;
            }
            else if (User.CurrentLocation != _lastMoveLocation)
            {
                _lastMoveLocation = User.CurrentLocation;
                _lastMoveTime = CEnvir.Now;
                _stuckCount = 0;   // 真的动了：连续卡死计数清零
            }

            if ((CEnvir.Now - _lastSelfHealTime).TotalSeconds >= SELF_HEAL_INTERVAL_SECONDS)
            {
                _lastSelfHealTime = CEnvir.Now;
                SelfHealMapObjects();
            }
        }

        /// <summary>
        /// ！ ③ "坐标长时间不变"判定 + 三级脱困。
        /// 只能由 ChangeAutoFightLocation 在 PathFinderTime / AutoPath 早退【之前】调用，
        /// 否则 AutoPath 卡在 true 时永远检测不到（原版的坑）。
        /// 返回 true 表示本帧已经执行过脱困动作。
        /// </summary>
        private bool TryEscapeIfStuck()
        {
            if (_lastMoveTime == DateTime.MinValue || User == null) return false;

            double idleSeconds = (CEnvir.Now - _lastMoveTime).TotalSeconds;
            if (idleSeconds < STUCK_NO_MOVE_SECONDS) return false;

            // 贴着怪平砍时坐标本来就不动，这不算卡死
            MapObject target = GameScene.Game.TargetObject;
            if (target != null && !target.Dead && Functions.Distance(User.CurrentLocation, target.CurrentLocation) <= 1)
            {
                _lastMoveTime = CEnvir.Now;
                return false;
            }

            _stuckCount++;
            _escapeCount++;

            Diag.Hang($"脱困#{_stuckCount} 位置={User.CurrentLocation} 静止={idleSeconds:F1}s 目标={(target == null ? "无" : target.Name + "@" + target.CurrentLocation)} 模式={_currentShortDistanceMode} 状态={_currentCharacterState}");

            // 复位全部寻路状态：只清 CurrentPath 会留下 AutoPath=true 的死锁
            AutoPath = false;
            CurrentPath = null;
            IsLongDistanceMode = false;
            PathFinderTime = DateTime.MinValue;
            _lastAutoStateChangeTime = DateTime.MinValue;
            _currentCharacterState = CharacterStuckState.Stuck;

            bool handled = false;

            // 第①级：连续卡死且允许使用随机传送卷 → 直接换坐标（最有效）
            if (_stuckCount >= STUCK_TELEPORT_THRESHOLD && Config.是否开启随机保护)
                handled = TryUseRandomTeleportScroll();

            // 第②级：随机跳 8 格内可达点（Mode3 恢复）
            if (!handled)
            {
                _currentShortDistanceMode = ShortDistanceMode.Mode3_RandomJump;

                Point randomTarget = new Point(
                    User.CurrentLocation.X + CEnvir.Random.Next(-8, 9),
                    User.CurrentLocation.Y + CEnvir.Random.Next(-8, 9));

                List<Node> path = PathFinder.FindPath(User.CurrentLocation, randomTarget);
                if (path != null && path.Count > 0)
                {
                    CurrentPath = path;
                    AutoPath = true;
                    handled = true;
                }
            }

            // 第③级：连随机点都走不到 → 朝随机一个可走方向硬迈一步，强行打破静止
            if (!handled && GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
            {
                for (int i = 0; i < 8; i++)
                {
                    MirDirection direction = (MirDirection)CEnvir.Random.Next(8);
                    if (!CanMove(direction, 1)) continue;

                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(User.CurrentLocation, direction, 1), 1, MagicType.None));
                    handled = true;
                    break;
                }
            }

            _lastMoveTime = CEnvir.Now;   // 给脱困动作留出生效时间，避免每帧重复触发
            return handled;
        }

        /// <summary>！ ③ 脱困用：吃一个随机传送卷（没有卷或使用失败返回 false）</summary>
        private bool TryUseRandomTeleportScroll()
        {
            try
            {
                if (GameScene.Game?.InventoryBox?.Grid?.Grid == null) return false;

                DXItemCell dxItemCell = BigPatchDialog.FindInventoryCellByName("随机传送卷");
                if (dxItemCell == null) return false;
                if (!dxItemCell.UseItem()) return false;

                ProtectTime = CEnvir.Now.AddSeconds(5.0);
                Diag.Hang("脱困：使用随机传送卷");
                return true;
            }
            catch (Exception ex)
            {
                Diag.Hang("脱困：使用随机传送卷异常 " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// ！ ③ 范围挂机越界回收：跑出挂机范围 3 格以上就先走回中心，
        /// 避免挂机越走越远最后卡在地图角落（原版只有随机点，不会主动回收）。
        /// </summary>
        /// <summary>3.0.0.106-C23：挂机可用 Y 区间（避开地图上下通道区域）。
        /// 模式 1：上下都避开；模式 2：放开下方（下一地图）；模式 3：放开上方（上一地图）。
        /// 客户端拿不到真实传送点，用地图上下边缘 4 格近似通道区。</summary>
        private void GetHangYLimits(out int top, out int bottom)
        {
            const int margin = 4;
            top = 0;
            bottom = Height - 1;
            if (Config.挂机范围模式 != 1 && Config.挂机范围模式 != 2 && Config.挂机范围模式 != 3) return;
            if (Config.挂机范围模式 != 3) top = Math.Min(margin, Math.Max(Height - 2, 0));
            if (Config.挂机范围模式 != 2) bottom = Math.Max(Height - 1 - margin, 0);
            if (bottom < top) bottom = top;
        }

        private bool TryReturnToHangCenter()
        {
            if (!Config.范围挂机 || User == null) return false;

            int range = HangRadius;
            Point center = new Point((int)Config.范围挂机坐标.X, (int)Config.范围挂机坐标.Y);

            GetHangYLimits(out int topY, out int bottomY);
            bool nearChannel = Config.挂机范围模式 > 0
                && (User.CurrentLocation.Y < topY || User.CurrentLocation.Y > bottomY);

            if (!nearChannel && Functions.Distance(User.CurrentLocation, center) <= range + 3) return false;

            List<Node> backPath = PathFinder.FindPath(User.CurrentLocation, center);
            if (backPath == null || backPath.Count == 0) return false;

            CurrentPath = backPath;
            AutoPath = true;
            IsLongDistanceMode = false;
            PathFinderTime = CEnvir.Now.AddSeconds(2.0);
            Diag.Hang($"范围挂机越界 {User.CurrentLocation} → 回中心 {center}");
            return true;
        }

        /// <summary>
        /// ！ ③ 长挂自愈：修"同一张地图挂几个小时后越来越卡、换个地图立刻不卡"。
        /// 根因链（客户端侧）：
        ///   a) MapControl.RemoveObject 用 CurrentLocation 而不是 CurrentCell 清格子，
        ///      位置刚变过的对象会在旧格子里留下幽灵引用；
        ///   b) Cell.AddObject 不判重，同一对象可以在一张格子里登记多次；
        ///   c) 目标对象被移除后，挂在它身上的 Loop 特效如果没走 ClearEffects 会永远留在 Effects 里。
        /// 三者都只增不减，累积几小时后每帧的 DrawObjects、Cell.Blocking()（CanMove/寻路邻居扩展都会 O(n) 扫）
        /// 和 Effects.Process 全被拖慢；换图会重建 Cells/Effects 所以"一换就好"。
        /// 这里在挂机时每 60 秒做一次一致性修复，等价于不换图的软重载。
        /// </summary>
        private void SelfHealMapObjects()
        {
            int ghostRefs = 0, reRegistered = 0, badEffects = 0, droppedObjects = 0;
            string stage = "起点";

            try
            {
                HashSet<MapObject> alive = Objects == null ? new HashSet<MapObject>() : new HashSet<MapObject>(Objects);

                // 1) 清格子里的幽灵引用：列表中对象的 CurrentCell 已经不是本格 → 说明是过期登记
                stage = "1-清幽灵引用";
                if (Cells != null)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        for (int y = 0; y < Height; y++)
                        {
                            Cell cell = Cells[x, y];
                            if (cell?.Objects == null) continue;

                            int before = cell.Objects.Count;
                            cell.Objects.RemoveAll(o => o == null || o.CurrentCell != cell);
                            ghostRefs += before - (cell.Objects?.Count ?? 0);

                            if (cell.Objects != null && cell.Objects.Count == 0)
                                cell.Objects = null;
                        }
                    }
                }

                // 2) 对象没登记在格子上（CurrentCell 丢了）→ 补登记，否则它下一步就变成幽灵
                stage = "2-补登记";
                if (Objects != null && Cells != null)
                {
                    for (int i = Objects.Count - 1; i >= 0; i--)
                    {
                        MapObject ob = Objects[i];
                        if (ob == null)
                        {
                            Objects.RemoveAt(i);
                            droppedObjects++;
                            continue;
                        }

                        Point location = ob.CurrentLocation;
                        bool inRange = location.X >= 0 && location.Y >= 0 && location.X < Width && location.Y < Height;
                        Cell expected = inRange ? Cells[location.X, location.Y] : null;

                        if (expected != null && ob.CurrentCell != expected)
                        {
                            expected.AddObject(ob);
                            reRegistered++;
                        }
                    }
                }

                // 3) 清理失效特效：对象已经不在图上却还挂着 Loop 特效
                stage = "3-清失效特效";
                if (Effects != null && Effects.Count > 0)
                {
                    List<MirEffect> bad = null;

                    for (int i = 0; i < Effects.Count; i++)
                    {
                        MirEffect effect = Effects[i];

                        if (effect == null || effect.IsRemoved)
                        {
                            if (bad == null) bad = new List<MirEffect>();
                            bad.Add(effect);
                            continue;
                        }

                        if (effect.Target != null && effect.Target != User && !alive.Contains(effect.Target))
                        {
                            if (bad == null) bad = new List<MirEffect>();
                            bad.Add(effect);
                        }
                    }

                    if (bad != null)
                    {
                        foreach (MirEffect effect in bad)
                        {
                            if (effect == null) continue;

                            try
                            {
                                effect.Remove();
                            }
                            catch
                            {
                                // MirEffect.Remove 内部会摸 Target.Effects 和 GameScene.Game.MapControl，
                                // 对象已销毁 / 地图正在切换时会抛 NRE（历史"自愈异常"的来源）。
                                // 兜底硬摘：至少让它从本图特效表消失，否则下一轮又被判成坏特效、每 60 秒重抛一次。
                                try
                                {
                                    effect.IsRemoved = true;
                                    Effects?.Remove(effect);
                                    if (effect.Target?.Effects != null)
                                        effect.Target.Effects.Remove(effect);
                                }
                                catch { }
                            }

                            badEffects++;
                        }
                    }
                }

                stage = "4-心跳";
            }
            catch (Exception ex)
            {
                string frame = ex.StackTrace ?? "";
                int nl = frame.IndexOf('\n');
                if (nl > 0) frame = frame.Substring(0, nl).Trim();

                Diag.Hang($"自愈异常@段{stage}：{ex.GetType().Name} {ex.Message} 位置={frame}");
            }
            finally
            {
                // 心跳放到 finally：以前异常一抛心跳就丢，日志里只剩异常、看不到每轮的计数，定位全靠猜
                try
                {
                    _selfHealCount++;

                    long garbageMb = GC.GetTotalMemory(false) / 1048576;

                    Diag.Hang($"心跳 图={MapInfo?.Index} 位置={User?.CurrentLocation} 目标={GameScene.Game?.TargetObject?.Name ?? "-"}@{GameScene.Game?.TargetObject?.CurrentLocation} 路径={CurrentPath?.Count ?? 0} 徘徊={_paceCount} 对象={Objects?.Count ?? 0} 特效={Effects?.Count ?? 0} 数据字典={GameScene.Game?.DataDictionary?.Count ?? 0} 幽灵格子引用={ghostRefs} 补登记={reRegistered} 失效特效={badEffects} 丢弃对象={droppedObjects} 脱困={_escapeCount} 自愈={_selfHealCount} 托管内存={garbageMb}MB");

                    // 真的修出问题时才主动回收一次，避免每 60 秒强制 GC 造成顿挫
                    if (ghostRefs > 0 || badEffects > 0 || droppedObjects > 0 || reRegistered > 0)
                        GC.Collect(2, GCCollectionMode.Optimized, false);
                }
                catch { }
            }
        }

        public void ChangeAutoFightLocation()
        {
            // 仅在挂机模式下运行
            if (!Config.开始挂机)
                return;

            // ！ ③ 卡死兜底：坐标长时间不变（寻路死循环 / 被怪或地形围住 / 服务端拒绝移动）
            // 必须放在 PathFinderTime、AutoPath 早退之前，否则 AutoPath 卡在 true 时永远检测不到
            if (TryEscapeIfStuck())
                return;

            // 检查是否还在寻路中或没有到达下一次计算时间
            if (PathFinderTime >= CEnvir.Now || AutoPath)
                return;

            // ！ ③ 范围挂机越界回收：跑远了先走回挂机中心，别越挂越远
            if (TryReturnToHangCenter())
                return;

            int x = User.CurrentLocation.X;
            int y = User.CurrentLocation.Y;
            Point monsterDenseArea = FindMonsterDenseArea();
            int distanceToMonsters = monsterDenseArea.IsEmpty ? int.MaxValue : Functions.Distance(User.CurrentLocation, monsterDenseArea);

            // ！ 修复（3.0.0.61）：密集区目标粘滞。
            // 密集区按 5x5 格统计，怪物在两块相邻格子间走动就会让"最高密度格"每隔 2 秒换一次，
            // 角色于是朝着 A 走两步又被指向 B，来回徘徊。这里让目标至少粘 6 秒，
            // 只有"已经走到目标附近"或"新密集区明显在别处（>8 格）"才换。
            if (!monsterDenseArea.IsEmpty)
            {
                bool expired = (CEnvir.Now - _huntDenseTargetTime).TotalSeconds >= HUNT_DENSE_HOLD_SECONDS;
                bool arrived = _huntDenseTarget != Point.Empty && Functions.Distance(User.CurrentLocation, _huntDenseTarget) <= 2;
                bool farAway = _huntDenseTarget != Point.Empty && Functions.Distance(monsterDenseArea, _huntDenseTarget) > HUNT_DENSE_SWITCH_RANGE;

                if (_huntDenseTarget == Point.Empty || arrived || expired || farAway)
                {
                    _huntDenseTarget = monsterDenseArea;
                    _huntDenseTargetTime = CEnvir.Now;
                    _denseBestDist = int.MaxValue;      // 换目标，进度重新算
                    _denseBestTime = CEnvir.Now;
                }

                monsterDenseArea = _huntDenseTarget;
                distanceToMonsters = Functions.Distance(User.CurrentLocation, monsterDenseArea);

                // 3.0.0.106-C03：密集区中心格可能落在墙里/障碍上，直接寻过去只会退到"最近点"贴墙。
                // 就近换一个地形可走的格当终点，保证这条路径是真的能走到的。
                Point denseWalkable = FindNearestWalkable(monsterDenseArea, 3);
                if (denseWalkable != monsterDenseArea)
                {
                    monsterDenseArea = denseWalkable;
                    distanceToMonsters = Functions.Distance(User.CurrentLocation, monsterDenseArea);
                }

                // ！ 新增（3.0.0.62）：密集区徘徊检测。
                // 角色可能一直在动（所以旧"坐标 6 秒没变"抓不到），但离目标始终没更近——
                // 典型是绕不过去的墙角、被围住的刷怪点。这里只认"距离有没有缩小"：
                // 12 秒没更近就换密集区并强制走一次随机跳点，绝不在原地继续蹭。
                if (distanceToMonsters < _denseBestDist)
                {
                    _denseBestDist = distanceToMonsters;
                    _denseBestTime = CEnvir.Now;
                }
                else if (distanceToMonsters > 2 && (CEnvir.Now - _denseBestTime).TotalSeconds >= DENSE_NO_PROGRESS_SECONDS)
                {
                    _paceCount++;
                    Diag.Hang($"徘徊：密集区 {monsterDenseArea} {DENSE_NO_PROGRESS_SECONDS:F0}s 未接近（最近 {_denseBestDist} 格，当前 {distanceToMonsters} 格），换区 位置={User.CurrentLocation} 图={MapInfo?.Index}");

                    _huntDenseTarget = Point.Empty;
                    _huntDenseTargetTime = DateTime.MinValue;
                    _denseBestDist = int.MaxValue;
                    _denseBestTime = CEnvir.Now;

                    // 先走到 8 格内的随机点，离开这个走不进去的角落（钳到地图内，避免越界目标）
                    int escapeX = Math.Min(Math.Max(User.CurrentLocation.X + CEnvir.Random.Next(-8, 9), 0), Width - 1);
                    int escapeY = Math.Min(Math.Max(User.CurrentLocation.Y + CEnvir.Random.Next(-8, 9), 0), Height - 1);

                    monsterDenseArea = new Point(escapeX, escapeY);
                    distanceToMonsters = Functions.Distance(User.CurrentLocation, monsterDenseArea);
                    _denseBestDist = distanceToMonsters;
                    _currentShortDistanceMode = ShortDistanceMode.Mode1_ShortDistance;
                }
            }
            else
            {
                _huntDenseTarget = Point.Empty;
                _huntDenseTargetTime = DateTime.MinValue;
            }
            
            // 首先判断远距离模式还是短距离模式
            if (monsterDenseArea.IsEmpty)
            {
                // 没有怪物：长距离随机移动模式
                IsLongDistanceMode = true;
                _currentShortDistanceMode = ShortDistanceMode.Mode1_ShortDistance; // 重置短距离模式

                // ！ ③ 长时间无怪：超过 25 秒一个能打的怪都没有，视为"这片区域被清空"
                if (_noMonsterSince == DateTime.MinValue)
                {
                    _noMonsterSince = CEnvir.Now;
                }
                else if ((CEnvir.Now - _noMonsterSince).TotalSeconds >= NO_MONSTER_RELOCATE_SECONDS)
                {
                    // 允许时优先用随机传送卷快速换片区域（比慢慢走 40 格有效得多）
                    if (Config.是否开启随机保护 && TryUseRandomTeleportScroll())
                    {
                        _noMonsterSince = CEnvir.Now;
                        _lastMoveTime = CEnvir.Now;
                        return;
                    }

                    _noMonsterSince = CEnvir.Now;   // 已经换过一次区，重新计时
                    Diag.Hang($"无怪 {NO_MONSTER_RELOCATE_SECONDS:F0}s，重新寻找刷怪区 位置={User.CurrentLocation}");
                }
                
                // ！ 改进：长距离寻路时检测怪物进入范围
                // 如果怪物进入SHORT_DISTANCE_DETECTION_RANGE范围，标记清除pathfinding并返回
                foreach (MapObject obj in Objects)
                {
                    if (obj == null || obj.Dead || obj == User) continue;
                    if (obj.Race != ObjectType.Monster || !string.IsNullOrEmpty(obj.PetOwner)) continue;
                    
                    if (Functions.Distance(User.CurrentLocation, obj.CurrentLocation) <= SHORT_DISTANCE_DETECTION_RANGE)
                    {
                        // 发现怪物进入范围：立即清除pathfinding并返回
                        if (AutoPath)
                        {
                            AutoPath = false;
                            if (CurrentPath != null)
                            {
                                CurrentPath.Clear();
                                CurrentPath = null;
                            }
                        }
                        GameScene.Game.TargetObject = obj;
                        return; // 立即返回，ProcessInput会处理这个怪物
                    }
                }
                
                if (Config.范围挂机)
                {
                    // ！ 改进：范围挂机使用有效的寻路目标
                    // ！ 修复：先将挂机中心点钳制到地图范围内，避免生成越界目标点导致寻路永远失败（角色原地不动）
                    int centerX = Math.Min(Math.Max((int)Config.范围挂机坐标.X, 0), Width - 1);
                    int centerY = Math.Min(Math.Max((int)Config.范围挂机坐标.Y, 0), Height - 1);
                    int range = HangRadius;
                    int loY = Math.Max(centerY - range, 0);
                    int hiY = Math.Min(centerY + range, Height - 1);
                    // 3.0.0.106-C23：随机点也不落到上下通道区域
                    if (Config.挂机范围模式 > 0)
                    {
                        GetHangYLimits(out int topY, out int bottomY);
                        loY = Math.Max(loY, topY);
                        hiY = Math.Min(hiY, bottomY);
                        if (hiY < loY) hiY = loY;
                    }
                    x = CEnvir.Random.Next(Math.Max(centerX - range, 0), Math.Min(centerX + range, Width - 1));
                    y = CEnvir.Random.Next(loY, hiY);
                    PathFinderTime = CEnvir.Now.AddSeconds(8.0);
                }
                else if (Config.是否开启随机保护)
                {
                    DXItemCell dxItemCell = BigPatchDialog.FindInventoryCellByName("随机传送卷");
                    if (dxItemCell != null && dxItemCell.UseItem())
                        ProtectTime = CEnvir.Now.AddSeconds(5.0);
                    return;
                }
                else
                {
                    // ！ 改进：使用有效的长距离寻路目标
                    Point validTarget = GenerateValidLongDistanceTarget(20, 40, 5);
                    if (validTarget == User.CurrentLocation)
                    {
                        // 无法找到有效的寻路目标，推迟下一次尝试
                        PathFinderTime = CEnvir.Now.AddSeconds(5.0);
                        return;
                    }
                    x = validTarget.X;
                    y = validTarget.Y;
                    PathFinderTime = CEnvir.Now.AddSeconds(10.0);
                }
            }
            else
            {
                // 有怪物：短距离模式
                IsLongDistanceMode = false;
                _noMonsterSince = DateTime.MinValue;   // ！ ③ 找到怪了，无怪计时清零
                
                // ！ 改进：进入短距离模式时，清除之前的长距离pathfinding点
                // 这样可以安全地从长距离切换到短距离
                if (AutoPath)
                {
                    AutoPath = false;
                    if (CurrentPath != null)
                    {
                        CurrentPath.Clear();
                        CurrentPath = null;
                    }
                }
                
                // ========== 根据怪物距离决定起始模式 ==========
                // 5格以内：从模式1开始
                // 5格以上：从模式2开始
                if (_currentShortDistanceMode == ShortDistanceMode.Mode1_ShortDistance || 
                    _currentShortDistanceMode == ShortDistanceMode.Mode2_Pathfind ||
                    _currentShortDistanceMode == ShortDistanceMode.Mode3_RandomJump)
                {
                    // 已经在模式中，根据当前卡住状态判断是否切换
                    if (_currentCharacterState == CharacterStuckState.Stuck || _currentCharacterState == CharacterStuckState.Standing)
                    {
                        // 卡住或站着了：进入恢复循环
                        if (_currentShortDistanceMode == ShortDistanceMode.Mode1_ShortDistance)
                        {
                            // 模式1卡住，切换到模式2
                            _currentShortDistanceMode = ShortDistanceMode.Mode2_Pathfind;
                        }
                        else if (_currentShortDistanceMode == ShortDistanceMode.Mode2_Pathfind)
                        {
                            // 模式2还是卡住，切换到模式3
                            _currentShortDistanceMode = ShortDistanceMode.Mode3_RandomJump;
                        }
                        else if (_currentShortDistanceMode == ShortDistanceMode.Mode3_RandomJump)
                        {
                            // 模式3执行后，回到模式2继续寻路
                            _currentShortDistanceMode = ShortDistanceMode.Mode2_Pathfind;
                        }
                    }
                    else if (_currentCharacterState == CharacterStuckState.Moving)
                    {
                        // 正常移动，保持当前模式继续
                        // 不做改变
                    }
                }
                else
                {
                    // 首次进入短距离模式，根据距离决定起始模式
                    if (distanceToMonsters <= 5)
                    {
                        _currentShortDistanceMode = ShortDistanceMode.Mode1_ShortDistance;
                    }
                    else
                    {
                        _currentShortDistanceMode = ShortDistanceMode.Mode2_Pathfind;
                    }
                }
                
                // ========== 执行当前模式的移动 ==========
                switch (_currentShortDistanceMode)
                {
                    case ShortDistanceMode.Mode1_ShortDistance:
                        // 模式1：短距离移动到怪物密集区
                        x = monsterDenseArea.X;
                        y = monsterDenseArea.Y;
                        PathFinderTime = CEnvir.Now.AddSeconds(2.0);
                        break;
                        
                    case ShortDistanceMode.Mode2_Pathfind:
                        // 模式2：长距离寻路到目标密度区
                        x = monsterDenseArea.X;
                        y = monsterDenseArea.Y;
                        PathFinderTime = CEnvir.Now.AddSeconds(2.0);
                        break;
                        
                    case ShortDistanceMode.Mode3_RandomJump:
                        // 模式3：随机跳跃8格范围内的点
                        Point fallbackTarget = new Point(
                            User.CurrentLocation.X + CEnvir.Random.Next(-8, 9),
                            User.CurrentLocation.Y + CEnvir.Random.Next(-8, 9)
                        );
                        x = fallbackTarget.X;
                        y = fallbackTarget.Y;
                        PathFinderTime = CEnvir.Now.AddSeconds(2.0);
                        break;
                }
            }

            // ！ 改进：验证 pathfinding 结果，只有有效路径才设置 AutoPath
            Point goal = new Point(x, y);
            List<Node> path = PathFinder.FindPath(User.CurrentLocation, goal);

            // 3.0.0.106-C08：FindPath 在目标不可达时不返回 null，而是退回"离目标最近的点"。
            // 密集区在墙对面时，原逻辑会拿一条贴墙的路径就把 AutoPath 设成 true，
            // 角色走到墙根停住 → 5 秒判徘徊 → 换目标 → 又走一遍，这就是全图乱窜的来源。
            // 这里要求终点必须是目标本身；连续 3 次都到不了就物理盲走，离开这片。
            if (path == null || path.Count == 0 || path[path.Count - 1].Location != goal)
            {
                _denseFailCount++;
                PathFinderTime = CEnvir.Now.AddSeconds(2.0);

                if (_denseFailCount >= 3)
                {
                    _denseFailCount = 0;
                    Diag.HangForce($"密集区不可达：{goal} 连续 3 次 A* 到不了（终点={((path == null || path.Count == 0) ? "空" : path[path.Count - 1].Location.ToString())}），改盲走 位置={User.CurrentLocation} 图={MapInfo?.Index}");
                    TryBlindEscape(goal.X);
                }
                return;
            }

            _denseFailCount = 0;
            CurrentPath = path;
            AutoPath = true;
        }

        public void AndroidProcess()
        {
            // ！ 修改：长距离寻路时仍允许检查怪物，但不执行战斗逻辑
            if (AutoPath && IsLongDistanceMode)
                return;

            MapObject target = GameScene.Game.TargetObject;

            // ！ 新增（3.0.0.62）：先按"距离有没有缩小"判徘徊，够不到的目标直接拉黑重选，
            // 不然后面所有分支都认为"目标有效"，角色只会一直贴着墙角蹭。
            WatchTargetPace();

            target = GameScene.Game.TargetObject;

            // ！ ③ 兜底1：没有目标 / 目标已死
            // 原版这里只 CurrentPath?.Clear()，AutoPath 仍然为 true，
            // 而 ChangeAutoFightLocation 开头就被 "PathFinderTime >= Now || AutoPath" 拦住，
            // 于是角色既不打架也不重新寻路，原地发呆（挂机最常见的"卡住"）。
            if (target == null || target.Dead)
            {
                if (AutoPath || CurrentPath != null || IsLongDistanceMode || GameScene.Game.MagicObject != null)
                {
                    AutoPath = false;
                    CurrentPath = null;
                    IsLongDistanceMode = false;
                    GameScene.Game.MagicObject = null;
                    PathFinderTime = DateTime.MinValue;
                    _lastAutoStateChangeTime = DateTime.MinValue;
                    Diag.Hang($"兜底：目标不存在（{target?.Name ?? "null"}），复位寻路与锁定目标");
                }

                if (target != null) GameScene.Game.TargetObject = null;
                return;
            }

            // ！ ③ 兜底2：目标还在，但打不到（不可攻击 / 被地形阻挡 / AI 不允许攻击）
            // 原版直接 return，同一个无效目标会把挂机永久锁死；这里计时 3 秒后放弃并立即重选。
            if (!CanAttackAction(target))
            {
                if (_targetInvalidSince == DateTime.MinValue)
                {
                    _targetInvalidSince = CEnvir.Now;
                }
                else if ((CEnvir.Now - _targetInvalidSince).TotalSeconds >= TARGET_ABANDON_SECONDS)
                {
                    _abandonCount++;
                    Diag.Hang($"兜底：目标 {target.Name}@{target.CurrentLocation} 连续 {TARGET_ABANDON_SECONDS:F0}s 不可攻击，放弃重选");

                    GameScene.Game.TargetObject = null;
                    GameScene.Game.MagicObject = null;
                    _targetInvalidSince = DateTime.MinValue;

                    AutoPath = false;
                    CurrentPath = null;
                    IsLongDistanceMode = false;
                    PathFinderTime = DateTime.MinValue;
                    _lastAutoStateChangeTime = DateTime.MinValue;
                }

                return;
            }

            _targetInvalidSince = DateTime.MinValue;

            {
                // ！ 修复：所有职业都可以设置锁定施法目标，不再限制为法师道士
                GameScene.Game.MagicObject = GameScene.Game.TargetObject;

                // ！ 改进：使用"远程技能挂机"配置项替代职业判断
                if (Config.是否远战挂机)
                {

                    if (Config.自动躲避 && Functions.Distance(User.CurrentLocation, GameScene.Game.TargetObject.CurrentLocation) < 3)
                    {
                        MirDirection mirDirection1 = Functions.ShiftDirection(Functions.DirectionFromPoint(User.CurrentLocation, GameScene.Game.TargetObject.CurrentLocation), 4);
                        if (!CanMove(mirDirection1, 1))
                        {
                            MirDirection mirDirection2 = DirectionBest(mirDirection1, 1, GameScene.Game.TargetObject.CurrentLocation);
                            if (mirDirection2 == mirDirection1)
                            {
                                if (mirDirection1 != User.Direction)
                                    User.AttemptAction(new ObjectAction(MirAction.Standing, mirDirection1, User.CurrentLocation, Array.Empty<object>()));

                                if (!Config.远战挂机是否使用技能 || !Functions.InRange(GameScene.Game.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                                    return;

                                GameScene.Game.UseMagic(Config.挂机自动技能);
                                return;
                            }
                            mirDirection1 = mirDirection2;
                        }

                        if (GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                        {
                            User.AttemptAction(new ObjectAction(MirAction.Moving, mirDirection1, Functions.Move(User.CurrentLocation, mirDirection1, 1), new object[2]
                            {
                                1,
                                MagicType.None
                            }));
                            return;
                        }
                    }
                }

                // 本段逻辑实际由GameScene相似代码执行，注释掉以供参考👇
                // 注：原本想要添加挂机自动施毒包括传染，结果发现这玩意已经写到了gamescene里去了。
                // if (Config.自动上毒 && User.Class == MirClass.Taoist && Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                // {
                //     ClientUserMagic infectionMagic =   GameScene.Game.GetMagic(MagicType.Infection);
                //     // if (infectionMagic != null && (GameScene.Game.TargetObject.Poison & PoisonType.Infection) != PoisonType.Infection)
                //     // {
                //     //     string debugMsg = $"[AutoPoison] Try Infection: TargetID={GameScene.Game.TargetObject?.ObjectID}, Poison={GameScene.Game.TargetObject?.Poison}, MagicType={infectionMagic.Info.Magic}, Name={infectionMagic.Info.Name}, Level={infectionMagic.Level}";
                //     //     GameScene.Game.UseMagic(MagicType.Infection, GameScene.Game.TargetObject);
                //     //     return;
                //     // }
                //     // 检查PoisonDust（红毒和绿毒）
                //     // else 
                //     if ((MapObject.TargetObject.Poison & PoisonType.Red) != PoisonType.Red || (MapObject.TargetObject.Poison & PoisonType.Green) != PoisonType.Green)
                //     {
                //         GameScene.Game.UseMagic(MagicType.PoisonDust);
                //         return;
                //     }
                // }

                // 自动施毒
                // if (Config.自动上毒) GameScene.Game.AutoPoison();

                if (Config.远战挂机是否使用技能 && Config.是否远战挂机)
                {

                    if (Functions.InRange(GameScene.Game.TargetObject.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                    {
                        // ！ 修复：TryAutoSkill 返回 false（技能未配置或为开关型技能）时不拦截，
                        // 继续走下方的普通攻击流程，避免挂机角色站桩不攻击
                        if (TryAutoSkill())
                            return;
                    }

                    else
                        GameScene.Game.TargetObject = null;
                }

                // 远战分支里可能把目标清掉，这里重新取一次，避免下面空引用
                MapObject attackTarget = GameScene.Game.TargetObject;
                if (attackTarget == null) return;

                int attackDistance = Functions.Distance(User.CurrentLocation, attackTarget.CurrentLocation);

                // ！ ③ 兜底3：目标在检测范围内但够不到（distance > 1）。
                // 原版这里什么都不做——角色站在原地看着怪不动；而且因为目标"有效"，
                // ProcessInput 会一直走 AndroidProcess 分支，ChangeAutoFightLocation 根本不会被调用，
                // 于是永久卡位（内挂最常见的"站桩不攻击"）。这里主动寻路贴到目标身边，2 秒节流。
                if (attackDistance > 1)
                {
                    if (!AutoPath && CEnvir.Now > _approachTryTime)
                    {
                        // 3.0.0.106-C03：终点从"目标朝自己的那一格"改成"目标周围任一可达攻击位"。
                        // 原来只试一格，那格是墙/角落就必然走不到；而 A* 又不会返回 null（会退回最近点），
                        // 于是 AutoPath 被设成"贴墙的路径"，角色就在墙根来回蹭——用户的"反复徘徊"。
                        List<Point> slots = CollectAttackSlots(attackTarget.CurrentLocation);
                        bool reached = false;
                        List<Node> approachPath = slots.Count > 0
                            ? PathFinder.FindPathToAnyOf(User.CurrentLocation, slots, attackTarget.CurrentLocation, out reached)
                            : null;

                        // 3.0.0.106-C05：长距离隔断地图（上下层/断崖）上，路"理论可通"但要绕整圈。
                        // 直线 4 格的怪绕 200 步过去——追它的过程就是用户看到的"一直徘徊"。
                        // 3.0.0.106-C08：倍数从 ×6+15 收紧到 ×3+10。
                        // 鬼灵村那堵竖墙，直线 3 格要绕 30+ 步（×6+15=33 刚好漏过），走一趟十几秒，
                        // 期间必然被徘徊/卡点判定打断。这种绕法不如直接放掉，去追近处能打的。
                        int steps = (approachPath == null) ? 0 : approachPath.Count - 1;
                        bool detourTooFar = reached && steps > attackDistance * 3 + 10;

                        if (reached && approachPath != null && approachPath.Count > 0 && !detourTooFar)
                        {
                            CurrentPath = approachPath;
                            AutoPath = true;
                            IsLongDistanceMode = false;
                            _approachFailCount = 0;
                        }
                        else
                        {
                            if (detourTooFar)
                            {
                                _approachFailCount = 1;   // 直接顶到阈值，这一次就弃选，不再多耗 2 秒
                                Diag.HangForce($"绕路过远：目标 {attackTarget.Name}@{attackTarget.CurrentLocation} 直线 {attackDistance} 格需绕 {steps} 步，判为不可达，弃选");
                                // 3.0.0.106-C12：直线近、需绕极远 —— 这是隔断（墙/崖/对岸），不是单只怪的问题。
                                // 把这一片登记成禁区，别再选墙对面的怪，并强制离场。
                                RegisterWallZone(User.CurrentLocation, attackTarget.CurrentLocation, "绕路过远", steps);
                                _areaFailCount = 4;   // 直接顶到整片放弃阈值，立刻改道
                            }

                            // 3.0.0.106-C06：周围 8 格一个可站的攻击位都没有
                            // （怪站在孤立格/悬崖对面/紧贴隔断），这种连"接近"都无从谈起，
                            // 没必要再等第二次 A*，直接顶到阈值弃选。
                            if (slots.Count == 0)
                            {
                                _approachFailCount = 2;
                                Diag.HangForce($"攻击位为空：目标 {attackTarget.Name}@{attackTarget.CurrentLocation} 周围 8 格均不可站，直接弃选 位置={User.CurrentLocation}");
                            }

                            // 攻击位一个都到不了（隔墙、对岸、地形封死）：不再把"最近点"当路径，
                            // 2 次即弃选并拉黑，观感上就不会出现先蹭两秒再换怪的折返。
                            _approachFailCount++;
                            if (_approachFailCount >= 2)
                            {
                                _approachFailCount = 0;
                                _abandonCount++;
                                _areaFailCount++;
                                _paceBlacklist[attackTarget.ObjectID] = CEnvir.Now.AddSeconds(PACE_BLACKLIST_SECONDS);
                                Diag.HangForce($"兜底：目标 {attackTarget.Name}@{attackTarget.CurrentLocation} 攻击位不可达，弃选并拉黑 {PACE_BLACKLIST_SECONDS:F0}s 区域失败={_areaFailCount}");

                                GameScene.Game.TargetObject = null;
                                GameScene.Game.MagicObject = null;
                                AutoPath = false;
                                CurrentPath = null;
                                IsLongDistanceMode = false;
                                PathFinderTime = DateTime.MinValue;
                                _lastAutoStateChangeTime = DateTime.MinValue;

                                // 3.0.0.106-C06：同一片连续打不到 4 只就整片放弃、走开
                                TryLeaveArea(CEnvir.Now, "攻击位不可达");
                            }
                        }

                        // 3.0.0.106-C11：节流写自己的时间戳，跟 PathFinderTime 彻底解耦
                        _approachTryTime = CEnvir.Now.AddSeconds(2.0);
                        PathFinderTime = CEnvir.Now.AddSeconds(2.0);

                        // 3.0.0.106-C10：把这一次 A* 的结论无条件记下来。
                        // 之前这里成功就不打日志、失败也可能被节流吞掉，导致"原地不动"完全无迹可查。
                        if (CEnvir.Now >= _approachLogTime)
                        {
                            _approachLogTime = CEnvir.Now.AddSeconds(1.0);
                            Diag.HangForce($"接近：dist={attackDistance} 位={slots.Count} 可到={reached} 步={steps} 太远={detourTooFar} 结果={(reached && approachPath != null && approachPath.Count > 0 && !detourTooFar ? "设路" : "弃选")} 失败计数={_approachFailCount} 位置={User.CurrentLocation} 目标={attackTarget.Name}@{attackTarget.CurrentLocation} 图={MapInfo?.Index}");
                        }
                    }
                    else if (CEnvir.Now >= _approachLogTime)
                    {
                        // 2 秒节流内什么都不做 —— 但要让日志说明"确实在等"，不是没反应
                        _approachLogTime = CEnvir.Now.AddSeconds(1.0);
                        Diag.HangForce($"接近等待：dist={attackDistance} 自动={AutoPath} 路径={(CurrentPath == null ? 0 : CurrentPath.Count)} 节流={Math.Max(0.0, (_approachTryTime - CEnvir.Now).TotalSeconds):F1}s 位置={User.CurrentLocation} 目标={attackTarget.Name}@{attackTarget.CurrentLocation} 图={MapInfo?.Index}");
                    }

                    return;
                }

                if (attackDistance == 1 && CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                {
                    // 3.0.0.106-C10：真打到就作废"反复选中"计数
                    _selectCount.Remove(attackTarget.ObjectID);
                    User.AttemptAction(new ObjectAction(MirAction.Attack, Functions.DirectionFromPoint(User.CurrentLocation, attackTarget.CurrentLocation), User.CurrentLocation, new object[3]
                    {
                        0,
                        MagicType.None,
                        Element.None
                    }));

                    // 3.0.0.106-C06：真打到怪了，说明这片不是死区，区域失败清零
                    if (_areaFailCount != 0) _areaFailCount = 0;
                }
            }
        }
        public static void Walk(MirDirection direction)
        {
            MapObject.User.Moving(direction, 1);
        }

        public bool ForceAttack(Point target)
        {
            if (AutoPath || Config.开始挂机 && Config.是否远战挂机)
                return false;

            bool flag = false;

            if (CanAttackAction(MapObject.TargetObject))
            {
                if (Functions.Distance(target, MapObject.User.CurrentLocation) == 1)
                {
                    if (CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                        MapObject.User.AttemptAction(new ObjectAction(MirAction.Attack, Functions.DirectionFromPoint(MapObject.User.CurrentLocation, target), MapObject.User.CurrentLocation, new object[3]
                        {
                            0,
                            MagicType.None,
                            Element.None
                        }));

                    flag = true;
                }
                else
                {
                    bool bDetour = true;
                    MirDirection direction = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, target);
                    
                    if (bDetour)
                        direction = Detour(direction, target, 1);

                    if (GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                    {
                        Run(direction, bDetour);
                    }
                }
            }

            return flag;
        }

        public static MirDirection Detour(MirDirection direction, Point targ, int step)
        {
            MirDirection mirDirection = direction;
            if (!GameScene.Game.MapControl.CanMove(direction, step))
                mirDirection = GameScene.Game.MapControl.DirectionBest(direction, step, targ);
            return mirDirection;
        }

        public void DigEarth()
        {
            if (!Mining)
                return;
            ClientUserItem clientUserItem = GameScene.Game.Equipment[0];
            if (MapInfo.CanMine && clientUserItem != null && (clientUserItem.CurrentDurability > 0 || clientUserItem.Info.Durability == 0) && (clientUserItem.Info.Effect == ItemEffect.PickAxe && MiningPoint.X >= 0 && (MiningPoint.Y >= 0 && MiningPoint.X < Width)) && (MiningPoint.Y < Height && Cells[MiningPoint.X, MiningPoint.Y].Flag && Functions.Distance(MiningPoint, MapObject.User.CurrentLocation) == 1) && User.Horse == HorseType.None)
            {
                if (CEnvir.Now > User.AttackTime)
                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Mining, Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MiningPoint), MapObject.User.CurrentLocation, new object[1]
                    {
                        false
                    }));
            }
            else
                Mining = false;
        }


        public void AutoWalkPath()
        {
            if (CurrentPath == null || CurrentPath.Count == 0)
            {
                AutoPath = false;
                IsLongDistanceMode = false;
            }
            else
            {
                // ！ 新增：长距离移动时检查怪物，如果发现怪物则中断寻路切换到战斗模式
                // ！ 修复：每秒最多检查一次怪物密集区，避免每帧 FindMonsterDenseArea 的 O(N)+字典分配开销
                // 3.0.0.106-C13：强制离场窗口内不许被密集区中断。
                // 23:17:25 设了 9 步离场路径，下一帧这里就发现怪堆（对象=87）→ 清路径 + ChangeAutoFightLocation
                // → 又回去选怪 → 6 秒判卡 → 再设路径 → 再被清。旁边有路也永远走不掉，就是这个死循环。
                if (IsLongDistanceMode && Config.开始挂机 && CEnvir.Now >= _forceLeaveUntil && CEnvir.Now >= _lastDenseAreaCheckTime)
                {
                    _lastDenseAreaCheckTime = CEnvir.Now.AddSeconds(1.0);
                    Point monsterDenseArea = FindMonsterDenseArea();
                    if (!monsterDenseArea.IsEmpty)
                    {
                        // 发现怪物，中断当前长距离寻路，切换到短距离怪物追踪
                        AutoPath = false;
                        IsLongDistanceMode = false;
                        CurrentPath?.Clear();

                        // 立即触发怪物追踪
                        ChangeAutoFightLocation();
                        return;
                    }
                }

                if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip)
                    return;
                Node node1 = CurrentPath.SingleOrDefault<Node>((Func<Node, bool>)(x => User.CurrentLocation == x.Location));
                if (node1 != null)
                {
                    Node node2;
                    do
                    {
                        node2 = CurrentPath.First<Node>();
                        CurrentPath.Remove(node2);
                    }
                    while (node2 != node1);
                }

                if (CurrentPath.Count <= 0)
                {
                    AutoPath = false;
                    IsLongDistanceMode = false;
                    return;
                }

                MirDirection dir = Functions.DirectionFromPoint(User.CurrentLocation, CurrentPath.First<Node>().Location);
                
                if (!CanMove(dir, 1))
                {
                    // ！ 修复（3.0.0.61）：下一步只是被"怪/人"临时占着，就等一拍，
                    // 不要在这里重算路径 —— 地形没变，重算出来的还是同一条路，
                    // 每帧重算反而让角色在原地一顿一顿地打转。真被地形挡住才重算。
                    Point nextStep = Functions.Move(User.CurrentLocation, dir, 1);
                    if (BlockedByActorOnly(nextStep))
                    {
                        // 被怪/人临时挡住时，先用 A* 重新算一条绕开它的路，而不是原地等。
                        // 骑马时一步跨多格，鸡这种小怪站在路中间也会让整条路径迈不出去；
                        // 只等 6 帧后直接放弃路径，表现就是骑着马对着一只鸡停住不动。
                        Point pathGoal = CurrentPath.Last<Node>().Location;
                        List<Node> reroute = PathFinder.FindPath(User.CurrentLocation, pathGoal, BlockedByActorOnly);
                        if (reroute != null && reroute.Count > 1)
                        {
                            CurrentPath = reroute;
                            _pathBlockedTicks = 0;
                            return;
                        }

                        // 3.0.0.106-C04：被一群怪围死时，这一格永远被占，下面每帧都 return，
                        // AutoPath 就永久停在 true —— 而 AndroidProcess 看到 AutoPath 为真
                        // 就不再发起新的追击/攻击，结果"不打也不动，站着挨打"。
                        // 卡 6 帧（约 0.2s）就放弃这条路径，把控制权交回挂机主循环：
                        // 能打到身边的怪就打，打不到就换目标或脱困。
                        _pathBlockedTicks++;
                        if (_pathBlockedTicks >= 6)
                        {
                            _pathBlockedTicks = 0;
                            AutoPath = false;
                            CurrentPath = null;
                            IsLongDistanceMode = false;
                            PathFinderTime = DateTime.MinValue;
                            Diag.Hang($"寻路被挡 6 帧，放弃路径交回战斗 位置={User.CurrentLocation} 目标={GameScene.Game?.TargetObject?.Name}");
                        }
                        return;
                    }

                    CurrentPath = PathFinder.FindPath(MapObject.User.CurrentLocation, CurrentPath.Last<Node>().Location);
                    if (CurrentPath == null || CurrentPath.Count == 0)
                    {
                        // 彻底走不通：交给挂机主循环重新选点，别把 AutoPath 卡在 true
                        AutoPath = false;
                        IsLongDistanceMode = false;
                    }
                }
                else
                {
                    _pathBlockedTicks = 0;
                    int distance = 1;
                    if (GameScene.Game.CanRun && CEnvir.Now >= User.NextRunTime && User.BagWeight <= User.Stats[Stat.BagWeight] && User.WearWeight <= User.Stats[Stat.WearWeight])
                    {
                        ++distance;
                        if ((uint)User.Horse > 0U)
                            ++distance;
                    }

                    Node node2 = (Node)null;

                    for (int i = distance; i > 0; i--)
                    {
                        if (CanMove(dir, i))
                        {
                            node2 = CurrentPath.SingleOrDefault<Node>((Func<Node, bool>)(x => Functions.Move(User.CurrentLocation, dir, i) == x.Location));
                            if (node2 != null)
                            {
                                distance = i;
                                break;
                            }
                        }
                    }

                    if (node2 != null)
                    {
                        // 3.0.0.106-C05：记下这一步，1.2 秒后如果原地没动就说明被服务端拒了
                        _moveProbeFrom = User.CurrentLocation;
                        _moveProbeTo = Functions.Move(User.CurrentLocation, dir, distance);
                        _moveProbeTime = CEnvir.Now;

                        MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, dir, Functions.Move(MapObject.User.CurrentLocation, dir, distance), new object[2]
                        {
                            distance,
                            MagicType.None
                        }));
                    }
                }
            }
        }

        /// <summary>
        /// 挂机技能方法改动
        /// 当且仅当施法列队为空才将技能放入列队，避免打断其他动作
        /// ！ 修复：返回 bool 表示本次行动是否已被技能流程占用；
        /// 返回 false（技能未配置或为开关/被动型技能）时调用方应回退到普通攻击，避免站桩
        /// </summary>
        private bool TryAutoSkill()
        {
            // 配置为空或为开关/被动型技能时视为不可用
            if (Config.挂机自动技能 == MagicType.None || NonAutoSkillMagics.Contains(Config.挂机自动技能))
                return false;

            // 以下三种情况视为"本次行动已被技能流程占用"，调用方不应转而平砍
            if (CEnvir.Now < _nextAutoSkillTime) return true;

            // 如果队列不为空返回
            if (MapObject.User.ActionQueue != null && MapObject.User.ActionQueue.Count > 0) return true;

            // 当有技能正在施法返回
            if (MapObject.User.MagicAction != null) return true;

            // ！ 修复#11：黑暗囚笼等定向/AOE 技能必须带当前目标施法。
            // 以前直接 UseMagic(type) 不传目标，目标为空时会空放，技能进入冷却但没有任何效果，
            // 调用方又因返回 true 不再平砍，表现为"人不打怪、怪也不打人"。
            MapObject autoTarget = MapObject.TargetObject ?? GameScene.Game.TargetObject;
            if (autoTarget != null && autoTarget.Dead) autoTarget = null;

            if (Config.挂机自动技能 == MagicType.DarkSoulPrison)
            {
                if (autoTarget == null) return false;
                if (!Functions.InRange(autoTarget.CurrentLocation, User.CurrentLocation, SHORT_DISTANCE_DETECTION_RANGE))
                    return false;
            }

            // ！ 修复#9：挂机时确保 MagicObject 指向当前目标，避免首发技能因 MagicObject 为 null/旧目标而打空
            // （AndroidProcess 设置 MagicObject 与 TryAutoSkill 在 ProcessInput 中互斥，首次锁定目标时 MagicObject 可能未更新）
            if (Config.开始挂机 && autoTarget != null)
                MapObject.MagicObject = autoTarget;

            // ！ 修复#10：预检技能冷却和魔法值，避免 UseMagic 内部每秒刷"该技能仍在冷却/没有足够的魔法值"提示
            var autoMagic = GameScene.Game.GetMagic(Config.挂机自动技能);
            if (autoMagic == null) return false;
            if (CEnvir.Now < autoMagic.NextCast) return true;   // 冷却中：等待不刷屏
            if (autoMagic.Cost > MapObject.User.CurrentMP) return true;   // 蓝不足：等待不刷屏

            // 只有当前未施法，并且队列为空时，才插入自动技能
            GameScene.Game.UseMagic(Config.挂机自动技能, autoTarget);

            // 增加施法延迟，增加容错量（游戏无施法加速默认是500ms，这里给600，100毫秒headroom不影响挂机效率但是增加大量的容错
            _nextAutoSkillTime = CEnvir.Now.AddMilliseconds(600);
            return true;
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _MapInfo = null;
                MapInfoChanged = null;

                _Animation = 0;
                AnimationChanged = null;

                MapButtons = 0;
                MapLocation = Point.Empty;
                Mining = false;
                MiningPoint = Point.Empty;
                MiningDirection = 0;


                if (FLayer != null)
                {
                    if (!FLayer.IsDisposed)
                        FLayer.Dispose();

                    FLayer = null;
                }

                if (LLayer != null)
                {
                    if (!LLayer.IsDisposed)
                        LLayer.Dispose();

                    LLayer = null;
                }

                Cells = null;

                Width = 0;
                Height = 0;

                MapInfoObjects.Clear();
                MapInfoObjects = null;

                Objects.Clear();
                Objects = null;

                Effects.Clear();
                Effects = null;
                ViewRangeX = 0;
                ViewRangeY = 0;
                OffSetX = 0;
                OffSetY = 0;
            }

        }

        #endregion

        public sealed class Floor : DXControl
        {
            public Floor()
            {
                IsControl = false;
            }

            #region Methods
            public void CheckTexture()
            {
                if (!TextureValid)
                    CreateTexture();
            }
            
            protected override void OnClearTexture()
            {
                base.OnClearTexture();

                int minX = Math.Max(0, User.CurrentLocation.X - OffSetX - 4), maxX = Math.Min(GameScene.Game.MapControl.Width - 1, User.CurrentLocation.X + OffSetX + 4);
                int minY = Math.Max(0, User.CurrentLocation.Y - OffSetY - 4), maxY = Math.Min(GameScene.Game.MapControl.Height - 1, User.CurrentLocation.Y + OffSetY + 4);

                // C79：地面层同样走亚像素 + Linear（该层整体重绘，直接落到自己的纹理上）

                for (int y = minY; y <= maxY; y++)
                {
                    if (y < 0) continue;
                    if (y >= GameScene.Game.MapControl.Height) break;

                    int drawY = (y - User.CurrentLocation.Y + OffSetY) * CellHeight - User.MovingOffSet.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        if (x < 0) continue;
                        if (x >= GameScene.Game.MapControl.Width) break;

                        int drawX = (x - User.CurrentLocation.X + OffSetX) * CellWidth - User.MovingOffSet.X;

                        Cell tile = GameScene.Game.MapControl.Cells[x, y];

                        if (y % 2 == 0 && x % 2 == 0)
                        {
                            MirLibrary library;
                            LibraryFile file;

                            if (!Libraries.KROrder.TryGetValue(tile.BackFile, out file)) continue;

                            if (!CEnvir.LibraryList.TryGetValue(file, out library)) continue;

                            library.Draw(tile.BackImage, drawX, drawY, Color.White, false, 1F, ImageType.Image);
                        }
                    }
                }

                for (int y = minY; y <= maxY; y++)
                {
                    int drawY = (y - User.CurrentLocation.Y + OffSetY + 1) * CellHeight - User.MovingOffSet.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        int drawX = (x - User.CurrentLocation.X + OffSetX) * CellWidth - User.MovingOffSet.X;

                        Cell cell = GameScene.Game.MapControl.Cells[x, y];

                        MirLibrary library;
                        LibraryFile file;

                        if (Libraries.KROrder.TryGetValue(cell.MiddleFile, out file) && file != LibraryFile.Tilesc && CEnvir.LibraryList.TryGetValue(file, out library))
                        {
                            int index = cell.MiddleImage - 1;

                            if (cell.MiddleAnimationFrame > 1 && cell.MiddleAnimationFrame < 255)
                                continue;//   index += GameScene.Game.MapControl.Animation % cell.MiddleAnimationFrame;

                            Size s = library.GetSize(index);

                            if ((s.Width == CellWidth && s.Height == CellHeight) || (s.Width == CellWidth*2 && s.Height == CellHeight*2))
                                library.Draw(index, drawX, drawY - CellHeight, Color.White, false, 1F, ImageType.Image);
                        }

                        
                        if (Libraries.KROrder.TryGetValue(cell.FrontFile, out file) && file != LibraryFile.Tilesc && CEnvir.LibraryList.TryGetValue(file, out library))
                        {
                            int index = cell.FrontImage - 1;

                            if (cell.FrontAnimationFrame > 1 && cell.FrontAnimationFrame < 255)
                                continue;//  index += GameScene.Game.MapControl.Animation % cell.FrontAnimationFrame;

                                Size s = library.GetSize(index);

                            if ((s.Width == CellWidth && s.Height == CellHeight) || (s.Width == CellWidth*2 && s.Height == CellHeight*2))
                                library.Draw(index, drawX, drawY - CellHeight, Color.White, false, 1F, ImageType.Image);
                        }
                    }
                }


            }

            public override void Draw()
            {
            }
            protected override void DrawControl()
            {
            }

            #endregion
        }

        public sealed class Light : DXControl
        {
            public Light()
            {
                IsControl = false;
                BackColour = Color.FromArgb(15, 15, 15);
            }

            #region Methods

            public void CheckTexture()
            {
                CreateTexture();
            }

            protected override void OnClearTexture()
            {
                base.OnClearTexture();

                if (MapObject.User.Dead)
                {
                    DXManager.Device.Clear(ClearFlags.Target, Color.IndianRed, 0, 0);
                    return;
                }

                DXManager.SetBlend(true);
                DXManager.Device.SetRenderState(RenderState.SourceBlend, Blend.SourceAlpha);


                const float lightScale = 0.02F; //Players/Monsters
                const float baseSize = 0.1F;
                
                float fX;
                float fY;

                if ((MapObject.User.Poison & PoisonType.Abyss) == PoisonType.Abyss)
                {
                    DXManager.Device.Clear(ClearFlags.Target, Color.Black, 0, 0);

                    float scale = baseSize + 4  * lightScale;

                    fX = (OffSetX + MapObject.User.CurrentLocation.X - User.CurrentLocation.X) * CellWidth  + CellWidth / 2;
                    fY = (OffSetY + MapObject.User.CurrentLocation.Y - User.CurrentLocation.Y) * CellHeight;

                    fX -= (DXManager.LightWidth * scale) / 2;
                    fY -= (DXManager.LightHeight * scale) / 2;

                    fX /= scale;
                    fY /= scale;

                    DXManager.Sprite.Transform = Matrix.Scaling(scale, scale, 1);

                    DXManager.Sprite.Draw(DXManager.LightTexture, Vector3.Zero, new Vector3(fX, fY, 0), Color.White);

                    DXManager.Sprite.Transform = Matrix.Identity;

                    DXManager.SetBlend(false);
                    
                    MapObject.User.AbyssEffect.Draw();
                    return;
                }


                foreach (MapObject ob in GameScene.Game.MapControl.Objects)
                {
                    if (ob.Light > 0 && (!ob.Dead || ob == MapObject.User || ob.Race == ObjectType.Spell))
                    {
                        float scale = baseSize + ob.Light * 2 * lightScale;

                        fX = (OffSetX + ob.CurrentLocation.X - User.CurrentLocation.X) * CellWidth + ob.MovingOffSet.X - User.MovingOffSet.X + CellWidth / 2;
                        fY = (OffSetY + ob.CurrentLocation.Y - User.CurrentLocation.Y) * CellHeight + ob.MovingOffSet.Y - User.MovingOffSet.Y;

                        fX -= (DXManager.LightWidth * scale) / 2;
                        fY -= (DXManager.LightHeight * scale) / 2;

                        fX /= scale;
                        fY /= scale;

                        DXManager.Sprite.Transform = Matrix.Scaling(scale, scale, 1);

                        DXManager.Sprite.Draw(DXManager.LightTexture, Vector3.Zero, new Vector3(fX, fY, 0), ob.LightColour);

                        DXManager.Sprite.Transform = Matrix.Identity;
                    }
                }

                foreach (MirEffect ob in GameScene.Game.MapControl.Effects)
                {
                    float frameLight = ob.FrameLight;

                    if (frameLight > 0)
                    {
                        float scale = baseSize + frameLight * 2 * lightScale / 5;

                        fX = ob.DrawX + CellWidth / 2;
                        fY = ob.DrawY + CellHeight / 2;

                        fX -= (DXManager.LightWidth * scale) / 2;
                        fY -= (DXManager.LightHeight * scale) / 2;

                        fX /= scale;
                        fY /= scale;

                        DXManager.Sprite.Transform = Matrix.Scaling(scale, scale, 1);

                        DXManager.Sprite.Draw(DXManager.LightTexture, Vector3.Zero, new Vector3(fX, fY, 0), ob.FrameLightColour);

                        DXManager.Sprite.Transform = Matrix.Identity;
                    }
                }

                int minX = Math.Max(0, User.CurrentLocation.X - OffSetX - 15), maxX = Math.Min(GameScene.Game.MapControl.Width - 1, User.CurrentLocation.X + OffSetX + 15);
                int minY = Math.Max(0, User.CurrentLocation.Y - OffSetY - 15), maxY = Math.Min(GameScene.Game.MapControl.Height - 1, User.CurrentLocation.Y + OffSetY + 15);

                for (int y = minY; y <= maxY; y++)
                {
                    if (y < 0) continue;
                    if (y >= GameScene.Game.MapControl.Height) break;

                    int drawY = (y - User.CurrentLocation.Y + OffSetY)*CellHeight - User.MovingOffSet.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        if (x < 0) continue;
                        if (x >= GameScene.Game.MapControl.Width) break;

                        int drawX = (x - User.CurrentLocation.X + OffSetX)*CellWidth - User.MovingOffSet.X;

                        Cell tile = GameScene.Game.MapControl.Cells[x, y];

                        if (tile.Light == 0) continue;

                        float scale = baseSize + tile.Light * 30 * lightScale;

                        fX = drawX + CellWidth / 2;
                        fY = drawY  + CellHeight / 2;

                        fX -= DXManager.LightWidth * scale / 2;
                        fY -= DXManager.LightHeight * scale / 2;

                        fX /= scale;
                        fY /= scale;

                        DXManager.Sprite.Transform = Matrix.Scaling(scale, scale, 1);

                        DXManager.Sprite.Draw(DXManager.LightTexture, Vector3.Zero, new Vector3(fX, fY, 0), Color.White);

                        DXManager.Sprite.Transform = Matrix.Identity;
                    }
                }


                DXManager.SetBlend(false);
            }

            public void UpdateLights()
            {
                if (Config.免蜡烛)
                {
                    BackColour = Color.White;
                    Visible = true;
                    return;
                }

                switch (GameScene.Game.MapControl.MapInfo.Light)
                {
                    case LightSetting.Default:
                        byte shading = (byte) (255*GameScene.Game.DayTime);
                        BackColour = Color.FromArgb(shading, shading, shading);
                        Visible = true;
                        break;
                    case LightSetting.Night:
                        BackColour = Color.FromArgb(15, 15, 15);
                        Visible = true;
                        break;
                    case LightSetting.Light:
                        Visible = MapObject.User != null && (MapObject.User.Poison & PoisonType.Abyss) != PoisonType.Abyss;
                        break;
                }

            }
            protected override void DrawControl()
            {
            }

            public override void Draw()
            {
            }
            #endregion
        }
    }

    public sealed class Cell
    {
        public int BackFile;
        public int BackImage;

        public int MiddleFile;
        public int MiddleImage;

        public int FrontFile;
        public int FrontImage;

        public int FrontAnimationFrame;
        public int FrontAnimationTick;

        public int MiddleAnimationFrame;
        public int MiddleAnimationTick;

        public int Light;

        public bool Flag;

        public List<MapObject> Objects;

        public bool Blocking()
        {
            if (Objects != null)
            {
                foreach (MapObject ob in Objects)
                    if (ob.Blocking) return true;
            }

            return Flag;
        }

        public void AddObject(MapObject ob)
        {
            if (Objects == null)
                Objects = new List<MapObject>();

            // ！ ③ 防重复登记：同一对象重复 AddObject 会在一张格子里堆同名项，只增不减，
            // 之后 Blocking() 每次都要多扫一遍，长挂同一张图会越来越慢
            if (ob.CurrentCell != null && ob.CurrentCell != this)
                ob.CurrentCell.RemoveObject(ob);

            if (!Objects.Contains(ob))
            {
                if (ob.Race == ObjectType.Spell)
                    Objects.Insert(0, ob);
                else
                    Objects.Add(ob);
            }

            ob.CurrentCell = this;
        }

        public void RemoveObject(MapObject ob)
        {
            // ！ ③ 修复：空表保护 + 清掉所有重复项 + 只有确实是本格登记才清引用
            if (Objects == null)
            {
                if (ob.CurrentCell == this) ob.CurrentCell = null;
                return;
            }

            while (Objects.Remove(ob)) { }

            if (Objects.Count == 0)
                Objects = null;

            if (ob.CurrentCell == this)
                ob.CurrentCell = null;
        }
    }

}
