using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Scenes;
using Client.Scenes.Views;
using Library;
using Library.SystemModels;
using SlimDX;
using SlimDX.Direct3D9;
using Frame = Library.Frame;

namespace Client.Models
{
    public abstract class MapObject
    {
        public static SortedDictionary<string, List<DXLabel>> NameLabels { get; private set; } = new SortedDictionary<string, List<DXLabel>>();
        public static List<DXLabel> ChatLabels = new List<DXLabel>();

        public static UserObject User => GameScene.Game.User;
        
        public static MapObject MouseObject
        {
            get { return GameScene.Game.MouseObject; }
            set
            {
                if (GameScene.Game.MouseObject == value) return;

                GameScene.Game.MouseObject = value;
                //GameScene.Game.HuntingLogPanel.MouseMonsterIndex = value?.MonsterIndex ?? 0;
                GameScene.Game.MapControl.TextureValid = false;
            }
        }
        public static MapObject TargetObject
        {
            get { return GameScene.Game.TargetObject; }
            set
            {
                if (GameScene.Game.TargetObject == value) return;

                GameScene.Game.TargetObject = value;
                //if (value != null) GameScene.Game.OldTargetObjectID = value.ObjectID;
                GameScene.Game.MapControl.TextureValid = false;
            }
        }
        public static MapObject MagicObject
        {
            get { return GameScene.Game.MagicObject; }
            set
            {
                if (GameScene.Game.MagicObject == value) return;

                GameScene.Game.MagicObject = value;
                //if (value != null) GameScene.Game.OldTargetObjectID = value.ObjectID;
                GameScene.Game.MapControl.TextureValid = false;
            }
        }

        public static Texture ShadowTexture;

        public abstract ObjectType Race { get; }
        public virtual bool Blocking => Visible && !Dead;
        public bool Visible = true;

        public uint ObjectID;

        public virtual int Level { get; set; }
        public virtual int CurrentHP { get; set; }
        public virtual int CurrentMP { get; set; }

        public uint AttackerID;

        public MagicType MagicType { get; set; }
        public Element AttackElement;
        public List<MapObject> AttackTargets;
        public List<Point> MagicLocations;
        public bool MagicCast;
        public DateTime SpellEffectTime { get; set; }
        public MirGender Gender;
        public bool MiningEffect;
       
        /// <summary>地狱魔焰落点：一团巨型旋风原地旋转、逐渐扩大，后段淡出消失。</summary>
        public static void PlayTempestEffect(Point center)
        {
            Color tempestColour = Globals.PhantomColour;

            // 外层大旋风：1.0 撑到 3.0 倍
            MirEffect outer = new ScalingEffect(1040, 16, TimeSpan.FromMilliseconds(85), LibraryFile.MagicEx, 10, 35, tempestColour, 1.0F, 3.0F)
            {
                Blend = true,
                DrawColour = tempestColour,
                MapTarget = center,
            };
            outer.Process();

            // 内层反向旋风：更慢更小，双层旋转
            MirEffect inner = new ScalingEffect(1030, 10, TimeSpan.FromMilliseconds(140), LibraryFile.MagicEx, 0, 0, tempestColour, 0.7F, 2.0F)
            {
                Blend = true,
                DrawColour = tempestColour,
                MapTarget = center,
                Reversed = true,
            };
            inner.Process();
        }

        /// <summary>范围技能的几何中心（取所有格点平均），用于把范围特效合成一个整体。</summary>
        public Point GetMagicCenter()
        {
            if (MagicLocations == null || MagicLocations.Count == 0) return CurrentLocation;

            int x = 0;
            int y = 0;

            foreach (Point p in MagicLocations)
            {
                x += p.X;
                y += p.Y;
            }

            return new Point(x / MagicLocations.Count, y / MagicLocations.Count);
        }

        public Point CurrentLocation
        {
            get { return _CurrentLocation; }
            set
            {
                if (_CurrentLocation == value) return;

                _CurrentLocation = value;

                LocationChanged();
            }
        }
        private Point _CurrentLocation;
        public Cell CurrentCell;

        /// <summary>
        /// ！ ③ 是否已经挂到 MapControl.Objects 上。
        /// 构造阶段会先设置 CurrentLocation 再 AddObject，这段窗口里不能往格子里登记自己，
        /// 否则会在格子里留下"不在 Objects 里的幽灵"（那格永远 Blocking = true）。
        /// </summary>
        public bool AddedToMap;

        public MirDirection Direction;

        public virtual string Name
        {
            get { return _Name; }
            set
            {
                if (_Name == value) return;
                
                _Name = value;

                NameChanged();
            }
        }
        private string _Name;

        public virtual string Title
        {
            get { return _Title; }
            set
            {
                if (_Title == value) return;

                _Title = value;

                NameChanged();
            }
        }
        private string _Title;

        public string PetOwner
        {
            get { return _PetOwner; }
            set
            {
                if (_PetOwner == value) return;

                _PetOwner = value;

                NameChanged();
            }
        }
        private string _PetOwner;


        public Color NameColour
        {
            get
            {
                if (Race != ObjectType.Player) return _NameColour;
                
                foreach (CastleInfo castle in GameScene.Game.ConquestWars)
                {
                    if (castle.Map != GameScene.Game.MapControl.MapInfo) continue;

                    if (User.Title == Title) return Color.DarkCyan;

                    return Color.OrangeRed;
                }

                if (GameScene.Game.GuildWars.Count == 0) return _NameColour;

                if (User.Title == Title) return Color.DarkCyan;
                
                if (GameScene.Game.GuildWars.Contains(Title)) return Color.OrangeRed;

                return _NameColour;
            }
            set
            {
                if (_NameColour == value) return;
                
                _NameColour = value;

                NameChanged();
            }
        }
        private Color _NameColour;
        
        public DateTime ChatTime;

        private DateTime PoisonSwitchTime { get; set; } = DateTime.MinValue;
        private Color LastPoisonColor { get; set; } = Color.White;

        public DXLabel NameLabel { get;protected set; }
        public DXLabel ChatLabel, TitleNameLabel;
        public DXLabel SuperCriticalLabel;
        public DateTime SuperCriticalTime = DateTime.MinValue;
        public DateTime SuperCriticalStart = DateTime.MinValue;
        public List<DamageInfo> DamageList = new List<DamageInfo>();
        public List<MirEffect> Effects = new List<MirEffect>();

        public List<BuffType> VisibleBuffs = new List<BuffType>();
        public PoisonType Poison;

        public int MoveDistance;
        public int DrawFrame
        {
            get { return _DrawFrame; }
            set
            {
                if (_DrawFrame == value) return;
                
                _DrawFrame = value;
                DrawFrameChanged();
            }
        }
        private int _DrawFrame;

        public int FrameIndex
        {
            get { return _FrameIndex; }
            set
            {
                if (_FrameIndex == value) return;
                
                _FrameIndex = value;
                FrameIndexChanged();
            }
        }
        private int _FrameIndex;
        
        public int DrawX;
        public int DrawY;

        public DateTime DrawHealthTime, StanceTime;
        
        private Point _MovingOffSet;
        public Point MovingOffSet
        {
            get
            {
                return _MovingOffSet;
            }
            set
            {
                if (_MovingOffSet == value) return;

                _MovingOffSet = value;
                MovingOffSetChanged();
            }
        }


        // 3.0.0.156-C80：与 MovingOffSet 同源、但不取整的小数偏移。
        // 只供地图大件图块（树/建筑等非整格图）做真亚像素绘制，角色/怪物/UI 仍用整数 MovingOffSet。
        public float RenderOffX;
        public float RenderOffY;

        public int Light;
        public float Opacity = 1F;
        public Color LightColour = Globals.NoneColour;

        public MirEffect MagicShieldEffect, WraithGripEffect, WraithGripEffect2, AssaultEffect, CelestialLightEffect, LifeStealEffect, SilenceEffect, BlindEffect, AbyssEffect, DragonRepulseEffect, DragonRepulseEffect1,
                         RankingEffect, DeveloperEffect, FrostBiteEffect, InfectionEffect, TianmofutiEffect, BurnEffect;

        public bool CanShowWraithGrip = true;

        // 魔光盾：同样是 BuffType.MagicShield，但盾球画成紫色（区别于蓝色魔法盾）
        public bool PurpleShield;
        public bool SuperiorShield;     // 护身法盾/道力魔盾(242)：魔法盾最高级表现——白亮常驻盾球
        public static readonly Color PurpleShieldColour = Color.FromArgb(255, 168, 88, 255);


        public bool Skeleton;

        public bool Dead
        {
            get { return _Dead; }
            set
            {
                if (_Dead == value) return;
                
                _Dead = value;

                DeadChanged();
            }
        }
        private bool _Dead;

        public virtual Stats Stats { get; set; }

        public bool Interupt;
        public MirAction CurrentAction;
        public MirAnimation CurrentAnimation;
        public Frame CurrentFrame;
        public DateTime FrameStart;
        public Dictionary<MirAnimation, Frame> Frames { get; set; }
        public Color DrawColour { get; set; }

        public Color DefaultColour = Color.White;

        public virtual int RenderY
        {
            get
            {
                if (MovingOffSet.IsEmpty)
                    return CurrentLocation.Y;

                switch (Direction)
                {
                    case MirDirection.Up:
                    case MirDirection.UpRight:
                    case MirDirection.UpLeft:
                        return CurrentLocation.Y + MoveDistance;
                    default:
                        return CurrentLocation.Y;
                }
            }

        }
        
        public static int CellWidth => MapControl.CellWidth;
        public static int CellHeight => MapControl.CellHeight;
        public static int OffSetX => MapControl.OffSetX;
        public static int OffSetY => MapControl.OffSetY;

        public List<ObjectAction> ActionQueue { get; } = new List<ObjectAction>();

        
        public virtual void Process()
        {
            for (int i = Effects.Count - 1; i >= 0; i--)
            {
                if (Effects[i].IsRemoved)
                    Effects.RemoveAt(i);
            }

            DamageInfo previous = null;
            for (int index = 0; index < DamageList.Count; index++)
            {
                DamageInfo damageInfo = DamageList[index];
                if (DamageList.Count - index > 3 && CEnvir.Now - damageInfo.StartTime > damageInfo.AppearDelay && CEnvir.Now - damageInfo.StartTime < damageInfo.AppearDelay + damageInfo.ShowDelay)
                    damageInfo.StartTime = CEnvir.Now - damageInfo.AppearDelay - damageInfo.ShowDelay;


                damageInfo.Process(previous);

                previous = damageInfo;
            }

            for (int i = DamageList.Count - 1; i >= 0; i--)
            {
                if (!DamageList[i].Visible)
                    DamageList.RemoveAt(i);
            }
            UpdateFrame();

            DrawX = CurrentLocation.X - User.CurrentLocation.X + MapControl.OffSetX;
            DrawY = CurrentLocation.Y - User.CurrentLocation.Y + MapControl.OffSetY;

            DrawX *= MapControl.CellWidth;
            DrawY *= MapControl.CellHeight;
            

            if (this != User)
            {
                DrawX += MovingOffSet.X - User.MovingOffSet.X;
                DrawY += MovingOffSet.Y - User.MovingOffSet.Y;
            }

            bool hasRed = (Poison & PoisonType.Red) == PoisonType.Red;
            bool hasGreen = (Poison & PoisonType.Green) == PoisonType.Green;

            if (hasRed && hasGreen)
            {
                if (CEnvir.Now > PoisonSwitchTime)
                {
                    PoisonSwitchTime = CEnvir.Now.AddSeconds(3);
                    if (LastPoisonColor == Color.IndianRed)
                        DrawColour = LastPoisonColor = Color.SeaGreen;
                    else
                        DrawColour = LastPoisonColor = Color.IndianRed;
                }
            }
            else if (hasRed)
                DrawColour = LastPoisonColor = Color.IndianRed;
            else if (hasGreen)
                DrawColour = LastPoisonColor = Color.SeaGreen;
            else DrawColour = DefaultColour;

            if ((Poison & PoisonType.Slow) == PoisonType.Slow)
                DrawColour = Color.CornflowerBlue;

            if ((Poison & PoisonType.Paralysis) == PoisonType.Paralysis)
                DrawColour = Color.DimGray;
            
            if ((Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip)
            {
                if (CanShowWraithGrip && WraithGripEffect == null)
                    WraithGripCreate();
            }
            else
            {
                if (WraithGripEffect != null)
                    WraithGripEnd();
            }

            if ((Poison & PoisonType.Silenced) == PoisonType.Silenced)
            {
                if (SilenceEffect == null)
                    SilenceCreate();
            }
            else
            {
                if (SilenceEffect != null)
                    SilenceEnd();
            }


            if ((Poison & PoisonType.Abyss) == PoisonType.Abyss)
            {
                if (BlindEffect == null)
                    BlindCreate();
            }
            else
            {
                if (BlindEffect != null)
                    BlindEnd();
            }

            if ((Poison & PoisonType.Infection) == PoisonType.Infection)
            {
                if (InfectionEffect == null)
                    InfectionCreate();
            }
            else
            {
                if (InfectionEffect != null)
                    InfectionEnd();
            }

            if ((Poison & PoisonType.HellFire) == PoisonType.HellFire)
            {
                if (BurnEffect == null)
                    BurnCreate();
            }
            else
            {
                if (BurnEffect != null)
                    BurnEnd();
            }

            if (VisibleBuffs.Contains(BuffType.Invisibility) || VisibleBuffs.Contains(BuffType.Cloak) || VisibleBuffs.Contains(BuffType.Transparency))
                Opacity = 0.5f;
            else
                Opacity = 1f;

            if (VisibleBuffs.Contains(BuffType.MagicShield) || VisibleBuffs.Contains(BuffType.ShieldOfPreservation) || VisibleBuffs.Contains(BuffType.SuperiorMagicShield))
            {
                PurpleShield = VisibleBuffs.Contains(BuffType.ShieldOfPreservation);   // 登录/重连后也按 buff 类型还原紫色
                SuperiorShield = VisibleBuffs.Contains(BuffType.SuperiorMagicShield); // 护身法盾：最高级白亮盾球
                if (MagicShieldEffect == null)
                    MagicShieldCreate();
            }
            else if (MagicShieldEffect != null)
                MagicShieldEnd();


            if (VisibleBuffs.Contains(BuffType.Developer))
            {
                if (RankingEffect != null)
                    RankingEnd();

                if (DeveloperEffect == null)
                    DeveloperCreate();
            }
            else
            {
                if (DeveloperEffect != null)
                    DeveloperEnd();

                if (VisibleBuffs.Contains(BuffType.Ranking))
                {
                    if (RankingEffect == null)
                        RankingCreate();
                }
                else if (RankingEffect != null)
                    RankingEnd();
            }


            if (VisibleBuffs.Contains(BuffType.LifeSteal))
            {
                if (LifeStealEffect == null)
                    LifeStealCreate();
            }
            else if (LifeStealEffect != null)
                LifeStealEnd();

            if (VisibleBuffs.Contains(BuffType.CelestialLight))
            {
                if (CelestialLightEffect == null)
                    CelestialLightCreate();
            }
            else if (CelestialLightEffect != null)
                CelestialLightEnd();

            if (VisibleBuffs.Contains(BuffType.FrostBite))
            {
                if (FrostBiteEffect == null)
                    FrostBiteCreate();
            }
            else if (FrostBiteEffect != null)
                FrostBiteEnd();

            // 苍龙护体（服务端 BuffType 501，客户端 Library 枚举未含，走常量）
            if (VisibleBuffs.Contains((BuffType)501))
            {
                if (TianmofutiEffect == null)
                    TianmofutiCreate();
            }
            else if (TianmofutiEffect != null)
                TianmofutiEnd();

        }
        public virtual void UpdateFrame()
        {
            if (Frames == null || CurrentFrame == null) return;

            // 3.0.0.175-C115：多格移动（跑动 Distance=2）不再"双倍速"播放。
            // 服务端一包 2 格、客户端 Running 6×150ms=900ms，本来和服务端 ~917ms 是对齐的；
            // 但只要动作队列里堆了 1 个包，GetFrame 的 doubleSpeed 就把 900ms 压成 450ms，
            // 大圣于是"嗖"地闪 2 格、站着等半秒、再闪一次 —— 用户看到的"跑动闪现"就是它。
            bool doubleSpeed = (this != User || GameScene.Game.Observer) && ActionQueue.Count > 1 && MoveDistance <= 1;

            switch (CurrentAction)
            {
                case MirAction.Moving:
                case MirAction.Pushed:
                    if (!GameScene.Game.MoveFrame)
                    {
                        // 3.0.0.129 画面平滑：全局移动节拍 100ms 一次、行走帧 150ms，
                        // 原来节拍之间位移一次都不重算，屏幕就是每 150ms 整幅地图“啪”地跳一格（8px）。
                        // 这里在非节拍的渲染帧上只推亚帧位移，不推进动作、不改帧索引。
                        int smoothFrame = CurrentFrame.GetFrame(FrameStart, CEnvir.Now, doubleSpeed);
                        if (smoothFrame >= CurrentFrame.FrameCount)
                            smoothFrame = CurrentFrame.FrameCount - 1;
                        UpdateMovingOffSet(ref smoothFrame);
                        return;
                    }
                    break;
                case MirAction.Dead:
                    if (Visible && Config.清理尸体)
                    {
                        Visible = false;
                        ClearEffects();
                        break;
                    }
                    else if (!Visible && !Config.清理尸体)
                    {
                        Visible = true;
                        break;
                    }
                    break;
            }
            
            int frame = CurrentFrame.GetFrame(FrameStart, CEnvir.Now, doubleSpeed);

            if (frame == CurrentFrame.FrameCount || (Interupt && ActionQueue.Count > 0))
            {
                DoNextAction();
                frame = CurrentFrame.GetFrame(FrameStart, CEnvir.Now, doubleSpeed);
                if (frame == CurrentFrame.FrameCount)
                    frame -= 1;
            }
            
            UpdateMovingOffSet(ref frame);

            FrameIndex = frame;
            DrawFrame = FrameIndex + CurrentFrame.StartIndex + CurrentFrame.OffSet * (int)Direction;

        }

        /// <summary>
        /// 3.0.0.129 平滑移动：按「已过去的真实时间」连续计算亚格偏移，
        /// 取代原来「每推进一步就固定跳 CellWidth/FrameCount（48/6=8px）」的离散写法。
        /// 原写法在 100ms 全局节拍上刷新、行走帧 150ms，屏幕上就是每 150ms 整幅地图跳一格；
        /// 现在每个渲染帧都能算出中间位置，滚动连续，且不再强取偶数像素（x -= x % 2）。
        /// frame 会被改写为实际用于绘制的帧索引（Reversed / Pushed 规则与原逻辑保持一致）。
        /// </summary>
        protected void UpdateMovingOffSet(ref int frame)
        {
            int x = 0, y = 0;
            float fx = 0F, fy = 0F;

            switch (CurrentAction)
            {
                case MirAction.Moving:
                case MirAction.Pushed:
                    {
                        int count = CurrentFrame.FrameCount;
                        var delays = CurrentFrame.Delays;

                        double total = 0, passed = 0, frameLength = 0;

                        for (int i = 0; i < delays.Length; i++)
                        {
                            total += delays[i].TotalMilliseconds;

                            if (i < frame)
                                passed += delays[i].TotalMilliseconds;
                            else if (i == frame)
                                frameLength = delays[i].TotalMilliseconds;
                        }

                        if (total <= 0 || count <= 0 || frame < 0 || frame >= count)
                            break;

                        double inFrame = (CEnvir.Now - FrameStart).TotalMilliseconds - passed;
                        if (frameLength > 0)
                            inFrame = Math.Min(frameLength, Math.Max(0, inFrame));
                        else
                            inFrame = 0;

                        // 0 = 刚起步（还在上一格），1 = 整格走完
                        double progress = (passed + inFrame) / total;
                        double remain = 1.0 - Math.Min(1.0, Math.Max(0.0, progress));

                        int sx = 0, sy = 0;
                        switch (Direction)
                        {
                            case MirDirection.Up: sy = 1; break;
                            case MirDirection.UpRight: sx = -1; sy = 1; break;
                            case MirDirection.Right: sx = -1; break;
                            case MirDirection.DownRight: sx = -1; sy = -1; break;
                            case MirDirection.Down: sy = -1; break;
                            case MirDirection.DownLeft: sx = 1; sy = -1; break;
                            case MirDirection.Left: sx = 1; break;
                            case MirDirection.UpLeft: sx = 1; sy = 1; break;
                        }

                        x = (int)Math.Round(sx * CellWidth * MoveDistance * remain);
                        y = (int)Math.Round(sy * CellHeight * MoveDistance * remain);
                        // 3.0.0.156-C80：保留未取整的小数偏移，地图大件图块据此做亚像素平移
                        fx = (float)(sx * CellWidth * MoveDistance * remain);
                        fy = (float)(sy * CellHeight * MoveDistance * remain);
                    }
                    break;
            }

            if (CurrentFrame.Reversed)
            {
                frame = CurrentFrame.FrameCount - frame - 1;
                x *= -1;
                y *= -1;
                fx *= -1F;
                fy *= -1F;
            }

            MovingOffSet = new Point(x, y);
            RenderOffX = fx;
            RenderOffY = fy;

            if (Race == ObjectType.Player && CurrentAction == MirAction.Pushed)
                frame = 0;
        }

        public abstract void SetAnimation(ObjectAction action);
        public virtual void SetFrame(ObjectAction action)
        {
            SetAnimation(action);
            
            FrameIndex = -1;
            CurrentAction = action.Action;
            FrameStart = CEnvir.Now;

            switch (action.Action)
            {
                case MirAction.Standing:
                case MirAction.Dead:
                    Interupt = true;
                    break;
                default:
                    Interupt = false;
                    break;
            }
        }
        public void PlaySpellEffect()
        {
            if (CEnvir.Now < SpellEffectTime) return;
            SpellEffectTime = CEnvir.Now.AddMilliseconds(350);

            MirEffect spell;

            switch (MagicType)
            {
                // P6 新技能施法表现（一比一移植精修客户端 MapObject 施法 switch）：
                // 125 明王降世 / 126 魔魂天咒 / 127 苍龙护体
                case (MagicType)125:   // 明王降世：MagicEx5 帧 100 起 10 帧，金色爆裂罩身
                    spell = new MirEffect(100, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 60, 60, Globals.FireColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.DefianceStart);
                    break;

                case (MagicType)126:   // 魔魂天咒：近身腿光 + 三条线上推进的雷电波（覆盖 12 格攻击区）
                    spell = new MirEffect(100, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx6, 0, 0, Globals.LightningColour)
                    {
                        Blend = true,
                        Target = this,
                        Direction = Direction,
                    };
                    spell.Process();
                    {
                        // 所有方向都只偏 1 档：正前一道 + 左右各斜前一道（偏 2 档会变成身体正左右直飞，是之前的方向 bug）
                        int waveSide = 1;

                        MirDirection[] waveDirs = new MirDirection[]
                        {
                            Direction,
                            Functions.ShiftDirection(Direction, -waveSide),
                            Functions.ShiftDirection(Direction, waveSide),
                        };

                        foreach (MirDirection waveDir in waveDirs)
                        {
                            Point waveEnd = Functions.Move(CurrentLocation, waveDir, 12);

                            // Magic.Zl 130 起是稀疏分段（150/160/180/190/210/220 都是空帧），
                            // 而 MirProjectile 默认按 16 方向 * Skip 取帧，等于每个方向取到不同条目甚至空帧 → 形状不一、缺波。
                            // 这里把 Skip 固定 0：所有方向共用同一套 130-139，波形统一、绝不缺帧，方向只体现在推进轨迹上。
                            Effects.Add(new MirProjectile(130, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.LightningColour, CurrentLocation, 50)
                            {
                                Blend = true,
                                DrawColour = Globals.LightningColour,
                                MapTarget = waveEnd,
                                Skip = 0,
                                Has16Directions = false,
                            });
                        }
                    }
                    break;

                case (MagicType)127:   // 苍龙护体：MagicEx2 帧 2700 起 20 帧（精修 2650 段合并入库）
                    spell = new MirEffect(2700, 20, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 10, 35, Globals.PhantomColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;

                case MagicType.SuperiorMagicShield:   // 护身法盾 / 道力魔盾(242)：MagicEx2 1900 起 17 帧 60ms（还原：施法动画 + 生效期间罩体）
                    spell = new MirEffect(1900, 17, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 10, 35, Globals.FireColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;

                case MagicType.Neutralize:             // 锁魂术(340)：MagicEx7 300 起 4 帧 80ms，弹道飞向目标
                    foreach (Point point in MagicLocations)
                    {
                        Effects.Add(spell = new MirProjectile(300, 4, TimeSpan.FromMilliseconds(80), LibraryFile.MagicEx7, 35, 35, Globals.FireColour, CurrentLocation)
                        {
                            Blend = true,
                            MapTarget = point,
                        });
                        spell.Process();
                    }

                    foreach (MapObject attackTarget in AttackTargets)
                    {
                        Effects.Add(spell = new MirProjectile(300, 4, TimeSpan.FromMilliseconds(80), LibraryFile.MagicEx7, 35, 35, Globals.FireColour, CurrentLocation)
                        {
                            Blend = true,
                            Target = attackTarget,
                        });
                        spell.Process();
                    }
                    break;

                case MagicType.ChangeOfSeasons:         // 心机一转(423)：掌心血色起手 + 目标身上血色刀光撕裂
                    spell = new MirEffect(940, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Color.Crimson)
                    {
                        Blend = true,
                        BlendRate = 0.85F,
                        DrawColour = Color.Crimson,
                        Target = this,
                    };
                    spell.Process();

                    if (AttackTargets != null)
                    {
                        foreach (MapObject attackTarget in AttackTargets)
                        {
                            if (attackTarget == null || attackTarget.Dead) continue;

                            spell = new MirEffect(1780, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 20, 70, Color.Crimson)
                            {
                                Blend = true,
                                BlendRate = 0.9F,
                                DrawColour = Color.Crimson,
                                Target = attackTarget,
                            };
                            spell.Process();
                        }
                    }

                    DXSoundManager.Play(SoundIndex.BladeStorm);
                    break;

                case MagicType.DarkSoulPrison:          // 黑暗囚笼(342)：精修原版——施法瞬间罩在施法者身上的 9 帧暗色冲击（MagicEx6 600 起，10/35 偏移）
                    spell = new MirEffect(600, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx6, 10, 35, Globals.DarkColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.DarkSoulPrison);
                    break;

                case MagicType.Concentration:           // 激励(441)：MagicEx5 300 起 15 帧 100ms
                    spell = new MirEffect(300, 15, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 10, 35, Globals.DarkColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.Concentration);
                    break;

                case MagicType.SwordOfVengeance:        // 业火(442)：MagicEx6 900 起 10 帧 100ms，落点爆炸
                    foreach (Point point in MagicLocations)
                    {
                        spell = new MirEffect(900, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx6, 50, 80, Globals.FireColour)
                        {
                            Blend = true,
                            MapTarget = point,
                        };
                        spell.Process();
                    }
                    DXSoundManager.Play(SoundIndex.IceStormStart);
                    break;

                case MagicType.LiuxingHuoyu:            // 流星火雨(243)：MagicEx5 5880 起 30 帧，逐落点流星砸地
                    // 帧间隔 150ms 只有 6.7fps，肉眼就是一顿一顿；这套帧是 512~1024 的大图，
                    // 压缩到 55ms（≈18fps）既能明显变顺，也不会让总时长被拉得太长。
                    foreach (Point point in MagicLocations)
                    {
                        spell = new MirEffect(5880, 30, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx5, 50, 80, Globals.FireColour)
                        {
                            Blend = true,
                            MapTarget = point,
                        };
                        spell.Process();
                    }
                    DXSoundManager.Play(SoundIndex.FireBallEnd);
                    break;

                case MagicType.Zhaohuandashen:          // 大圣召唤术(343)：Magic 帧 2370 起 20 帧 60ms，紫气罩身
                    spell = new MirEffect(2370, 20, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.NoneColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.Laosunlaiye);
                    break;

                case MagicType.Xuanlonghuansha:         // 旋龙幻杀(444)：MagicEx5 5300 起 40 帧 50ms，周身旋龙
                    spell = new MirEffect(5300, 40, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx5, 20, 70, Globals.FireColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.Xuanlonghuansha);
                    DXSoundManager.Play(SoundIndex.Xuanlonghuansha1);
                    break;

                case (MagicType)128:   // 神力爆发：金色气浪自脚下爆发，套用大圣召唤的 20 帧气浪并染成金色
                    spell = new MirEffect(2370, 20, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Color.Gold)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;

                case MagicType.SwirlingBlade:
                    spell = new MirEffect(435, 20, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)                    {
                        Blend = true,
                        MapTarget = CurrentLocation,
                    };
                    spell.Process();
                    // 旋风斩：旋转风呼啸（M74-1 旋风），不用爆破感 SwiftBladeEnd
                    DXSoundManager.Play(SoundIndex.CycloneStart);
                    break;

                case MagicType.MaelstromBlade:
                    // 屠龙斩落点在前方 3 格（与服务端 GetCells(Move(dir,3), 0, 3) 对齐）
                    spell = new MirEffect(560, 20, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)
                    {
                        Blend = true,
                        MapTarget = Functions.Move(CurrentLocation, Direction, 3),
                    };
                    spell.Process();
                    // 屠龙斩：厚重斩击（龙起音），不用爆破感 SwiftBladeEnd
                    DXSoundManager.Play(SoundIndex.DragonRise);
                    break;

                case MagicType.ReigningStep:
                    // 君临步：8 方向各一套「3~4 道波 + 拖尾」素材，每道波单独按冲刺方向绘制
                    PlayStepEffect(CurrentLocation, Direction);
                    break;

                case MagicType.MirrorImage:
                    // 分身术：拉出半透明幻影分身，数量按本人修炼等级 0/1/2/3 级 → 1/2/3/3 个（他人视角固定 2 个）
                    if (this is PlayerObject po)
                    {
                        int ghostCount = 2;
                        if (this == User)
                        {
                            foreach (KeyValuePair<MagicInfo, ClientUserMagic> kv in User.Magics)
                            {
                                if (kv.Key.Magic == MagicType.MirrorImage)
                                {
                                    ghostCount = kv.Value.Level + 1;
                                    break;
                                }
                            }
                        }
                        po.SpawnMirrorGhosts(ghostCount);
                    }

                    spell = new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, PurpleShieldColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;

                // 自己施放盾类技能：这里才是「自己的施法」唯一入口，原来缺这两支，
                // 导致身上的盾永远按蓝色创建（PurpleShield 一直是 false）
                case MagicType.MagicShield:
                    PurpleShield = false;
                    spell = new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    if (MagicShieldEffect != null) MagicShieldCreate();   // 已有盾则立即按新色重建
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;

                case MagicType.ShieldOfPreservation:
                    PurpleShield = true;
                    spell = new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, PurpleShieldColour)
                    {
                        Blend = true,
                        Target = this,
                    };
                    spell.Process();
                    if (MagicShieldEffect != null) MagicShieldCreate();
                    DXSoundManager.Play(SoundIndex.MagicShieldStart);
                    break;
            }
        }

        // 君临步：8 方向独立帧段，按冲刺方向取对应一套
        // MirDirection: 0=Up 1=UpRight 2=Right 3=DownRight 4=Down 5=DownLeft 6=Left 7=UpLeft
        private static readonly int[] StepFxBase = { 630, 730, 848, 928, 1136, 1328, 1810, 1910 };

        // 君临步音效节流：冲刺每格都会走一次 PlayStepEffect，不能每格都响
        private int StepSoundTick;

        // 在指定格播一份君临步气浪（锚点=格点，素材是沿冲刺方向的一条气线）。
        // 冲刺时每个经过的格各播一份，连起来就是角色冲撞轨迹上的一条线。
        public void PlayStepEffect(Point target, MirDirection direction, int back = 0)
        {
            int idx = ((int)direction) & 7;

            Point start = target;

            MirEffect spell = new MirEffect(StepFxBase[idx], 20, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                MapTarget = start,
            };
            spell.Process();

            // 破空声：260ms 内只响一次，保证一整套冲刺只听到 1~2 声而不是每格一声
            int now = Environment.TickCount;
            if (unchecked(now - StepSoundTick) >= 260 || StepSoundTick == 0)
            {
                StepSoundTick = now;
                DXSoundManager.Play(SoundIndex.SwiftBladeEnd);
            }
        }

        public virtual void SetAction(ObjectAction action)
        {
            MirEffect spell;

            switch (CurrentAction)
            {
                case MirAction.Mining:
                    if (!MiningEffect) break;

                    Effects.Add(new MirEffect(3470, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 70, Globals.NoneColour) //Element style?
                    {
                        Blend = true,
                        MapTarget = CurrentLocation,
                        Direction = Direction,
                        Skip = 10,
                    });
                    break;
                case MirAction.Spell:
                    if (!MagicCast) break;


                    switch (MagicType)
                    {
                        #region Warrior

                        //Swordsmanship

                        //Potion Mastery 

                        //Slaying

                        //Thrusting

                        //Half Moon

                        //Shoulder Dash

                        //Flaming Sword

                        //Dragon Rise

                        //Blade Storm

                        //Destructive Surge

                        //Interchange

                        //Defiance

                        //Beckon

                        //Might


                        #region Swift Blade

                        case MagicType.SwirlingBlade:
                        case MagicType.MaelstromBlade:
                        case MagicType.ReigningStep:
                            PlaySpellEffect();
                            break;

                        case MagicType.SwiftBlade:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(2330, 16, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.SwiftBladeEnd);
                            break;

                        #endregion

                        //Assault

                        //Endurance

                        //Reflect Damage

                        //Fetter

                        #endregion

                        #region Wizard

                        #region Fire Ball

                        case MagicType.RayOfLight:              // 混元掌：半透明手掌弹道（不再复用火球）
                        {
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(16, 2, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx5, 0, 0, Globals.NoneColour, CurrentLocation, 150)
                                {
                                    Blend = false,
                                    Opacity = 0.72F,
                                    Skip = 2,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(16, 2, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx5, 0, 0, Globals.NoneColour, CurrentLocation, 150)
                                {
                                    Blend = false,
                                    Opacity = 0.72F,
                                    Skip = 2,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(16, 2, TimeSpan.FromMilliseconds(120), LibraryFile.MagicEx5, 0, 0, Globals.NoneColour)
                                    {
                                        Blend = false,
                                        Opacity = 0.6F,
                                        Skip = 2,
                                        Scale = 1.5F,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.FireBallEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireBallTravel);
                            break;
                        }

                        case MagicType.FireBall:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(420, 5, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 35, 35, Globals.FireColour, CurrentLocation, 100)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(420, 5, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 35, 35, Globals.FireColour, CurrentLocation, 100)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(580, 10, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 10, 35, Globals.FireColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.FireBallEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireBallTravel);
                            break;

                        #endregion

                        #region Lightning Ball

                        case MagicType.LightningBall:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(3070, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.LightningColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(3070, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.LightningColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(3230, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.ThunderBoltEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.ThunderBoltTravel);

                            break;

                        #endregion

                        #region Ice Bolt

                        case MagicType.IceBolt:

                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(2700, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.IceColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(2700, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.IceColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(2860, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.IceColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.IceBoltEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.IceBoltTravel);

                            break;

                        #endregion

                        #region Gust Blast

                        case MagicType.GustBlast:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(430, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 35, 35, Globals.WindColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(430, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 35, 35, Globals.WindColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(590, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.GustBlastEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.GustBlastTravel);

                            break;

                        #endregion

                        #region Electric Shock

                        case MagicType.ElectricShock:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(10, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(10, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.ElectricShockEnd);
                            break;

                        #endregion

                        //Teleportation

                        #region Adamantine Fire Ball & Meteor Shower

                        case MagicType.AdamantineFireBall:
                        case MagicType.MeteorShower:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(1640, 6, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 35, 35, Globals.FireColour, CurrentLocation, 100)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(1640, 6, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 35, 35, Globals.FireColour, CurrentLocation, 100)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                //PARTICLE ?

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(1800, 10, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.Magic, 10, 35, Globals.FireColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.GreaterFireBallEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.GreaterFireBallTravel);
                            break;

                        #endregion

                        #region Thunder Bolt & Thunder Strike

                        case MagicType.ThunderBolt:
                        case MagicType.ThunderStrike:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(1450, 3, TimeSpan.FromMilliseconds(150), LibraryFile.Magic, 150, 50, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point
                                };
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                spell = new MirEffect(1450, 3, TimeSpan.FromMilliseconds(150), LibraryFile.Magic, 150, 50, Globals.LightningColour)
                                {
                                    Blend = true,
                                    Target = attackTarget
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.LightningStrikeEnd);
                            break;

                        #endregion

                        #region Ice Blades

                        case MagicType.IceBlades:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(2960, 6, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 35, 35, Globals.IceColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Skip = 0,
                                    BlendRate = 1F,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(2960, 6, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 35, 35, Globals.IceColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    Skip = 0,
                                    BlendRate = 1F,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(2970, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.IceColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.GreaterIceBoltEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.GreaterIceBoltTravel);
                            break;

                        #endregion

                        #region Cyclone

                        case MagicType.Cyclone:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(1990, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(2000, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour)
                                    {
                                        Blend = true,
                                        MapTarget = point
                                    };
                                    spell.Process();
                                };

                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                spell = new MirEffect(1990, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                };

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(2000, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget
                                    };
                                    spell.Process();
                                };

                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.CycloneEnd);
                            break;

                        #endregion

                        #region Scortched Earth

                        case MagicType.ScortchedEarth:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(new MirEffect(220, 1, TimeSpan.FromMilliseconds(4500), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                {
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                    Opacity = 0.8F,
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(2450 + CEnvir.Random.Next(5) * 10, 10, TimeSpan.FromMilliseconds(250), LibraryFile.Magic, 0, 0, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(1900, 30, TimeSpan.FromMilliseconds(50 * 2 / 3), LibraryFile.Magic, 20, 70, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(Functions.Distance(point, CurrentLocation) * 50 / 2),
                                    BlendRate = 1F,
                                });

                            }
                            break;

                        #endregion

                        #region Lightning Beam

                        case MagicType.BurstOfEnergy:           // 透心链：闪电束加粗（同帧三层微偏移叠加）
                            if (Config.DrawEffects && Race != ObjectType.Monster)
                                foreach (Point point in MagicLocations)
                            {
                                MirDirection beamDir = Functions.DirectionFromPoint(CurrentLocation, point);

                                for (int layer = -1; layer <= 1; layer++)
                                {
                                    Effects.Add(spell = new MirEffect(1180, 4, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 150, 150, Color.White)
                                    {
                                        Blend = true,
                                        Target = this,
                                        Direction = beamDir,
                                        BlendRate = 1F,
                                        AdditionalOffSet = new Point(layer, layer == 0 ? 0 : -1),

                                    });
                                    spell.Process();
                                }
                            }

                            DXSoundManager.Play(SoundIndex.LightningBeamEnd);
                            break;

                        case MagicType.LightningBeam:
                            if (Config.DrawEffects && Race != ObjectType.Monster)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirEffect(1180, 4, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 150, 150, Color.White)
                                {
                                    Blend = true,
                                    Target = this,
                                    Direction = Functions.DirectionFromPoint(CurrentLocation, point),
                                    BlendRate = 1F,

                                });
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.LightningBeamEnd);
                            break;

                        #endregion

                        #region Frozen Earth

                        case MagicType.FrozenEarth:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirEffect(90, 20, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx, 20, 70, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(Functions.Distance(point, CurrentLocation) * 50),
                                    Opacity = 0.5F,
                                });

                                spell.CompleteAction = () =>
                                {
                                    Effects.Add(spell = new MirEffect(260, 1, TimeSpan.FromMilliseconds(2500), LibraryFile.ProgUse, 0, 0, Globals.IceColour)
                                    {
                                        MapTarget = point,
                                        Opacity = 0.8F,
                                        DrawType = DrawType.Floor,
                                    });
                                    spell.Process();
                                };
                                spell.Process();
                            }
                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.FrozenEarthEnd);
                            break;

                        #endregion

                        #region Blow Earth

                        case MagicType.BlowEarth:
                            if (Config.DrawEffects && Race != ObjectType.Monster)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(1990, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Skip = 0,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(2000, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.WindColour)
                                    {
                                        Blend = true,
                                        MapTarget = point
                                    };
                                    spell.Process();
                                    DXSoundManager.Play(SoundIndex.BlowEarthEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.BlowEarthTravel);
                            break;

                        #endregion

                        //Fire Wall

                        #region Expel Undead

                        case MagicType.ExpelUndead:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                spell = new MirEffect(140, 5, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 50, 80, Globals.PhantomColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.ExpelUndeadEnd);
                            break;

                        #endregion

                        //Geo Manipulation

                        //Magic Shield

                        #region Fire Storm

                        case MagicType.FuryBlast:               // 魔爆术：3x3，火焰加大（流星火雨 30 帧大焰 + 地面火叠层）
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(5880, 30, TimeSpan.FromMilliseconds(55), LibraryFile.MagicEx5, 10, 35, Globals.FireColour)
                                {
                                    Blend = true,
                                    DrawColour = Globals.FireColour,
                                    MapTarget = point,
                                };
                                spell.Process();

                                spell = new MirEffect(950, 7, TimeSpan.FromMilliseconds(66), LibraryFile.Magic, 10, 35, Globals.FireColour)
                                {
                                    Blend = true,
                                    DrawColour = Globals.FireColour,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.FireStormEnd);
                            break;

                        case MagicType.TempestOfUnstableEnergy: // 地狱魔焰：3x3 中心巨型旋风，逐渐扩大后淡出消失
                            PlayTempestEffect(GetMagicCenter());
                            DXSoundManager.Play(SoundIndex.GustBlastEnd); // 狂风呼啸
                            break;

                        case MagicType.FireStorm:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(950, 7, TimeSpan.FromMilliseconds(100 * 2 / 3), LibraryFile.Magic, 10, 35, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.FireStormEnd);
                            break;

                        #endregion

                        #region Lightning Wave

                        case MagicType.LightningWave:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(980, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 50, 80, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.LightningWaveEnd);
                            break;

                        #endregion

                        #region Ice Storm

                        case MagicType.IceStorm:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(780, 7, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.IceStormEnd);
                            break;

                        #endregion

                        #region DragonTornado

                        case MagicType.DragonTornado:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(1040, 16, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.DragonTornadoEnd);
                            break;

                        #endregion

                        #region Greater Frozen Earth

                        case MagicType.GreaterFrozenEarth:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirEffect(90, 20, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx, 20, 70, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(Functions.Distance(point, CurrentLocation) * 50),
                                    Opacity = 0.5F,
                                });

                                spell.CompleteAction = () =>
                                {
                                    Effects.Add(spell = new MirEffect(260, 1, TimeSpan.FromMilliseconds(2500), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                    {
                                        MapTarget = point,
                                        Opacity = 0.8F,
                                        DrawType = DrawType.Floor,
                                    });
                                    spell.Process();
                                };
                                spell.Process();
                            }
                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.GreaterFrozenEarthEnd);
                            break;

                        #endregion

                        #region Chain Lightning

                        case MagicType.ChainLightning:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(651, 4, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx5, 50, 80, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = Functions.Move(point, MirDirection.Up, 1),
                                    CompleteAction = () => {
                                        spell = new MirEffect(651, 5, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx5, 40, 180, Globals.LightningColour)
                                        {
                                            Blend = true,
                                            MapTarget = Functions.Move(point, MirDirection.Up, 1),
                                        };
                                        spell.Process();
                                    },
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.ChainLightningEnd);
                            break;

                        #endregion

                        case MagicType.Asteroid:

                            foreach (Point point in MagicLocations)
                            {
                                MirProjectile eff;
                                Point p = new Point(point.X + 4, point.Y - 10);
                                Effects.Add(eff = new MirProjectile(1300, 10, TimeSpan.FromMilliseconds(100 / 2), LibraryFile.MagicEx5, 50, 80, Globals.FireColour, p, 100)
                                {

                                    MapTarget = point,
                                    Skip = 0,
                                    Explode = true,
                                    Blend = true,
                                });

                                eff.CompleteAction = () =>
                                {
                                    Effects.Add(new MirEffect(1320, 8, TimeSpan.FromMilliseconds(100 * 2 / 3), LibraryFile.MagicEx5, 100, 100, Globals.FireColour)
                                    {
                                        MapTarget = eff.MapTarget,
                                        Blend = true,
                                    });

                                    for(int y = eff.MapTarget.Y - 3; y <= eff.MapTarget.Y + 3; y++)
                                    {
                                        for(int x = eff.MapTarget.X - 3; x <= eff.MapTarget.X + 3; x++)
                                        {
                                            if (x < 0 || y < 0 || x >= GameScene.Game.MapControl.Width || y >= GameScene.Game.MapControl.Height)
                                                continue;

                                            if (GameScene.Game.MapControl.Cells[x, y].Blocking())
                                                continue;

                                            var pi = new Point(x, y);

                                            Effects.Add(new MirEffect(220, 1, TimeSpan.FromMilliseconds(30000), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                            {
                                                MapTarget = pi,
                                                StartTime = CEnvir.Now.AddMilliseconds(200 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                                Opacity = 0.8F,
                                                DrawType = DrawType.Floor,
                                            });

                                            Effects.Add(new MirEffect(2450 + CEnvir.Random.Next(5) * 10, 10, TimeSpan.FromMilliseconds(250), LibraryFile.Magic, 0, 0, Globals.NoneColour)
                                            {
                                                Blend = true,
                                                MapTarget = pi,
                                                StartTime = CEnvir.Now.AddMilliseconds(200 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                                DrawType = DrawType.Floor,
                                            });
                                        }
                                    }

                                    for(int i = 0; i <= 7; i++)
                                    {
                                        for(int j = 1; j <= 3; j++)
                                        {
                                            var pi = Functions.Move(eff.MapTarget, (MirDirection)i, j);
                                            if (pi.X < 0 || pi.Y < 0 || pi.X >= GameScene.Game.MapControl.Width || pi.Y >= GameScene.Game.MapControl.Height)
                                                continue;

                                            if (GameScene.Game.MapControl.Cells[pi.X, pi.Y].Blocking())
                                                continue;


                                            Effects.Add(new MirEffect(220, 1, TimeSpan.FromMilliseconds(30000), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                            {
                                                MapTarget = pi,
                                                StartTime = CEnvir.Now.AddMilliseconds(200 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                                Opacity = 0.8F,
                                                DrawType = DrawType.Floor,
                                            });

                                            //Effects.Add(new MirEffect(2450 + CEnvir.Random.Next(5) * 10, 10, TimeSpan.FromMilliseconds(250), LibraryFile.Magic, 0, 0, Globals.NoneColour)
                                            //{
                                            //    Blend = true,
                                            //    MapTarget = point,
                                            //    StartTime = CEnvir.Now.AddMilliseconds(200 + Functions.Distance(point, CurrentLocation) * 50 / 2),
                                            //    DrawType = DrawType.Floor,
                                            //});

                                        }
                                    }
                                };
                            }
                            break;

                        //Meteor Shower -> Adam Fire Ball

                        //Renounce

                        //Tempest

                        //Judgement Of Heaven

                        //Thunder Strike -> Thunder Bolt

                        //Mirror Image

                        #endregion

                        #region Taoist


                        #region Heal

                        case MagicType.Heal:

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(610, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.HealEnd);
                            break;

                        #endregion

                        //SpiritSword

                        #region Poison Dust & Greater Poison Dust

                        case MagicType.PoisonDust:
                        case MagicType.GreaterPoisonDust:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(70, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.PoisonDustEnd);
                            break;

                        #endregion

                        #region Explosive Talisman

                        case MagicType.ExplosiveTalisman:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.DarkColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.DarkColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(1140, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 50, Globals.DarkColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.ExplosiveTalismanEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.ExplosiveTalismanTravel);

                            break;

                        #endregion

                        #region Evil Slayer

                        case MagicType.GreaterHolyStrike:       // 月明波：复用神圣打击弹道，颜色改玫瑰红
                        case MagicType.EvilSlayer:
                        {
                            Color strikeColour = MagicType == MagicType.GreaterHolyStrike ? Globals.RoseColour : Globals.HolyColour;

                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(3330, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, strikeColour, CurrentLocation)
                                {
                                    Blend = true,
                                    DrawColour = strikeColour,
                                    MapTarget = point,
                                    Skip = 0,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(3330, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, strikeColour, CurrentLocation)
                                {
                                    Blend = true,
                                    DrawColour = strikeColour,
                                    Target = attackTarget,
                                    Skip = 0,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(3340, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 50, strikeColour)
                                    {
                                        Blend = true,
                                        DrawColour = strikeColour,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.HolyStrikeEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.HolyStrikeTravel);

                            break;
                        }

                        #endregion

                        //SummonSkeleton

                        //Invisibility

                        #region Magic Resistance

                        case MagicType.MagicResistance:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.NoneColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(200, 8, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 80, Globals.NoneColour)
                                    {
                                        Blend = true,
                                        MapTarget = point,
                                    };
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.MagicResistanceEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.MagicResistanceTravel);

                            break;

                        #endregion

                        #region Mass Invisibility

                        case MagicType.MassTransparency:        // 隐魂术：3x3 隐身
                            goto case MagicType.MassInvisibility;

                        case MagicType.MassInvisibility:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.PhantomColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(820, 7, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 80, Globals.PhantomColour)
                                    {
                                        Blend = true,
                                        MapTarget = point,
                                    };
                                    spell.Process();

                                    // 隐魂术：再叠一圈 10 帧魂环，避免只有一小团烟
                                    if (MagicType == MagicType.MassTransparency)
                                    {
                                        MirEffect ring = new MirEffect(370, 10, TimeSpan.FromMilliseconds(80), LibraryFile.MagicEx2, 20, 40, Globals.PhantomColour)
                                        {
                                            Blend = true,
                                            MapTarget = point,
                                        };
                                        ring.Process();
                                    }

                                    DXSoundManager.Play(SoundIndex.MassInvisibilityEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.MassInvisibilityTravel);
                            break;

                        #endregion

                        #region Greater Evil Slayer

                        case MagicType.GreaterEvilSlayer:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(3440, 6, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 35, 35, Globals.HolyColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Skip = 0,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(3440, 6, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 35, 35, Globals.HolyColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    Skip = 0,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(3450, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 50, Globals.HolyColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.ImprovedHolyStrikeEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.ImprovedHolyStrikeTravel);

                            break;

                        #endregion

                        #region Resilience

                        case MagicType.Resilience:

                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.NoneColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(170, 8, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 80, Globals.NoneColour)
                                    {
                                        Blend = true,
                                        MapTarget = point,
                                    };
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.ResilienceEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.ResilienceTravel);

                            break;

                        #endregion

                        #region Trap Octagon

                        case MagicType.TrapOctagon:
                            DXSoundManager.Play(SoundIndex.ShacklingTalismanEnd);
                            break;

                        #endregion

                        //Taoist Combat Kick

                        #region Elemental Superiority

                        case MagicType.ElementalSuperiority:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.NoneColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(1870, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 20, 80, Globals.NoneColour)
                                    {
                                        Blend = true,
                                        MapTarget = point,
                                    };
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.BloodLustTravel);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.BloodLustEnd);

                            break;

                        #endregion

                        //Shinsu

                        #region Mass Heal

                        case MagicType.MassHeal:
                            foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(670, 7, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 40, 60, Globals.HolyColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.MassHealEnd);

                            break;

                        #endregion

                        //Summon Jin Skeleton

                        #region Blood Lust

                        case MagicType.RetrogressionOfEnergy:   // 焚魂魔功：以血换伤（原来 goto BloodLust 导致完全没有音效）
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.BloodLustEnd);
                            break;

                        case MagicType.DragonBreath:            // 神灵守护：三层金色神光（长环 + 快闪 + 圣光）
                            Effects.Add(new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            Effects.Add(new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            Effects.Add(new MirEffect(3360, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            DXSoundManager.Play(SoundIndex.MagicShieldStart);
                            break;

                        case MagicType.BloodLust:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 35, 35, Globals.DarkColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Explode = true,
                                });

                                spell.CompleteAction = () =>
                                {
                                    spell = new MirEffect(140, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 20, 80, Globals.DarkColour)
                                    {
                                        Blend = true,
                                        MapTarget = point,
                                    };
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.BloodLustEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0)
                                DXSoundManager.Play(SoundIndex.BloodLustTravel);
                            break;

                        #endregion

                        #region Resurrection

                        case MagicType.Resurrection:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(320, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 60, 60, Globals.HolyColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            break;

                        #endregion

                        #region Purification

                        case MagicType.Purification:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(230, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 40, Globals.HolyColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.PurificationEnd);
                            break;

                        #endregion

                        #region Strength Of Faith

                        case MagicType.StrengthOfFaith:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(370, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 40, Globals.PhantomColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.StrengthOfFaithEnd);
                            break;

                        #endregion

                        //Transparency

                        #region Celestial Light

                        case MagicType.CelestialLight:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(290, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 40, Globals.HolyColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }
                            break;

                        #endregion

                        //Empowered Healing

                        #region LifeSteal

                        case MagicType.LifeSteal:

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(2500, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.DarkColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.HolyStrikeEnd);
                            break;

                        #endregion

                        #region Improved Explosive Talisman

                        case MagicType.ImprovedExplosiveTalisman:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 35, 35, Globals.DarkColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    Has16Directions = false
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(980, 3, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 35, 35, Globals.DarkColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    Has16Directions = false
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(1160, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 50, Globals.DarkColour)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.FireStormEnd);
                                };
                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.ExplosiveTalismanTravel);

                            break;

                        #endregion

                        //Greater Poison Dust -> Poison Dust

                        //Summon Demon

                        //Scarecrow

                        //Demon Explosion

                        #region Thunder Kick

                        case MagicType.ThunderKick:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(1190, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 40, Globals.NoneColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireStormEnd);
                            break;

                        #endregion

                        #region Infection

                        case MagicType.Infection:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(800, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 35, 35, Globals.NoneColour, CurrentLocation)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    //  DrawColour = Color.FromArgb(76, 34, 4),
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(800, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 35, 35, Globals.NoneColour, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    //   DrawColour = Color.FromArgb(76, 34, 4),
                                });

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireBallTravel);
                            break;

                        #endregion

                        #endregion

                        #region Assassin

                        //Willow Dance

                        //Vine Tree Dance

                        //Discipline

                        //Poisonous Cloud

                        //Full Bloom

                        //Cloak

                        //White Lotus

                        //Calamity Of Full Moon

                        #region Wraith Grip

                        case MagicType.WraithGrip:

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.CanShowWraithGrip = false;
                                attackTarget.Effects.Add(spell = new MirEffect(1420, 14, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 60, 60, Globals.NoneColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    BlendRate = 0.4f,
                                });
                                spell.CompleteAction = () => attackTarget.CanShowWraithGrip = true;

                                spell.Process();

                                attackTarget.Effects.Add(spell = new MirEffect(1440, 14, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 60, 60, Globals.NoneColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    BlendRate = 0.4f,
                                });
                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.WraithGripEnd);
                            break;

                        #endregion

                        #region Hell Fire

                        case MagicType.HellFire:
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                attackTarget.Effects.Add(spell = new MirEffect(1500, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 60, 60, Globals.FireColour)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                });

                                spell.Process();
                            }

                            if (AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.WraithGripEnd);
                            break;

                        #endregion

                        //Pledge Of Blood

                        //Rake

                        //Sweet Brier

                        //Summon Puppet

                        //Karma - Removed

                        //Touch Of Departed 

                        //Waning Moon

                        //Ghost Walk

                        //Elemental Puppet

                        //Rejuvenation

                        //Resolution

                        //Change Of Seasons

                        //Release

                        //Flame Splash

                        //Bloody Flower

                        //The New Beginning

                        //Dance Of Swallows

                        //Dark Conversion

                        //Dragon Repulsion

                        //Advent Of Demon

                        //Advent Of Devil

                        //Abyss

                        //Flash Of Light

                        //Stealth

                        //Evasion

                        //Raging Wind

                        #endregion

                        #region Fire Ball

                        case MagicType.PinkFireBall:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(1500, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx20, 35, 35, Color.Purple, CurrentLocation)
                                {
                                    Blend = true,
                                    Direction = action.Direction,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(1600, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx20, 35, 35, Color.Purple, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    Has16Directions = false,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(1700, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx20, 35, 35, Color.Purple)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                        Direction = action.Direction
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.FireBallEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireBallTravel);
                            break;

                        #endregion
                        #region Fire Ball

                        case MagicType.GreenSludgeBall:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(spell = new MirProjectile(2600, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx23, 35, 35, Color.GreenYellow, CurrentLocation)
                                {
                                    Blend = true,
                                    Direction = action.Direction,
                                    MapTarget = point,
                                });
                                spell.Process();
                            }

                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                Effects.Add(spell = new MirProjectile(2600, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx23, 35, 35, Color.GreenYellow, CurrentLocation)
                                {
                                    Blend = true,
                                    Target = attackTarget,
                                    Has16Directions = false,
                                });

                                spell.CompleteAction = () =>
                                {
                                    attackTarget.Effects.Add(spell = new MirEffect(2780, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx23, 35, 35, Color.GreenYellow)
                                    {
                                        Blend = true,
                                        Target = attackTarget,
                                        Direction = action.Direction
                                    });
                                    spell.Process();

                                    DXSoundManager.Play(SoundIndex.FireBallEnd);
                                };

                                spell.Process();
                            }

                            if (MagicLocations.Count > 0 || AttackTargets.Count > 0)
                                DXSoundManager.Play(SoundIndex.FireBallTravel);
                            break;

                        #endregion


                        #region Monster Scortched Earth

                        case MagicType.MonsterScortchedEarth:
                            if (Config.DrawEffects && Race != ObjectType.Monster)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(new MirEffect(220, 1, TimeSpan.FromMilliseconds(2500), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                {
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, CurrentLocation) * 50),
                                    Opacity = 0.8F,
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(2450 + CEnvir.Random.Next(5) * 10, 10, TimeSpan.FromMilliseconds(250), LibraryFile.Magic, 0, 0, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, CurrentLocation) * 50),
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(1930, 30, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 20, 70, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(Functions.Distance(point, CurrentLocation) * 50),
                                    BlendRate = 1F,
                                });
                            }

                            // if (MagicLocations.Count > 0)
                            //   DXSoundManager.Play(SoundIndex.LavaStrikeEnd);

                            break;

                        #endregion

                        #region MonsterIceStorm

                        case MagicType.MonsterIceStorm:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(new MirEffect(6230, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx3, 20, 70, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    BlendRate = 1F,
                                });
                            }
                            break;


                        case MagicType.MonsterThunderStorm:
                            foreach (Point point in MagicLocations)
                            {
                                Effects.Add(new MirEffect(650, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx5, 20, 70, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    BlendRate = 1F,
                                });
                            }
                            break;

                        #endregion

                        case MagicType.SamaGuardianFire:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4000, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaGuardianIce:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4100, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaGuardianLightning:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4200, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaGuardianWind:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4300, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.WindColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;

                        case MagicType.SamaPhoenixFire:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4500, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaBlackIce:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4600, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.IceColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaBlueLightning:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4700, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.LightningColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaWhiteWind:
                            if (Config.DrawEffects)
                                foreach (Point point in MagicLocations)
                            {
                                spell = new MirEffect(4800, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.WindColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                };
                                spell.Process();
                            }
                            break;
                        case MagicType.SamaProphetFire:
                            //   foreach (Point point in MagicLocations)

                            spell = new MirEffect(5600, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.FireColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();

                            break;
                        case MagicType.SamaProphetLightning:
                            //    foreach (Point point in MagicLocations)

                            spell = new MirEffect(5200, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.LightningColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();

                            break;
                        case MagicType.SamaProphetWind:
                            //     foreach (Point point in MagicLocations)

                            spell = new MirEffect(5400, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.WindColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();

                            break;
                    }

                    break;
            }

            MoveDistance = 0;

            SetFrame(action);

            Direction = action.Direction;
            CurrentLocation = action.Location;

            AssaultEnd();
            List<uint> targets;

            if (action.Action != MirAction.Standing)
                DragonRepulseEnd();

            switch (action.Action)
            {
                case MirAction.Mining:
                    MiningEffect = (bool)action.Extra[0];
                    break;
                case MirAction.Moving:
                    MoveDistance = (int)action.Extra[0];
                    MagicType = (MagicType)action.Extra[1];

                    switch (MagicType)
                    {
                        case MagicType.Assault:
                            DXSoundManager.Play(SoundIndex.AssaultStart);
                            AssaultCreate();
                            break;
                        case MagicType.ReigningStep:
                            PlayStepEffect(CurrentLocation, Direction);
                            break;
                    }

                    break;
                case MirAction.Standing:

                    if (!VisibleBuffs.Contains(BuffType.DragonRepulse))
                    {
                        if (DragonRepulseEffect != null)
                            DragonRepulseEnd();
                        break;
                    }

                    if (DragonRepulseEffect == null)
                        DragonRepulseCreate();

                    break;
                case MirAction.Pushed:
                    MoveDistance = 1;
                    break;
                case MirAction.RangeAttack:

                    targets = (List<uint>)action.Extra[0];
                    AttackTargets = new List<MapObject>();
                    foreach (uint target in targets)
                    {
                        MapObject attackTarget = GameScene.Game.MapControl.Objects.FirstOrDefault(x => x.ObjectID == target);
                        if (attackTarget == null) continue;
                        AttackTargets.Add(attackTarget);
                    }
                    break;
/*case MirAction.Struck:
                    if (VisibleBuffs.Contains(BuffType.MagicShield))
                        MagicShieldStruck();

                    if (VisibleBuffs.Contains(BuffType.CelestialLight))
                        CelestialLightStruck();


                    AttackerID = (uint)action.Extra[0];

                    Element element = (Element)action.Extra[1];
                    switch (element)
                    {
                        case Element.None:
                            Effects.Add(new MirEffect(930, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Fire:
                            Effects.Add(new MirEffect(790, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Ice:
                            Effects.Add(new MirEffect(810, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Lightning:
                            Effects.Add(new MirEffect(830, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Wind:
                            Effects.Add(new MirEffect(850, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Holy:
                            Effects.Add(new MirEffect(870, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Dark:
                            Effects.Add(new MirEffect(890, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                        case Element.Phantom:
                            Effects.Add(new MirEffect(910, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            break;
                    }


                    break;*/
                case MirAction.Attack:
                    MagicType = (MagicType)action.Extra[1];
                    AttackElement = (Element)action.Extra[2];

                    Color attackColour = Globals.NoneColour;
                    switch (AttackElement)
                    {
                        case Element.Fire:
                            attackColour = Globals.FireColour;
                            break;
                        case Element.Ice:
                            attackColour = Globals.IceColour;
                            break;
                        case Element.Lightning:
                            attackColour = Globals.LightningColour;
                            break;
                        case Element.Wind:
                            attackColour = Globals.WindColour;
                            break;
                        case Element.Holy:
                            attackColour = Globals.HolyColour;
                            break;
                        case Element.Dark:
                            attackColour = Globals.DarkColour;
                            break;
                        case Element.Phantom:
                            attackColour = Globals.PhantomColour;
                            break;
                    }

                    switch (MagicType)
                    {
                        case MagicType.Xuanlonghuansha:         // 旋龙幻杀(444)：开关型技能，普攻附带时播周身旋龙（MagicEx5 5300 起 40 帧 50ms）
                            Effects.Add(new MirEffect(5300, 40, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx5, 20, 70, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.Xuanlonghuansha);
                            DXSoundManager.Play(SoundIndex.Xuanlonghuansha1);
                            break;

                        case MagicType.None:
                            if (Race != ObjectType.Player || CurrentAnimation != MirAnimation.Combat3 || AttackElement == Element.None) break;

                            Effects.Add(new MirEffect(1090, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 25, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour
                            });
                            break;

                        #region Slaying

                        case MagicType.Slaying:
                            Effects.Add(new MirEffect(1350, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 50, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour
                            });
                            if (Gender == MirGender.Male)
                                DXSoundManager.Play(SoundIndex.SlayingMale);
                            else
                                DXSoundManager.Play(SoundIndex.SlayingFemale);
                            break;

                        #endregion

                        #region Thrusting

                        case MagicType.Thrusting:
                            Effects.Add(new MirEffect(0, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx3, 20, 70, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour,
                            });
                            DXSoundManager.Play(SoundIndex.EnergyBlast);
                            break;

                        #endregion

                        #region Half Moon

                        case MagicType.HalfMoon:

                            Effects.Add(new MirEffect(230, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 70, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour
                            });
                            DXSoundManager.Play(SoundIndex.HalfMoon);
                            break;

                        #endregion

                        #region Destructive Surge

                        case MagicType.DestructiveSurge:

                            Effects.Add(new MirEffect(1420, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 70, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                DrawColour = attackColour
                            });
                            DXSoundManager.Play(SoundIndex.DestructiveBlow);
                            break;

                        #endregion

                        #region Flaming Sword

                        case MagicType.FlamingSword:
                            Effects.Add(new MirEffect(1470, 6, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 50, Globals.FireColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                            });

                            DXSoundManager.Play(SoundIndex.FlamingSword);
                            break;

                        #endregion

                        #region Dragon Rise

                        case MagicType.DragonRise:
                            Effects.Add(new MirEffect(2180, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 20, 70, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour,
                                //StartTime = CEnvir.Now.AddMilliseconds(500)
                            });

                            DXSoundManager.Play(SoundIndex.DragonRise);
                            break;

                        #endregion

                        #region Blade Storm

                        case MagicType.BladeStorm:
                            Effects.Add(new MirEffect(1780, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 20, 70, attackColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                DrawColour = attackColour,
                            });

                            DXSoundManager.Play(SoundIndex.BladeStorm);
                            break;

                        #endregion

                        #region Flame Splash

                        case MagicType.FlameSplash:
                            Effects.Add(new MirEffect(900, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 20, 70, Globals.FireColour) //Element style?
                            {
                                Blend = true,
                                Target = this,
                            });

                            DXSoundManager.Play(SoundIndex.BladeStorm);
                            break;

                        #endregion

                        #region Dance Of Swallow

                        case MagicType.DanceOfSwallow:
                            break;

                            #endregion

                        #region Change Of Seasons

                        case MagicType.ChangeOfSeasons:
                            // 心机一转(423)：旁观视角只给被撕裂的目标上血爪；施法者起手光由本人 PlaySpellEffect 播
                            foreach (MapObject attackTarget in AttackTargets)
                            {
                                if (attackTarget == null || attackTarget.Dead) continue;

                                Effects.Add(new MirEffect(1780, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 20, 70, Color.Crimson)
                                {
                                    Blend = true,
                                    BlendRate = 0.9F,
                                    DrawColour = Color.Crimson,
                                    Target = attackTarget,
                                });
                            }
                            break;

                            #endregion

                        #region Massacre

                        case MagicType.Massacre:
                            // 讨伐(439)：官方原配就是 MagicEx4 1900 的花簇（和四朵花同一套图）。
                            // 注意：MirEffect 构造函数最后那个 Color 只管"光照色"，不影响贴图；
                            // 真正给贴图上色的是 DrawColour（顶点色 × 纹理色），必须显式设。
                            Effects.Add(new MirEffect(1900, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 40, 90, Color.Crimson)
                            {
                                Blend = true,
                                BlendRate = 0.9F,
                                DrawColour = Color.Crimson,
                                Target = this,
                            });

                            DXSoundManager.Play(SoundIndex.BladeStorm);
                            break;

                            #endregion

                    }
                    break;
                case MirAction.Spell:
                    MagicType = (MagicType)action.Extra[0];

                    targets = (List<uint>)action.Extra[1];
                    AttackTargets = new List<MapObject>();
                    foreach (uint target in targets)
                    {
                        MapObject attackTarget = GameScene.Game.MapControl.Objects.FirstOrDefault(x => x.ObjectID == target);
                        if (attackTarget == null) continue;
                        AttackTargets.Add(attackTarget);
                    }
                    MagicLocations = (List<Point>)action.Extra[2];
                    MagicCast = (bool)action.Extra[3];

                    Point location;
                    switch (MagicType)
                    {
                        case MagicType.GoldenSplit:
                            // 金光裂地：一道金色刀光从老板刀口推出，越远越淡，落点再闪一下
                            Diag.HangForce($"[GS] client cast locs={(MagicLocations == null ? -1 : MagicLocations.Count)} boss={CurrentLocation} dir={action.Direction} draw={Config.DrawEffects}");
                            if (Config.DrawEffects && MagicLocations != null && MagicLocations.Count > 0)
                            {
                                Point end = MagicLocations[0];
                                MirDirection dir = Functions.DirectionFromPoint(CurrentLocation, end);
                                int dist = Functions.Distance(CurrentLocation, end);

                                Point mid = new Point(
                                    (CurrentLocation.X + end.X) / 2,
                                    (CurrentLocation.Y + end.Y) / 2);

                                float waveScale = Math.Max(1F, Math.Min(2.4F, dist / 4F));

                                // 回到之前验收过的“飞剑 + 火焰柱”：MonMagicEx27 0-14 飞剑弹道，20-35 落点炸点，MonMagicEx9 4000 火焰柱
                                foreach (Point fp in new[] { CurrentLocation, end })
                                {
                                    Effects.Add(new MirEffect(4000, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx9, 30, 80, Globals.FireColour)
                                    {
                                        Blend = true,
                                        DrawColour = Color.Gold,
                                        MapTarget = fp,
                                    });
                                }

                                spell = new MirProjectile(0, 15, TimeSpan.FromMilliseconds(75), LibraryFile.MonMagicEx27, 60, 120, Color.Gold, CurrentLocation, 50)
                                {
                                    Blend = true,
                                    DrawColour = Color.Gold,
                                    MapTarget = end,
                                    Skip = 0,
                                    Scale = waveScale,
                                };
                                spell.CompleteAction = () =>
                                {
                                    Effects.Add(new MirEffect(20, 16, TimeSpan.FromMilliseconds(65), LibraryFile.MonMagicEx27, 60, 120, Color.Gold)
                                    {
                                        Blend = true,
                                        DrawColour = Color.Gold,
                                        MapTarget = end,
                                        Skip = 0,
                                        Scale = waveScale,
                                    });
                                };
                                Effects.Add(spell);
                                spell.Process();
                            }

                            DXSoundManager.Play(SoundIndex.DragonRise);
                            break;

                        #region Warrior
                        //Swordsmanship

                        //Potion Mastery 

                        //Slaying

                        //Thrusting

                        //Half Moon

                        //Shoulder Dash

                        //Flaming Sword

                        //Dragon Rise

                        //Blade Storm

                        //Destructive Surge

                        #region Interchange

                        case MagicType.Interchange:
                            Effects.Add(new MirEffect(0, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.TeleportationStart);
                            break;

                        #endregion

                        #region Defiance

                        case MagicType.Defiance:
                            Effects.Add(new MirEffect(40, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.DefianceStart);
                            break;

                        #endregion

                        #region Beckon

                        case MagicType.Beckon:
                        case MagicType.MassBeckon:
                            Effects.Add(new MirEffect(580, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.TeleportationStart);
                            break;

                        #endregion

                        #region Might

                        case MagicType.Might:
                            Effects.Add(new MirEffect(60, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.DragonRise); //Same file as Beckon
                            break;

                        #endregion

                        #region Lightning Beam

                        case MagicType.SeismicSlam:
                            Effects.Add(spell = new MirEffect(4900, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                            });
                            break;

                        #endregion

                        //Swift Blade

                        //Assault - will be passive?

                        //Endurance

                        #region Reflect Damage

                        case MagicType.ReflectDamage:
                            Effects.Add(new MirEffect(1220, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this
                            });
                            DXSoundManager.Play(SoundIndex.DefianceStart);
                            break;

                        #endregion

                        #region Fetter

                        case MagicType.Fetter:
                            Effects.Add(new MirEffect(2370, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this
                            });
                            break;

                        #endregion

                        #endregion
                            
                        #region Wizard

                        #region Fire Ball

                        case MagicType.RayOfLight:              // 混元掌：手掌在身前凝聚
                            Effects.Add(spell = new MirEffect(16, 2, TimeSpan.FromMilliseconds(70), LibraryFile.MagicEx5, 0, 0, Globals.NoneColour)
                            {
                                Blend = false,
                                Opacity = 0.85F,
                                Skip = 2,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.FireBallStart);
                            break;

                        case MagicType.FireBall:
                            Effects.Add(spell = new MirEffect(1820, 8, TimeSpan.FromMilliseconds(70 * 2 / 3), LibraryFile.Magic, 10, 35, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.FireBallStart);
                            break;

                        #endregion

                        #region Lightning Ball

                        case MagicType.LightningBall:
                            Effects.Add(spell = new MirEffect(2990, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.ThunderBoltStart);
                            break;

                        #endregion

                        #region Ice Bolt

                        case MagicType.IceBolt:
                            Effects.Add(spell = new MirEffect(2620, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.IceBoltStart);
                            break;

                        #endregion

                        #region Gust Blast

                        case MagicType.GustBlast:
                            Effects.Add(spell = new MirEffect(350, 7, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.GustBlastStart);
                            break;

                        #endregion

                        #region Repulsion

                        case MagicType.Repulsion:
                            Effects.Add(new MirEffect(90, 10, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.RepulsionEnd);
                            break;

                        #endregion

                        #region Electric Shock

                        case MagicType.ElectricShock:
                            Effects.Add(spell = new MirEffect(0, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.ElectricShockStart);
                            break;

                        #endregion

                        #region Teleportation

                        case MagicType.Teleportation:
                            Effects.Add(new MirEffect(110, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.TeleportationStart);
                            break;

                        #endregion

                        #region Adamantine Fire Ball & MeteorShower

                        case MagicType.AdamantineFireBall:
                        case MagicType.MeteorShower:
                            Effects.Add(spell = new MirEffect(1560, 9, TimeSpan.FromMilliseconds(65), LibraryFile.Magic, 10, 35, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.GreaterFireBallStart);
                            break;

                        #endregion

                        #region Thunder Bolt

                        case MagicType.ThunderBolt:
                            Effects.Add(spell = new MirEffect(1430, 12, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.LightningStrikeStart);
                            break;

                        #endregion

                        #region Ice Blades

                        case MagicType.IceBlades:
                            Effects.Add(spell = new MirEffect(2880, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.GreaterIceBoltStart);
                            break;

                        #endregion

                        #region Cyclone

                        case MagicType.Cyclone:
                            Effects.Add(spell = new MirEffect(1970, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.CycloneStart);
                            break;

                        #endregion

                        #region Scortched Earth

                        case MagicType.ScortchedEarth:
                            if (Config.DrawEffects && Race != ObjectType.Monster)
                            {
                                Effects.Add(spell = new MirEffect(1820, 8, TimeSpan.FromMilliseconds(60 * 2 / 3), LibraryFile.Magic, 10, 35, Globals.FireColour)
                                {
                                    Blend = true,
                                    Target = this,
                                    Direction = action.Direction,
                                });
                                DXSoundManager.Play(SoundIndex.LavaStrikeStart);
                            }

                            break;

                        #endregion

                        #region Lightning Beam

                        case MagicType.BurstOfEnergy:           // 透心链：电光加粗（同帧三层微偏移叠加）
                            for (int layer = -1; layer <= 1; layer++)
                            {
                                Effects.Add(spell = new MirEffect(1970, 10, TimeSpan.FromMilliseconds(30), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                                {
                                    Blend = true,
                                    Target = this,
                                    Direction = action.Direction,
                                    AdditionalOffSet = new Point(layer, layer == 0 ? 0 : -1),
                                });
                            }
                            break;

                        case MagicType.LightningBeam:
                            Effects.Add(spell = new MirEffect(1970, 10, TimeSpan.FromMilliseconds(30), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            break;

                        #endregion

                        #region Frozen Earth

                        case MagicType.FrozenEarth:
                            Effects.Add(spell = new MirEffect(0, 10, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.FrozenEarthStart);
                            break;

                        #endregion

                        #region Blow Earth

                        case MagicType.BlowEarth:
                            Effects.Add(spell = new MirEffect(1970, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.BlowEarthStart);
                            break;

                        #endregion

                        #region Fire Wall

                        case MagicType.FireWall:
                            Effects.Add(new MirEffect(910, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.FireWallStart);
                            break;

                        #endregion

                        #region Expel Undead

                        case MagicType.ExpelUndead:
                            Effects.Add(spell = new MirEffect(130, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.ExpelUndeadStart);
                            break;

                        #endregion

                        #region GeoManipulation

                        case MagicType.GeoManipulation:
                            Effects.Add(new MirEffect(110, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.TeleportationStart);
                            break;

                        #endregion

                        #region Magic Shield

                        case MagicType.MagicShield:
                            PurpleShield = false;
                            Effects.Add(new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            if (MagicShieldEffect != null) MagicShieldCreate();
                            DXSoundManager.Play(SoundIndex.MagicShieldStart);
                            break;

                        case MagicType.ShieldOfPreservation:    // 魔光盾：紫色盾球
                            PurpleShield = true;
                            Effects.Add(new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, PurpleShieldColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            if (MagicShieldEffect != null) MagicShieldCreate();
                            DXSoundManager.Play(SoundIndex.MagicShieldStart);
                            break;

                        #endregion

                        #region Fire Storm

                        case MagicType.FuryBlast:               // 魔爆术：起手一团烈焰（落点大焰在 SetAction 里画）
                            Effects.Add(spell = new MirEffect(940, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.FireColour)
                            {
                                Blend = true,
                                DrawColour = Globals.FireColour,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.FireStormStart);
                            break;

                        case MagicType.TempestOfUnstableEnergy: // 地狱魔焰：起手脚下小旋风（落点巨型旋风在 SetAction 里画）
                            Effects.Add(spell = new ScalingEffect(1030, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 10, 35, Globals.PhantomColour, 0.35F, 1.15F)
                            {
                                Blend = true,
                                DrawColour = Globals.PhantomColour,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.GustBlastStart); // 狂风起
                            break;

                        case MagicType.FireStorm:
                            Effects.Add(spell = new MirEffect(940, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.FireStormStart);
                            break;

                        #endregion

                        #region Lightning Wave

                        case MagicType.LightningWave:
                            Effects.Add(spell = new MirEffect(1430, 12, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this
                            });
                            DXSoundManager.Play(SoundIndex.LightningWaveStart);
                            break;

                        #endregion

                        #region Ice Storm

                        case MagicType.IceStorm:
                            Effects.Add(spell = new MirEffect(770, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.IceStormStart);
                            break;

                        #endregion

                        #region DragonTornado

                        case MagicType.DragonTornado:
                            Effects.Add(spell = new MirEffect(1030, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.DragonTornadoStart);
                            break;

                        #endregion

                        #region Greater Frozen Earth

                        case MagicType.GreaterFrozenEarth:
                            Effects.Add(spell = new MirEffect(0, 10, TimeSpan.FromMilliseconds(50), LibraryFile.MagicEx, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.GreaterFrozenEarthStart);
                            break;

                        #endregion

                        #region Chain Lightning

                        case MagicType.ChainLightning:
                            Effects.Add(spell = new MirEffect(1430, 12, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 10, 35, Globals.LightningColour)
                            {
                                Blend = true,
                                Target = this
                            });
                            DXSoundManager.Play(SoundIndex.ChainLightningStart);
                            break;

                        #endregion

                        //Meteor Strike -> Great Fire Ball

                        #region Renounce

                        case MagicType.Renounce:
                            Effects.Add(new MirEffect(80, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.DefianceStart);
                            break;

                        #endregion

                        #region Tempest

                        case MagicType.Tempest:
                            Effects.Add(new MirEffect(910, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 10, 35, Globals.WindColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.BlowEarthStart);
                            break;

                        #endregion

                        #region Judgement Of Heaven

                        case MagicType.JudgementOfHeaven:
                            DXSoundManager.Play(SoundIndex.LightningStrikeEnd);
                            break;

                        #endregion

                        #region Thunder Strike

                        case MagicType.ThunderStrike:
                            DXSoundManager.Play(SoundIndex.LightningStrikeStart);
                            break;

                        #endregion

                        #region Mirror Image

                        case MagicType.MirrorImage:
                            DXSoundManager.Play(SoundIndex.ShacklingTalismanStart);
                            break;

                        #endregion


                        #region Frost Bite

                        case MagicType.FrostBite:
                            Effects.Add(new MirEffect(500, 16, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx5, 10, 35, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.FrostBiteStart);
                            break;

                        #endregion

                        #endregion

                        #region Taoist

                        #region Heal

                        case MagicType.Heal:
                            Effects.Add(spell = new MirEffect(660, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.HealStart);
                            break;

                        #endregion

                        //Spirit Sword

                        #region Poison Dust

                        case MagicType.PoisonDust:
                            Effects.Add(spell = new MirEffect(60, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.PoisonDustStart);
                            break;

                        #endregion

                        #region Explosive Talisman

                        case MagicType.ExplosiveTalisman:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.ExplosiveTalismanStart);
                            break;

                        #endregion

                        #region Evil Slayer

                        case MagicType.GreaterHolyStrike:       // 月明波：复用神圣打击，颜色改玫瑰红
                            Effects.Add(spell = new MirEffect(3250, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.RoseColour)
                            {
                                Blend = true,
                                DrawColour = Globals.RoseColour,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.HolyStrikeStart);
                            break;

                        case MagicType.EvilSlayer:
                            Effects.Add(spell = new MirEffect(3250, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.HolyStrikeStart);
                            break;

                        #endregion

                        #region Summon Skeleton & Summon Jin Skeleton

                        case MagicType.SummonSkeleton:
                        case MagicType.SummonJinSkeleton:
                        case MagicType.Scarecrow:
                            Effects.Add(new MirEffect(740, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.SummonSkeletonStart);
                            break;

                        #endregion

                        #region Invisibility

                        case MagicType.Invisibility:
                            Effects.Add(new MirEffect(810, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.InvisibilityEnd);
                            break;

                        #endregion

                        #region Magic Resistance

                        case MagicType.MagicResistance:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            break;

                        #endregion

                        #region Mass Invisibility

                        case MagicType.MassTransparency:        // 隐魂术：3x3 隐身
                            goto case MagicType.MassInvisibility;

                        case MagicType.MassInvisibility:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            break;

                        #endregion

                        #region Greater Evil Slayer

                        case MagicType.GreaterEvilSlayer:
                            Effects.Add(spell = new MirEffect(3360, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.ImprovedHolyStrikeStart);
                            break;

                        #endregion

                        #region Resilience

                        case MagicType.Resilience:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            break;

                        #endregion

                        #region Trap Octagon

                        case MagicType.TrapOctagon:
                            Effects.Add(spell = new MirEffect(630, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            DXSoundManager.Play(SoundIndex.ShacklingTalismanStart);
                            break;

                        #endregion

                        #region Taoist Combat Kick

                        case MagicType.TaoistCombatKick:
                            DXSoundManager.Play(SoundIndex.TaoistCombatKickStart);
                            break;

                        #endregion

                        #region Elemental Superiority

                        case MagicType.ElementalSuperiority:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            break;

                        #endregion

                        #region Summon Shinsu
                        case MagicType.SummonShinsu:
                            Effects.Add(new MirEffect(2590, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.PhantomColour)
                            {
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.SummonShinsuStart);
                            break;
                        #endregion

                        #region Mass Heal

                        case MagicType.MassHeal:
                            Effects.Add(spell = new MirEffect(660, 10, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.MassHealStart);
                            break;

                        #endregion

                        //Summon Jin Skeleton -> Summon Skeleton

                        #region Blood Lust

                        case MagicType.RetrogressionOfEnergy:   // 焚魂魔功：以血换伤（原来 goto BloodLust 导致完全没有音效）
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.BloodLustEnd);
                            break;

                        case MagicType.DragonBreath:            // 神灵守护：三层金色神光（长环 + 快闪 + 圣光）
                            Effects.Add(new MirEffect(830, 19, TimeSpan.FromMilliseconds(60), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            Effects.Add(new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            Effects.Add(new MirEffect(3360, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });

                            DXSoundManager.Play(SoundIndex.MagicShieldStart);
                            break;

                        case MagicType.BloodLust:
                            Effects.Add(spell = new MirEffect(2080, 6, TimeSpan.FromMilliseconds(80), LibraryFile.Magic, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            break;

                        #endregion

                        #region Resurrection

                        case MagicType.Resurrection:
                            Effects.Add(spell = new MirEffect(310, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx, 60, 60, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.ResurrectionStart);
                            break;

                        #endregion

                        #region Purification

                        case MagicType.Purification:
                            Effects.Add(spell = new MirEffect(220, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 20, 40, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.PurificationStart);
                            break;

                        #endregion

                        #region Strength Of Faith

                        case MagicType.StrengthOfFaith:
                            Effects.Add(spell = new MirEffect(360, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 20, 40, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.StrengthOfFaithStart);
                            break;

                        #endregion

                        #region Transparency

                        case MagicType.Transparency:
                            Effects.Add(new MirEffect(430, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.InvisibilityEnd);
                            break;

                        #endregion

                        #region Celestial Light

                        case MagicType.CelestialLight:
                            Effects.Add(new MirEffect(280, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.HolyColour)
                            {
                                Blend = true,
                                Target = this,
                                DrawColour = Color.Yellow,
                            });
                            DXSoundManager.Play(SoundIndex.MagicShieldStart);
                            break;

                        #endregion

                        #region Life Steal

                        case MagicType.LifeSteal:
                            Effects.Add(new MirEffect(2410, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                            });
                            DXSoundManager.Play(SoundIndex.HolyStrikeStart);
                            break;

                        #endregion

                        #region Improved Explosive Talisman

                        case MagicType.ImprovedExplosiveTalisman:
                            Effects.Add(spell = new MirEffect(980, 6, TimeSpan.FromMilliseconds(80), LibraryFile.MagicEx2, 10, 35, Globals.DarkColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });

                            DXSoundManager.Play(SoundIndex.ExplosiveTalismanStart);
                            break;

                        #endregion

                        //Greater Poison Dust -> Poison Dust

                        //Scarecrow -> Summon Skeleton

                        #region Thunder Kick

                        case MagicType.ThunderKick:
                            DXSoundManager.Play(SoundIndex.TaoistCombatKickStart);
                            break;

                        #endregion

                        #endregion
                            
                        #region Assassin

                        //Willow Dance

                        //Vine Tree Dance

                        //Discipline

                        //Poisonous Cloud

                        //Full Bloom

                        #region Cloak

                        case MagicType.Cloak:
                            Effects.Add(new MirEffect(600, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 10, 35, Globals.PhantomColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.CloakStart);
                            break;

                        #endregion

                        //White Lotus

                        //Calamity Of Full Moon

                        #region Wraith Grip

                        case MagicType.WraithGrip:
                            Effects.Add(spell = new MirEffect(1460, 15, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                BlendRate = 0.4f,
                            });
                            DXSoundManager.Play(SoundIndex.WraithGripStart);
                            break;

                        #endregion

                        #region Hell Fire

                        case MagicType.HellFire:
                            Effects.Add(spell = new MirEffect(1520, 15, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 60, 60, Globals.FireColour)
                            {
                                Blend = true,
                                Target = this,
                            });
                            DXSoundManager.Play(SoundIndex.WraithGripStart);
                            break;

                        #endregion

                        //Pledge Of Blood

                        #region Rake

                        case MagicType.Rake:
                            Effects.Add(spell = new MirEffect(1200, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 60, 60, Globals.IceColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction,
                                Skip = 10,
                            });
                            DXSoundManager.Play(SoundIndex.RakeStart);
                            break;

                        #endregion

                        //Sweet Brier

                        #region Summon Puppet

                        case MagicType.SummonPuppet:
                            Effects.Add(new MirEffect(800, 16, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 80, 50, Globals.PhantomColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.SummonPuppet);
                            break;

                        #endregion

                        //Karma - Removed

                        //Touch Of Departed 

                        //Waning Moon

                        //Ghost Walk

                        //Elemental Puppet

                        //Rejuvenation

                        //Resolution

                        //Change Of Seasons

                        //Release

                        //Flame Splash

                        //Bloody Flower

                        #region The New Beginning

                        case MagicType.TheNewBeginning:
                            Effects.Add(spell = new MirEffect(2300, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 60, 60, Globals.NoneColour)
                            {
                                Blend = true,
                                Target = this,
                                Direction = action.Direction
                            });
                            DXSoundManager.Play(SoundIndex.TheNewBeginning);
                            break;

                        #endregion

                        //Dance Of Swallows

                        //Dark Conversion

                        #region Dragon Repulse

                        case MagicType.DragonRepulse:
                            Effects.Add(new MirEffect(1000, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)
                            {
                                MapTarget = CurrentLocation,
                            });
                            Effects.Add(new MirEffect(1020, 10, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx4, 80, 50, Globals.LightningColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.DragonRepulseStart);
                            break;

                        #endregion

                        //Advent Of Demon

                        //Advent Of Devil

                        #region Abyss

                        case MagicType.Abyss:
                            Effects.Add(new MirEffect(2000, 14, TimeSpan.FromMilliseconds(70), LibraryFile.MagicEx4, 80, 50, Globals.PhantomColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.AbyssStart);
                            break;

                        #endregion

                        #region Flash Of Light

                        case MagicType.FlashOfLight:
                            break;

                        #endregion

                        //Stealth

                        #region Evasion

                        case MagicType.Evasion:
                            Effects.Add(new MirEffect(2500, 12, TimeSpan.FromMilliseconds(70), LibraryFile.MagicEx4, 80, 50, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.EvasionStart);
                            break;

                        #endregion

                        #region RagingWind

                        case MagicType.RagingWind:
                            Effects.Add(new MirEffect(2600, 12, TimeSpan.FromMilliseconds(70), LibraryFile.MagicEx4, 80, 50, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            });
                            DXSoundManager.Play(SoundIndex.RagingWindStart);
                            break;

                        #endregion

                        #endregion
                            

                        #region Monster Scortched Earth

                        case MagicType.MonsterScortchedEarth:

                            location = CurrentLocation;

                            if (Config.DrawEffects && Race != ObjectType.Monster)
                                foreach (Point point in MagicLocations)
                            {
                                Effects.Add(new MirEffect(220, 1, TimeSpan.FromMilliseconds(2500), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
                                {
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, location) * 50),
                                    Opacity = 0.8F,
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(2450 + CEnvir.Random.Next(5) * 10, 10, TimeSpan.FromMilliseconds(250), LibraryFile.Magic, 0, 0, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(500 + Functions.Distance(point, location) * 50),
                                    DrawType = DrawType.Floor,
                                });

                                Effects.Add(new MirEffect(1930, 30, TimeSpan.FromMilliseconds(50), LibraryFile.Magic, 20, 70, Globals.FireColour)
                                {
                                    Blend = true,
                                    MapTarget = point,
                                    StartTime = CEnvir.Now.AddMilliseconds(Functions.Distance(point, location) * 50),
                                    BlendRate = 1F,
                                });
                            }

                            // if (MagicLocations.Count > 0)
                            //   DXSoundManager.Play(SoundIndex.LavaStrikeEnd);

                            break;
                        case MagicType.DoomClawRightPinch:

                            spell = new MirEffect(2640, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();

                            spell.CompleteAction = () =>
                            {
                                spell = new MirEffect(2680, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = Functions.Move(Functions.Move(CurrentLocation, MirDirection.Down, 0), MirDirection.Right, 5),
                                };
                                spell.Process();
                            };

                            break;
                        case MagicType.DoomClawLeftPinch:

                            spell = new MirEffect(2660, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();

                            spell.CompleteAction = () =>
                            {
                                spell = new MirEffect(2680, 9, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                                {
                                    Blend = true,
                                    MapTarget = Functions.Move(CurrentLocation, MirDirection.Right, 5),
                                };
                                spell.Process();
                            };
                            break;
                        case MagicType.DoomClawRightSwipe:

                            spell = new MirEffect(2700, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();
                            break;
                        case MagicType.DoomClawLeftSwipe:

                            spell = new MirEffect(2720, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                            {
                                Blend = true,
                                MapTarget = CurrentLocation,
                            };
                            spell.Process();
                            break;
                        case MagicType.DoomClawSpit:
                            foreach (Point point in MagicLocations)
                            {
                                MirProjectile eff;
                                Point p = new Point(point.X , point.Y - 10);
                                Effects.Add(eff = new MirProjectile(2500, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour, p)
                                {
                                    MapTarget = point,
                                    Skip = 0,
                                    Explode = true,
                                    Blend = true,
                                });

                                eff.CompleteAction = () =>
                                {
                                    Effects.Add(new MirEffect(2520, 8, TimeSpan.FromMilliseconds(100), LibraryFile.MonMagicEx19, 0, 0, Globals.NoneColour)
                                    {
                                        MapTarget = eff.MapTarget,
                                        Blend = true,
                                    });
                                };

                            }
                            break;

                            #endregion


                    }


                    break;
            }
        }

        public virtual void DoNextAction()
        {
            Client.Diag.Next($"q={ActionQueue.Count} a0={(ActionQueue.Count > 0 ? ActionQueue[0].Action.ToString() : "-")} mf={(GameScene.Game == null ? "null" : GameScene.Game.MoveFrame.ToString())} cur={CurrentAction}");
            if (ActionQueue.Count == 0)
            {
                switch (CurrentAction)
                {
                    //Die, Attack,..
                    case MirAction.Die:
                    case MirAction.Dead:
                        ActionQueue.Add(new ObjectAction(MirAction.Dead, Direction, CurrentLocation));
                        break;
                    default:
                        ActionQueue.Add(new ObjectAction(MirAction.Standing, Direction, CurrentLocation));
                        break;
                }

            }

            switch (ActionQueue[0].Action)
            {
                case MirAction.Moving:
               // case MirAction.DashL:
               // case MirAction.DashR:
                case MirAction.Pushed:
                    if (!GameScene.Game.MoveFrame) return;
                    break;

            }
            SetAction(ActionQueue[0]);
            ActionQueue.RemoveAt(0);
        }


        public virtual void DrawFrameChanged()
        {
            GameScene.Game.MapControl.TextureValid = false;

        }
        public virtual void FrameIndexChanged()
        {
            switch (CurrentAction)
            {
                case MirAction.Attack:
                    if (FrameIndex != 1) return;
                    PlayAttackSound();
                    break;
                case MirAction.RangeAttack:
                    if (FrameIndex != 4) return;
                    CreateProjectile();
                    PlayAttackSound();
                    break;
              /*  case MirAction.Struck:
                    if (FrameIndex == 0)
                        PlayStruckSound();
                    break;*/
                case MirAction.Die:
                    if (FrameIndex == 0)
                        PlayDieSound();
                    break;
            }
        }

        public virtual void CreateProjectile()
        {
        }
        public virtual void MovingOffSetChanged()
        {
            GameScene.Game.MapControl.TextureValid = false;
        }
        public virtual void LocationChanged()
        {
            // ！ ③ 修复：构造阶段（还没挂到地图上）只设坐标不登记，避免在格子里留下"不在 Objects 里的幽灵"；
            // 已经在地图上但 CurrentCell 丢了的对象必须重新登记，否则它在任何格子里都查不到，
            // 之后 Remove 也清不掉，长时间挂机就积累成拖慢 Blocking()/寻路 的垃圾。
            if (!AddedToMap && CurrentCell == null) return;

            if (CurrentCell != null)
                CurrentCell.RemoveObject(this);

            var map = GameScene.Game?.MapControl;
            if (map?.Cells == null) return;

            if (CurrentLocation.X >= 0 && CurrentLocation.Y >= 0 && CurrentLocation.X < map.Width && CurrentLocation.Y < map.Height)
                map.Cells[CurrentLocation.X, CurrentLocation.Y].AddObject(this);
        }
        public virtual void DeadChanged()
        {
            ;//      GameScene.Game.BigMapBox.Update(this);
            ;//      GameScene.Game.MiniMapBox.Update(this);
        }

        public void Struck(uint attackerID, Element element)
        {
            AttackerID = attackerID;

            PlayStruckSound();

            if (VisibleBuffs.Contains(BuffType.MagicShield) || VisibleBuffs.Contains(BuffType.ShieldOfPreservation))
                MagicShieldStruck();

            if (VisibleBuffs.Contains(BuffType.CelestialLight))
                CelestialLightStruck();
            
            switch (element)
            {
                case Element.None:
                    Effects.Add(new MirEffect(930, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.NoneColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Fire:
                    Effects.Add(new MirEffect(790, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.FireColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Ice:
                    Effects.Add(new MirEffect(810, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.IceColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Lightning:
                    Effects.Add(new MirEffect(830, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.LightningColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Wind:
                    Effects.Add(new MirEffect(850, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.WindColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Holy:
                    Effects.Add(new MirEffect(870, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.HolyColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Dark:
                    Effects.Add(new MirEffect(890, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.DarkColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
                case Element.Phantom:
                    Effects.Add(new MirEffect(910, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx, 10, 30, Globals.PhantomColour)
                    {
                        Blend = true,
                        Target = this,
                    });
                    break;
            }
        }

        public virtual void Draw()
        {
            


        }
        public virtual void DrawBlend()
        {
            
        }

        public void Chat(string text)
        {
            const int chatWidth = 200;

            Color colour = Dead ? Color.Gray : Color.White;
            ChatLabel = ChatLabels.FirstOrDefault(x => x.Text == text && x.ForeColour == colour);

            ChatTime = CEnvir.Now.AddSeconds(5);

            if (ChatLabel != null) return;

            ChatLabel = new DXLabel
            {
                AutoSize =  false,
                Outline = true,
                OutlineColour = Color.Black,
                ForeColour = colour,
                Text = text,
                IsVisible = true,
                DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.WordEllipsis ,
            };
            ChatLabel.Size = DXLabel.GetHeight(ChatLabel, chatWidth);
            // ★ Fix: 不订阅 Disposing 事件
            // 原订阅会创建捕获 this (MapObject) 的 lambda 闭包，
            // 而 static ChatLabels 持有 DXLabel，DXLabel 持有闭包，闭包持有 this，
            // 导致 MonsterObject 被静态字典间接持有无法被 GC 回收。
            // Remove() 方法已负责从 ChatLabels 中清理引用，此处订阅纯属多余且有害。
            ChatLabels.Add(ChatLabel);

        }

        public virtual void NameChanged()
        {
            if (string.IsNullOrEmpty(Name))
                NameLabel = null;
            else
            {
                if (!NameLabels.TryGetValue(Name, out List<DXLabel> names))
                    NameLabels[Name] = names = new List<DXLabel>();

                NameLabel = names.FirstOrDefault(x => x.ForeColour == NameColour && x.BackColour == Color.Empty);

                if (NameLabel == null)
                {
                    NameLabel = new DXLabel
                    {
                        BackColour = Color.Empty,
                        ForeColour = NameColour,
                        Outline = true,
                        OutlineColour = Color.FromArgb(100, 0, 0, 0),
                        OutlineWeight = Race == ObjectType.Player ? (byte)2 : (this is MonsterObject mon && mon.MonsterInfo.IsBoss ? (byte)2 : (byte)1),
                        Text = Name,
                        IsControl = false,
                        IsVisible = true,
                    };

                    // ★ Fix: 不订阅 Disposing 事件（同上，防止闭包持有 this 导致 MonsterObject 泄漏）
                    names.Add(NameLabel);
                }
            }

            if (string.IsNullOrEmpty(Title))
            {
                TitleNameLabel = null;
            }
            else
            {
                string title = Title;

                if (Race == ObjectType.Player)
                {
                    foreach (KeyValuePair<CastleInfo, string> pair in GameScene.Game.CastleOwners)
                    {
                        if (pair.Value != Title) continue;

                        title += $" ({pair.Key.Name})";
                    }
                }

                if (!NameLabels.TryGetValue(title, out List<DXLabel> titles))
                    NameLabels[title] = titles = new List<DXLabel>();

                TitleNameLabel = titles.FirstOrDefault(x => x.ForeColour == NameColour && x.BackColour == Color.Empty);

                if (TitleNameLabel == null)
                {
                    TitleNameLabel = new DXLabel
                    {
                        BackColour = Color.Empty,
                        ForeColour = Race != ObjectType.Player ? Color.Orange : Color.Wheat,
                        Outline = true,
                        OutlineColour = Color.Black,
                        OutlineWeight = 1,
                        Text = title,
                        IsControl = false,
                        IsVisible = true,
                    };

                    // ★ Fix: 不订阅 Disposing 事件（同上）
                    titles.Add(TitleNameLabel);
                }
            }
        }
        public virtual void DrawName()
        {
            if (!Visible) return;

            if (NameLabel != null)
            {
                int x = DrawX + (48 - NameLabel.Size.Width)/2;
                int y = DrawY - (32 - NameLabel.Size.Height)/2;

                if (Dead)
                    y += 21;
                else
                    y -= 6;

                if (TitleNameLabel != null)
                    y -= TitleNameLabel.Size.Height;

                NameLabel.Location = new Point(x, y);
                NameLabel.Draw();
            }

            if (TitleNameLabel != null)
            {
                int x = DrawX + (48 - TitleNameLabel.Size.Width) / 2;
                int y = DrawY - (32 - TitleNameLabel.Size.Height) / 2;

                if (Dead)
                    y += 21;
                else
                    y -= TitleNameLabel.Size.Height / 2 - 3;

                TitleNameLabel.Location = new Point(x, y);
                TitleNameLabel.Draw();
            }
        }
        public virtual void DrawDamage()
        {

            foreach (DamageInfo damageInfo in DamageList)
                damageInfo.Draw(DrawX, DrawY);

            DrawSuperCritical();
        }

        public void ShowSuperCritical()
        {
            SuperCriticalStart = CEnvir.Now;
            SuperCriticalTime = SuperCriticalStart.AddSeconds(1.4);

            if (SuperCriticalLabel == null || SuperCriticalLabel.IsDisposed)
            {
                SuperCriticalLabel = new DXLabel
                {
                    Text = "超级爆伤",
                    ForeColour = Color.Lime,
                    Outline = true,
                    OutlineColour = Color.Black,
                    IsVisible = true,
                    Font = new System.Drawing.Font("宋体", CEnvir.FontSize(14F), System.Drawing.FontStyle.Bold),
                };
            }

            // 不在这里直接绘制：绘制阶段再建立纹理，避免地图场景尚未就绪时访问 DX 设备。
        }

        public void DrawSuperCritical()
        {
            if (CEnvir.Now >= SuperCriticalTime) return;
            if (SuperCriticalLabel == null || SuperCriticalLabel.IsDisposed) return;

            if (SuperCriticalLabel.ControlTexture == null || SuperCriticalLabel.ControlTexture.Disposed)
            {
                // 以完全透明绘制一次，建立文字纹理；后面的缩放/淡入淡出直接复用这张纹理。
                // DXLabel 绘制后不会自动恢复全局透明度，这里必须还原，否则会把后续界面一起画成透明。
                float prepareOpacity = DXManager.Opacity;
                SuperCriticalLabel.Opacity = 0F;
                SuperCriticalLabel.Location = new Point(0, 0);
                SuperCriticalLabel.Draw();
                DXManager.SetOpacity(prepareOpacity);
            }

            if (SuperCriticalLabel.ControlTexture == null || SuperCriticalLabel.ControlTexture.Disposed) return;

            double elapsed = (CEnvir.Now - SuperCriticalStart).TotalMilliseconds;
            float progress = (float)Math.Max(0D, Math.Min(1D, elapsed / 1400D));

            // 淡入 -> 保持 -> 淡出
            float opacity;
            if (progress < 0.12F)
                opacity = progress / 0.12F;
            else if (progress > 0.78F)
                opacity = (1F - progress) / 0.22F;
            else
                opacity = 1F;
            opacity = Math.Max(0F, Math.Min(1F, opacity));

            // 放大 -> 缩小回弹 -> 轻微再弹一下 -> 稳定
            float scale;
            if (progress < 0.16F)
                scale = 0.65F + (1.22F - 0.65F) * (progress / 0.16F);
            else if (progress < 0.36F)
                scale = 1.22F + (0.95F - 1.22F) * ((progress - 0.16F) / 0.20F);
            else if (progress < 0.52F)
                scale = 0.95F + (1.08F - 0.95F) * ((progress - 0.36F) / 0.16F);
            else if (progress < 0.68F)
                scale = 1.08F + (1.00F - 1.08F) * ((progress - 0.52F) / 0.16F);
            else
                scale = 1F;

            int baseWidth = SuperCriticalLabel.TextureSize.Width;
            int baseHeight = SuperCriticalLabel.TextureSize.Height;
            if (baseWidth <= 0 || baseHeight <= 0) return;

            int drawWidth = Math.Max(1, (int)(baseWidth * scale));
            int drawHeight = Math.Max(1, (int)(baseHeight * scale));

            // 以人物头顶的 48 像素格中心为锚点缩放，保证放大缩小时文字始终围绕头顶中心。
            int centerX = DrawX + 24;
            int centerY = DrawY - 82 + baseHeight / 2;
            Rectangle destination = new Rectangle(centerX - drawWidth / 2, centerY - drawHeight / 2, drawWidth, drawHeight);

            // Sprite.Draw 的第二个参数是“源矩形”，不是目标矩形。这里用 Transform 做缩放，
            // 源矩形必须保持整张文字纹理，位置则按缩放倍率还原到未缩放坐标系。
            float oldOpacity = DXManager.Opacity;
            Matrix oldTransform = DXManager.Sprite.Transform;

            DXManager.Sprite.Flush();
            DXManager.Sprite.Transform = Matrix.Scaling(scale, scale, 1);
            DXManager.SetOpacity(opacity);
            DXManager.Sprite.Draw(SuperCriticalLabel.ControlTexture,
                new Rectangle(0, 0, baseWidth, baseHeight),
                Vector3.Zero,
                new Vector3(destination.X / scale, destination.Y / scale, 0),
                Color.White);
            DXManager.Sprite.Flush();

            DXManager.SetOpacity(oldOpacity);
            DXManager.Sprite.Transform = oldTransform;
        }
        public void DrawChat()
        {
            if (!Visible) return;
            if (ChatLabel == null || ChatLabel.IsDisposed) return;

            if (CEnvir.Now > ChatTime) return;
            
            int x = DrawX + (48 - ChatLabel.Size.Width) / 2;
            int y = DrawY - (60 + ChatLabel.Size.Height);

            if (CEnvir.Now < DrawHealthTime)
                y -= 20;

            if (Dead)
                y += 35;

            ChatLabel.ForeColour = Dead ? Color.Gray : Color.White;
            ChatLabel.Location = new Point(x, y);
            ChatLabel.Draw();
        }

        public virtual void PlayAttackSound()
        {
            
        }
        public virtual void PlayStruckSound()
        {
            
        }
        public virtual void PlayDieSound()
        {
            

        }

        public void DrawPoison()
        {
            //   if (this is SpellObject || Dead) return;
            if (Dead) return;

            int count = 0;

            if ((Poison & PoisonType.Paralysis) == PoisonType.Paralysis)
            {
                DXManager.Sprite.Draw(DXManager.PoisonTexture, Vector3.Zero, new Vector3(DrawX + count * 5, DrawY - 50, 0), Color.DimGray);
                count++;
            }
            if ((Poison & PoisonType.Slow) == PoisonType.Slow)
            {
                DXManager.Sprite.Draw(DXManager.PoisonTexture, Vector3.Zero, new Vector3(DrawX + count * 5, DrawY - 50, 0), Color.CornflowerBlue);
                count++;
            }

            if ((Poison & PoisonType.Red) == PoisonType.Red)
            {
                DXManager.Sprite.Draw(DXManager.PoisonTexture, Vector3.Zero, new Vector3(DrawX + count * 5, DrawY - 50, 0), Color.IndianRed);
                count++;
            }

            if ((Poison & PoisonType.Green) == PoisonType.Green)
                DXManager.Sprite.Draw(DXManager.PoisonTexture, Vector3.Zero, new Vector3(DrawX + count * 5, DrawY - 50, 0), Color.SeaGreen);
        }
        public virtual void DrawHealth()
        {
          
        }

        public abstract bool MouseOver(Point p);

        public virtual void UpdateQuests()
        {
            
        }

        public void WraithGripCreate()
        {
            WraithGripEffect = new MirEffect(1424, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 40, 40, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                BlendRate = 0.4f,
            };
            WraithGripEffect2 = new MirEffect(1444, 10, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 40, 40, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                BlendRate = 0.4f,
            };
        }
        public void WraithGripEnd()
        {
            WraithGripEffect?.Remove();
            WraithGripEffect = null;
            WraithGripEffect2?.Remove();
            WraithGripEffect2 = null;
        }
        public void MagicShieldCreate()
        {
            // 先清掉旧盾：Loop 效果不会自己结束，重复 new 会在列表里堆多层，
            // 加法混合叠两层以上整圈就冲白（之前"太白"的真正原因）
            if (MagicShieldEffect != null)
            {
                MagicShieldEffect.Remove();
                MagicShieldEffect = null;
            }

            // 护身法盾/道力魔盾：魔法盾的最高级表现——直接循环施法那套橙金光盾（MagicEx2 1900 起 17 帧）
            if (SuperiorShield)
                MagicShieldEffect = new MirEffect(1900, 17, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 10, 35, Globals.FireColour)
                {
                    Blend = true,
                    Target = this,
                    Loop = true,
                };
            else if (PurpleShield)
                MagicShieldEffect = new MirEffect(580, 3, TimeSpan.FromMilliseconds(200), LibraryFile.MagicEx4, 40, 40, Color.White)
                {
                    Blend = true,
                    BlendRate = 0.95F,      // 贴图是"中心黑、边缘亮"的球体，靠加法混合让中心自然透明
                    Target = this,
                    Loop = true,
                };
            else
                MagicShieldEffect = new MirEffect(850, 3, TimeSpan.FromMilliseconds(200), LibraryFile.Magic, 40, 40, Globals.WindColour)
                {
                    Blend = true,
                    Target = this,
                    Loop = true,
                };
            MagicShieldEffect.Process();
        }
        public void MagicShieldStruck()
        {
            MagicShieldEnd();

            if (SuperiorShield)
                MagicShieldEffect = new MirEffect(1900, 17, TimeSpan.FromMilliseconds(60), LibraryFile.MagicEx2, 10, 35, Globals.FireColour)
                {
                    Blend = true,
                    Target = this,
                    CompleteAction = MagicShieldCreate,
                };
            else if (PurpleShield)
                MagicShieldEffect = new MirEffect(583, 3, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 40, 40, Color.White)
                {
                    Blend = true,
                    BlendRate = 0.95F,
                    Target = this,
                    CompleteAction = MagicShieldCreate,
                };
            else
                MagicShieldEffect = new MirEffect(853, 3, TimeSpan.FromMilliseconds(100), LibraryFile.Magic, 40, 40, Globals.WindColour)
                {
                    Blend = true,
                    Target = this,
                    CompleteAction = MagicShieldCreate,
                };
            MagicShieldEffect.Process();

        }
        public void MagicShieldEnd()
        {
            MagicShieldEffect?.Remove();
            MagicShieldEffect = null;
        }
        public void AssaultCreate()
        {
            AssaultEffect = new MirEffect(740, 3, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 40, 40, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                Direction = Direction,
            };
            AssaultEffect.Process();
        }
        public void AssaultEnd()
        {
            AssaultEffect?.Remove();
            AssaultEffect = null;
        }
        public void CelestialLightCreate()
        {
            CelestialLightEffect = new MirEffect(300, 3, TimeSpan.FromMilliseconds(200), LibraryFile.MagicEx2, 40, 40, Globals.HolyColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
            CelestialLightEffect.Process();
        }
        public void CelestialLightStruck()
        {
            CelestialLightEnd();

            CelestialLightEffect = new MirEffect(303, 3, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 40, 40, Globals.HolyColour)
            {
                Blend = true,
                Target = this,
                CompleteAction = CelestialLightCreate,
            };
            CelestialLightEffect.Process();

        }
        public void CelestialLightEnd()
        {
            CelestialLightEffect?.Remove();
            CelestialLightEffect = null;
        }
        public void LifeStealCreate()
        {
            LifeStealEffect = new MirEffect(1260, 6, TimeSpan.FromMilliseconds(150), LibraryFile.MagicEx2, 40, 40, Globals.DarkColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
        }
        public void LifeStealEnd()
        {
            LifeStealEffect?.Remove();
            LifeStealEffect = null;
        }

        public void FrostBiteCreate()
        {
            FrostBiteEffect = new MirEffect(600, 7, TimeSpan.FromMilliseconds(150), LibraryFile.MagicEx5, 40, 40, Globals.IceColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
        }
        public void FrostBiteEnd()
        {
            FrostBiteEffect?.Remove();
            FrostBiteEffect = null;
        }
        // 苍龙护体持续光环（精修原版：MagicEx2 帧 2700 起 20 帧，100ms 循环挂身）
        public void TianmofutiCreate()
        {
            TianmofutiEffect = new MirEffect(2700, 20, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx2, 40, 40, Globals.FireColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
        }
        public void TianmofutiEnd()
        {
            TianmofutiEffect?.Remove();
            TianmofutiEffect = null;
        }
        public void SilenceCreate()
        {
            SilenceEffect = new MirEffect(680, 6, TimeSpan.FromMilliseconds(150), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
        }
        public void SilenceEnd()
        {
            SilenceEffect?.Remove();
            SilenceEffect = null;
        }
        public void BlindCreate()
        {
            BlindEffect = new MirEffect(680, 6, TimeSpan.FromMilliseconds(150), LibraryFile.ProgUse, 0, 0, Globals.NoneColour)
            {
                //Blend = true,
                Target = this,
                Loop = true,
                DrawColour = Color.Black,
                Opacity = 0.8F
            };

            if (this != User) return;

            AbyssEffect = new MirEffect(2100, 19, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                AdditionalOffSet = new Point(0, -64)
            };
        }
        public void BlindEnd()
        {
            BlindEffect?.Remove();
            BlindEffect = null;
            AbyssEffect?.Remove();
            AbyssEffect = null;
        }
        public void InfectionCreate()
        {
            InfectionEffect = new MirEffect(900, 7, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx5, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
              //  DrawColour = Color.SaddleBrown,
                Opacity = 0.8F
            };
        }
        public void InfectionEnd()
        {
            InfectionEffect?.Remove();
            InfectionEffect = null;
        }

        // 流星火雨灼伤：怪身上持续燃烧（Magic 920-922 三帧火焰，256×256，向上卷舌，120ms 循环）
        public void BurnCreate()
        {
            BurnEffect = new MirEffect(920, 3, TimeSpan.FromMilliseconds(120), LibraryFile.Magic, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                Opacity = 0.85F,
            };
        }
        public void BurnEnd()
        {
            BurnEffect?.Remove();
            BurnEffect = null;
        }


        public void DragonRepulseCreate()
        {
            DragonRepulseEffect = new MirEffect(1011, 4, TimeSpan.FromMilliseconds(150), LibraryFile.MagicEx4, 0, 0, Globals.NoneColour)
            {
                Target = this,
                Loop = true,
            };
            DragonRepulseEffect1 = new MirEffect(1031, 4, TimeSpan.FromMilliseconds(150), LibraryFile.MagicEx4, 80, 80, Globals.LightningColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
            };
        }
        public void DragonRepulseEnd()
        {
            DragonRepulseEffect?.Remove();
            DragonRepulseEffect = null;
            DragonRepulseEffect1?.Remove();
            DragonRepulseEffect1 = null;
        }

        public void RankingCreate()
        {
            RankingEffect = new MirEffect(3420, 7, TimeSpan.FromMilliseconds(150), LibraryFile.GameInter, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                AdditionalOffSet = new Point(0, -25)
            };
            RankingEffect.Process();
        }
        public void RankingEnd()
        {
            RankingEffect?.Remove();
            RankingEffect = null;
        }

        public void DeveloperCreate()
        {
            DeveloperEffect = new MirEffect(3400, 7, TimeSpan.FromMilliseconds(150), LibraryFile.GameInter, 0, 0, Globals.NoneColour)
            {
                Blend = true,
                Target = this,
                Loop = true,
                AdditionalOffSet = new Point(10, -25)
            };
            DeveloperEffect.Process();
        }
        public void DeveloperEnd()
        {
            DeveloperEffect?.Remove();
            DeveloperEffect = null;
        }

        public void ClearEffects()
        {
            MagicShieldEnd();
            CelestialLightEnd();
            WraithGripEnd();
            LifeStealEnd();
            SilenceEnd();
            BlindEnd();
            DragonRepulseEnd();
            RankingEnd();
            DeveloperEnd();
            AssaultEnd();
            FrostBiteEnd();
            InfectionEnd();

            for (int i = Effects.Count - 1; i >= 0; i--)
            {
                MirEffect effect = Effects[i];
                if (effect.Target == this && effect.Loop)
                {
                    effect.Remove();
                }
            }
        }

        public virtual void Remove()
        {
            GameScene.Game.MapControl.RemoveObject(this);
            ClearEffects();

            // ★ Fix: 从静态缓存中解除 NameLabel 引用
            // 不能调用 Dispose()，因为 NameLabel 走享元模式（同名怪物共享同一个 DXLabel 实例）
            // 正确做法：从列表中移除引用，当列表为空时再移除字典条目，让 GC 自然回收
            if (NameLabel != null)
            {
                if (!string.IsNullOrEmpty(Name) && NameLabels.TryGetValue(Name, out List<DXLabel> names))
                {
                    names.Remove(NameLabel);
                    if (names.Count == 0)
                        NameLabels.Remove(Name);
                }
                NameLabel = null;
            }

            // ★ Fix: 从静态缓存中解除 TitleNameLabel 引用
            if (TitleNameLabel != null)
            {
                if (!string.IsNullOrEmpty(Title) && NameLabels.TryGetValue(Title, out List<DXLabel> titles))
                {
                    titles.Remove(TitleNameLabel);
                    if (titles.Count == 0)
                        NameLabels.Remove(Title);
                }
                TitleNameLabel = null;
            }

            // ★ Fix: 从全局列表中解除 ChatLabel 引用
            // ChatLabel 不是享元模式，每次怪物发言都会创建新实例，需要在怪物移除时清理
            if (ChatLabel != null)
            {
                ChatLabels.Remove(ChatLabel);
                ChatLabel = null;
            }
        }
    }
}

