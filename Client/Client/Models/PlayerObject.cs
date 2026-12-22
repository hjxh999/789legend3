
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Client.Controls;
using Client.Envir;
using Client.Scenes;
using Client.Scenes.Views;
using Library;
using SlimDX;
using SlimDX.Direct3D9;
using static System.Net.Mime.MediaTypeNames;
using Frame = Library.Frame;
using S = Library.Network.ServerPackets;

namespace Client.Models
{
    public class PlayerObject : MapObject
    {
        public override ObjectType Race => ObjectType.Player;

        public const int FemaleOffSet = 5000, AssassinOffSet = 50000, RightHandOffSet = 50;

        #region Weaopon Librarys
        public Dictionary<int, LibraryFile> WeaponList = new Dictionary<int, LibraryFile>
        {
            [0] = LibraryFile.M_Weapon1,
            [1] = LibraryFile.M_Weapon2,
            [2] = LibraryFile.M_Weapon3,
            [3] = LibraryFile.M_Weapon4,
            [4] = LibraryFile.M_Weapon5,
            [5] = LibraryFile.M_Weapon6,
            [6] = LibraryFile.M_Weapon7,
            [10] = LibraryFile.M_Weapon10,
            [11] = LibraryFile.M_Weapon11,
            [12] = LibraryFile.M_Weapon12,
            [13] = LibraryFile.M_Weapon13,
            [14] = LibraryFile.M_Weapon14,
            [15] = LibraryFile.M_Weapon15,
            [16] = LibraryFile.M_Weapon16,

            [0 + FemaleOffSet] = LibraryFile.WM_Weapon1,
            [1 + FemaleOffSet] = LibraryFile.WM_Weapon2,
            [2 + FemaleOffSet] = LibraryFile.WM_Weapon3,
            [3 + FemaleOffSet] = LibraryFile.WM_Weapon4,
            [4 + FemaleOffSet] = LibraryFile.WM_Weapon5,
            [5 + FemaleOffSet] = LibraryFile.WM_Weapon6,
            [6 + FemaleOffSet] = LibraryFile.WM_Weapon7,
            [10 + FemaleOffSet] = LibraryFile.WM_Weapon10,
            [11 + FemaleOffSet] = LibraryFile.WM_Weapon11,
            [12 + FemaleOffSet] = LibraryFile.WM_Weapon12,
            [13 + FemaleOffSet] = LibraryFile.WM_Weapon13,
            [14 + FemaleOffSet] = LibraryFile.WM_Weapon14,
            [15 + FemaleOffSet] = LibraryFile.WM_Weapon15,
            [16 + FemaleOffSet] = LibraryFile.WM_Weapon16,

            [120] = LibraryFile.M_WeaponADL1,
            [122] = LibraryFile.M_WeaponADL2,
            [126] = LibraryFile.M_WeaponADL6,
            [120 + RightHandOffSet] = LibraryFile.M_WeaponADR1,
            [122 + RightHandOffSet] = LibraryFile.M_WeaponADR2,
            [126 + RightHandOffSet] = LibraryFile.M_WeaponADR6,

            [110] = LibraryFile.M_WeaponAOH1,
            [111] = LibraryFile.M_WeaponAOH2,
            [112] = LibraryFile.M_WeaponAOH3,
            [113] = LibraryFile.M_WeaponAOH3,
            [114] = LibraryFile.M_WeaponAOH4,
            [115] = LibraryFile.M_WeaponAOH5,
            [116] = LibraryFile.M_WeaponAOH6,


            [120 + FemaleOffSet] = LibraryFile.WM_WeaponADL1,
            [122 + FemaleOffSet] = LibraryFile.WM_WeaponADL2,
            [126 + FemaleOffSet] = LibraryFile.WM_WeaponADL6,
            [120 + FemaleOffSet + RightHandOffSet] = LibraryFile.WM_WeaponADR1,
            [122 + FemaleOffSet + RightHandOffSet] = LibraryFile.WM_WeaponADR2,
            [126 + FemaleOffSet + RightHandOffSet] = LibraryFile.WM_WeaponADR6,

            [110 + FemaleOffSet] = LibraryFile.WM_WeaponAOH1,
            [111 + FemaleOffSet] = LibraryFile.WM_WeaponAOH2,
            [112 + FemaleOffSet] = LibraryFile.WM_WeaponAOH3,
            [113 + FemaleOffSet] = LibraryFile.WM_WeaponAOH3,
            [114 + FemaleOffSet] = LibraryFile.WM_WeaponAOH4,
            [115 + FemaleOffSet] = LibraryFile.WM_WeaponAOH5,
            [116 + FemaleOffSet] = LibraryFile.WM_WeaponAOH6,
        };
        #endregion

        #region Helmet Librarys
        public Dictionary<int, LibraryFile> HelmetList = new Dictionary<int, LibraryFile>
        {
            [0] = LibraryFile.M_Helmet1,
            [1] = LibraryFile.M_Helmet2,
            [2] = LibraryFile.M_Helmet3,
            [3] = LibraryFile.M_Helmet4,
            [4] = LibraryFile.M_Helmet5,

            [10] = LibraryFile.M_Helmet11,
            [11] = LibraryFile.M_Helmet12,
            [12] = LibraryFile.M_Helmet13,
            [13] = LibraryFile.M_Helmet14,

            [0 + FemaleOffSet] = LibraryFile.WM_Helmet1,
            [1 + FemaleOffSet] = LibraryFile.WM_Helmet2,
            [2 + FemaleOffSet] = LibraryFile.WM_Helmet3,
            [3 + FemaleOffSet] = LibraryFile.WM_Helmet4,
            [4 + FemaleOffSet] = LibraryFile.WM_Helmet5,

            [10 + FemaleOffSet] = LibraryFile.WM_Helmet11,
            [11 + FemaleOffSet] = LibraryFile.WM_Helmet12,
            [12 + FemaleOffSet] = LibraryFile.WM_Helmet13,
            [13 + FemaleOffSet] = LibraryFile.WM_Helmet14,
            
            [0 + AssassinOffSet] = LibraryFile.M_HelmetA1,
            [1 + AssassinOffSet] = LibraryFile.M_HelmetA2,
            [2 + AssassinOffSet] = LibraryFile.M_HelmetA3,
            [3 + AssassinOffSet] = LibraryFile.M_HelmetA4,

            [0 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HelmetA1,
            [1 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HelmetA2,
            [2 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HelmetA3,
            [3 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HelmetA4,
        };
        #endregion

        #region Armour Librarys
        public Dictionary<int, LibraryFile> ArmourList = new Dictionary<int, LibraryFile>
        {
            [0] = LibraryFile.M_Hum,
            [1] = LibraryFile.M_HumEx1,
            [2] = LibraryFile.M_HumEx2,
            [3] = LibraryFile.M_HumEx3,
            [4] = LibraryFile.M_HumEx4,
            // 第 5 组（汉服/新娘装/圣诞装/礼服/婚纱/GM战袍/魔之战袍，shape 55~66）
            // 精修版用 M-HumEx5.Zl，实测与该文件（本工程 M-Costume.Zl）字节完全相同，故直接复用时装库
            [5] = LibraryFile.M_Costume,
            [10] = LibraryFile.M_HumEx10,
            [11] = LibraryFile.M_HumEx11,
            [12] = LibraryFile.M_HumEx12,
            [13] = LibraryFile.M_HumEx13,
            [14] = LibraryFile.M_Costume,


            [0 + FemaleOffSet] = LibraryFile.WM_Hum,
            [1 + FemaleOffSet] = LibraryFile.WM_HumEx1,
            [2 + FemaleOffSet] = LibraryFile.WM_HumEx2,
            [3 + FemaleOffSet] = LibraryFile.WM_HumEx3,
            [4 + FemaleOffSet] = LibraryFile.WM_HumEx4,
            [5 + FemaleOffSet] = LibraryFile.WM_Costume,
            [10 + FemaleOffSet] = LibraryFile.WM_HumEx10,
            [11 + FemaleOffSet] = LibraryFile.WM_HumEx11,
            [12 + FemaleOffSet] = LibraryFile.WM_HumEx12,
            [13 + FemaleOffSet] = LibraryFile.WM_HumEx13,
            [14 + FemaleOffSet] = LibraryFile.WM_Costume,


            [0 + AssassinOffSet] = LibraryFile.M_HumA,
            [1 + AssassinOffSet] = LibraryFile.M_HumAEx1,
            [2 + AssassinOffSet] = LibraryFile.M_HumAEx2,
            [3 + AssassinOffSet] = LibraryFile.M_HumAEx3,
            // 刺客第 4 组（汉服/新娘装/圣诞服/礼服/婚纱刺，shape 44~49）走精修版 M-HumAEx4
            // 与第 5 组（圣诞装尊享版刺，shape 59）——两库实测都等于本工程 M-CostumeA.Zl
            [4 + AssassinOffSet] = LibraryFile.M_CostumeA,
            [5 + AssassinOffSet] = LibraryFile.M_CostumeA,
            [14 + AssassinOffSet] = LibraryFile.M_CostumeA,
            
            [0 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HumA,
            [1 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HumAEx1,
            [2 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HumAEx2,
            [3 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_HumAEx3,
            [4 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_CostumeA,
            [5 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_CostumeA,
            [14 + AssassinOffSet + FemaleOffSet] = LibraryFile.WM_CostumeA,
        };
        #endregion

        #region Shield Librarys
        // 盾牌外观分三档：物品 Shape/10 = 0/1/2 → Shield1/Shield2/Shield3
        // 帧号与人体库同构：DrawFrame + 衣服组(ArmourShape%11)*5000，盾库只有 0~9 组
        public Dictionary<int, LibraryFile> ShieldList = new Dictionary<int, LibraryFile>
        {
            [0] = LibraryFile.M_Shield1,
            [1] = LibraryFile.M_Shield2,
            [2] = LibraryFile.M_Shield3,

            [0 + FemaleOffSet] = LibraryFile.WM_Shield1,
            [1 + FemaleOffSet] = LibraryFile.WM_Shield2,
            [2 + FemaleOffSet] = LibraryFile.WM_Shield3,
        };
        #endregion


        public string GuildRank
        {
            get { return _GuildRank; }
            set
            {
                if (_GuildRank == value) return;

                _GuildRank = value;

                NameChanged();
            }
        }
        private string _GuildRank;


        public virtual MirClass Class { get; set; }

        public MirLibrary HairLibrary, HelmetLibrary;
        public int HairType;
        public Color HairColour;
        public int HairTypeOffSet;
        public int HelmetShape;

        public int HairFrame => DrawFrame + (HairType - 1) * HairTypeOffSet;
        public int HelmetFrame => DrawFrame + ((HelmetShape % 10) - 1) * ArmourShapeOffSet + ArmourShift;

        public MirLibrary WeaponLibrary1, WeaponLibrary2;
        public int WeaponShapeOffSet { get; set; }
        public int WeaponShape { get; set; }
        public int LibraryWeaponShape { get; set; }
        public int WeaponFrame => DrawFrame + (WeaponShape % 10) * WeaponShapeOffSet;

        public MirLibrary BodyLibrary;
        public int ArmourShapeOffSet;
        public int ArmourShape;
        public int ArmourShift;
        public Color ArmourColour;
        public int ArmourFrame => DrawFrame + (ArmourShape % 11) * ArmourShapeOffSet + ArmourShift;

        // 盾牌（世界内显示）：Shape<0 表示没戴盾
        public MirLibrary ShieldLibrary;
        public int ShieldShape = -1;
        public int ShieldGroup => Math.Min(ArmourShape % 11, 9);
        public int ShieldFrame => DrawFrame + ShieldGroup * 5000;

        public MirLibrary HorseLibrary, HorseShapeLibrary, HorseShapeLibrary2, HorseJinLionLibrary;
        public int HorseShape;
        // C224：金狮坐骑用独立美术库 Horse_JinLion.Zl，帧号从 0 起，不再叠加 (Horse-1)*5000
        // C225：金狮素材 2441/2451/2461/2471 四组整体晚 1 帧（2440/2450/2460/2470 是空帧），
        //       奔跑时下/左下/左/左上 四个方向会闪空帧；这里把这四组回映到真实帧。
        public static int JinLionFrame(int frame)
        {
            if ((frame >= 2440 && frame <= 2445) ||
                (frame >= 2450 && frame <= 2455) ||
                (frame >= 2460 && frame <= 2465) ||
                (frame >= 2470 && frame <= 2475))
                return frame + 1;

            return frame;
        }

        public int HorseFrame => Horse == HorseType.JinLion ? JinLionFrame(DrawFrame) : DrawFrame + ((int) Horse - 1)*5000;
        public HorseType Horse;

        public int ArmourImage;

        public bool DrawWeapon;


        public int CharacterIndex;

        public PlayerObject()
        {
            
        }
        public PlayerObject(S.ObjectPlayer info)
        {
            CharacterIndex = info.Index;

            ObjectID = info.ObjectID;

            Name = info.Name;
            NameColour = info.NameColour;

            Class = info.Class;
            Gender = info.Gender;

            Poison = info.Poison;

            foreach (BuffType type in info.Buffs)
                VisibleBuffs.Add(type);

            Title = string.IsNullOrEmpty(info.GuildName) ? "" : $"[{info.GuildName}]";

            // C289 师徒系统
            IsMaster = info.IsMaster;
            MasterName = info.MasterName;

            CurrentLocation = info.Location;
            Direction = info.Direction;
            
            HairType = info.HairType;
            HairColour = info.HairColour;

            ArmourShape = info.Armour;
            ArmourColour = info.ArmourColour;
            LibraryWeaponShape = info.Weapon;
            HorseShape = info.HorseShape;
            HelmetShape = info.Helmet;
            ShieldShape = info.Shield;

            ArmourImage = info.ArmourImage;


            Light = info.Light;

            Dead = info.Dead;
            Horse = info.Horse;

            UpdateLibraries();
            
            SetFrame(new ObjectAction(!Dead ? MirAction.Standing : MirAction.Dead, MirDirection.Up, CurrentLocation));

            GameScene.Game.MapControl.AddObject(this);
        }

        public void UpdateLibraries()
        {
            LibraryFile file;

            WeaponLibrary2 = null;

            Frames = new Dictionary<MirAnimation, Frame>(FrameSet.Players);

            CEnvir.LibraryList.TryGetValue(LibraryFile.Horse, out HorseLibrary);
            CEnvir.LibraryList.TryGetValue(LibraryFile.HorseJinLion, out HorseJinLionLibrary);

            HorseShapeLibrary = null;
            HorseShapeLibrary2 = null;

            if (LibraryWeaponShape >= 1000)
                WeaponShape = LibraryWeaponShape - 1000;
            else
                WeaponShape = LibraryWeaponShape;


            switch (HorseShape)
            {
                case 1:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseIron, out HorseShapeLibrary);
                    break;
                case 2:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseSilver, out HorseShapeLibrary);
                    break;
                case 3:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseGold, out HorseShapeLibrary);
                    break;
                case 4:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseBlue, out HorseShapeLibrary);
                    break;
                case 5:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseDark, out HorseShapeLibrary);
                    CEnvir.LibraryList.TryGetValue(LibraryFile.HorseDarkEffect, out HorseShapeLibrary2);
                    break;
            }
            

            switch (Class)
            {
                case MirClass.Warrior:
                case MirClass.Wizard:
                case MirClass.Taoist:
                    ArmourShapeOffSet = 5000;
                    WeaponShapeOffSet = 5000;
                    HairTypeOffSet = 5000;

                    switch (Gender)
                    {
                        case MirGender.Male:

                            if (!ArmourList.TryGetValue(ArmourShape / 11, out file))
                            {
                                file = LibraryFile.M_Hum;
                                ArmourShape = 0;
                            }

                            CEnvir.LibraryList.TryGetValue(file, out BodyLibrary);

                            CEnvir.LibraryList.TryGetValue(LibraryFile.M_Hair, out HairLibrary);


                            if (!HelmetList.TryGetValue(HelmetShape / 10, out file)) file = LibraryFile.None;
                            CEnvir.LibraryList.TryGetValue(file, out HelmetLibrary);


                            if (!WeaponList.TryGetValue(LibraryWeaponShape / 10, out file)) file = LibraryFile.None;
                            CEnvir.LibraryList.TryGetValue(file, out WeaponLibrary1);
                            break;
                        case MirGender.Female:
                            if (!ArmourList.TryGetValue(ArmourShape / 11 + FemaleOffSet, out file))
                            {
                                file = LibraryFile.WM_Hum;
                                ArmourShape = 0;
                            }

                            CEnvir.LibraryList.TryGetValue(file, out BodyLibrary);

                            CEnvir.LibraryList.TryGetValue(LibraryFile.WM_Hair, out HairLibrary);

                            if (!HelmetList.TryGetValue(HelmetShape / 10 + FemaleOffSet, out file)) file = LibraryFile.None;
                            CEnvir.LibraryList.TryGetValue(file, out HelmetLibrary);

                            if (!WeaponList.TryGetValue(LibraryWeaponShape / 10 + FemaleOffSet, out file)) file = LibraryFile.None;

                            CEnvir.LibraryList.TryGetValue(file, out WeaponLibrary1);
                            break;
                    }
                    break;
                case MirClass.Assassin:
                    ArmourShapeOffSet = 3000;
                    WeaponShapeOffSet = 5000;
                    HairTypeOffSet = 5000;

                    switch (Gender)
                    {
                        case MirGender.Male:
                            if (!ArmourList.TryGetValue(ArmourShape / 11 + AssassinOffSet, out file))
                            {
                                file = LibraryFile.M_HumA;
                                ArmourShape = 0;
                            }

                            CEnvir.LibraryList.TryGetValue(file, out BodyLibrary);

                            CEnvir.LibraryList.TryGetValue(LibraryFile.M_HairA, out HairLibrary);

                            if (!HelmetList.TryGetValue(HelmetShape / 10 + AssassinOffSet, out file)) file = LibraryFile.None;
                            CEnvir.LibraryList.TryGetValue(file, out HelmetLibrary);

                            if (!WeaponList.TryGetValue(LibraryWeaponShape / 10, out file)) file = LibraryFile.None;

                            CEnvir.LibraryList.TryGetValue(file, out WeaponLibrary1);

                            // 3.0.0.46：主手和副手共用同一个 WeaponFrame（由 WeaponShape 算出的唯一帧号），
                            // 原来的副手层是按"主手 shape + RightHandOffSet"去 WeaponList 里猜一个 ADR 图集，
                            // 画出来就是同一把武器的第二份，而且位置完全重叠。刺客假人拿 1200~1269 段武器时，
                            // 每个方向都会被画两遍 —— 看到的就是"两把武器叠在一起"。
                            // 协议里没有副手外观字段，这里不再加载副手层。
                            break;
                        case MirGender.Female:
                            if (!ArmourList.TryGetValue(ArmourShape / 11 + AssassinOffSet + FemaleOffSet, out file))
                            {
                                file = LibraryFile.WM_HumA;
                                ArmourShape = 0;
                            }

                            CEnvir.LibraryList.TryGetValue(file, out BodyLibrary);
                            CEnvir.LibraryList.TryGetValue(LibraryFile.WM_HairA, out HairLibrary);

                            if (!HelmetList.TryGetValue(HelmetShape / 10 + AssassinOffSet + FemaleOffSet, out file)) file = LibraryFile.None;
                            CEnvir.LibraryList.TryGetValue(file, out HelmetLibrary);

                            if (!WeaponList.TryGetValue(LibraryWeaponShape / 10 + FemaleOffSet, out file)) file = LibraryFile.None;

                            CEnvir.LibraryList.TryGetValue(file, out WeaponLibrary1);

                            // 3.0.0.46：主手和副手共用同一个 WeaponFrame（由 WeaponShape 算出的唯一帧号），
                            // 原来的副手层是按"主手 shape + RightHandOffSet"去 WeaponList 里猜一个 ADR 图集，
                            // 画出来就是同一把武器的第二份，而且位置完全重叠。刺客假人拿 1200~1269 段武器时，
                            // 每个方向都会被画两遍 —— 看到的就是"两把武器叠在一起"。
                            // 协议里没有副手外观字段，这里不再加载副手层。
                            break;
                    }
                    break;
            }

            // 盾牌库：物品 Shape/10 选档（0/1/2 → Shield1/2/3，超出按最高档），男女各一套
            // 刺客不走：盾库按标准身形 5000 帧一组做，刺客是 3000 帧一组且带 ArmourShift，套上去会错位
            ShieldLibrary = null;
            if (ShieldShape >= 0 && Class != MirClass.Assassin)
            {
                int shieldKey = Math.Min(ShieldShape / 10, 2);
                if (Gender == MirGender.Female) shieldKey += FemaleOffSet;

                if (ShieldList.TryGetValue(shieldKey, out file))
                    CEnvir.LibraryList.TryGetValue(file, out ShieldLibrary);
            }
        }

        public override void SetAnimation(ObjectAction action)
        {
            MirAnimation animation;
            DrawWeapon = true;
            MagicType type;
            switch (action.Action)
            {
                case MirAction.Standing:
                    //if(VisibleBuffs.Contains(BuffType.Stealth))
                    animation = MirAnimation.Standing;

                    if (CEnvir.Now < StanceTime)
                        animation = MirAnimation.Stance;

                    if (VisibleBuffs.Contains(BuffType.Cloak))
                        animation = MirAnimation.CreepStanding;

                    if (Horse != HorseType.None)
                        animation = MirAnimation.HorseStanding;

                    if (VisibleBuffs.Contains(BuffType.DragonRepulse))
                        animation = MirAnimation.DragonRepulseMiddle;
                    else if (CurrentAnimation == MirAnimation.DragonRepulseMiddle)
                        animation = MirAnimation.DragonRepulseEnd;

                    break;
                case MirAction.Moving:
                    //if(VisibleBuffs.Contains(BuffType.Stealth))
                  
                    animation = MirAnimation.Walking;

                    if (Horse != HorseType.None)
                        animation = MirAnimation.HorseWalking;

                    if ((MagicType)action.Extra[1] == MagicType.ShoulderDash || (MagicType)action.Extra[1] == MagicType.Assault || (MagicType)action.Extra[1] == MagicType.ReigningStep)
                        animation = MirAnimation.Combat8;
                    else if(VisibleBuffs.Contains(BuffType.Cloak))
                        animation = VisibleBuffs.Contains(BuffType.GhostWalk) ? MirAnimation.CreepWalkFast : MirAnimation.CreepWalkSlow;
                    else if ((int) action.Extra[0] >= 2)
                    {
                        animation = MirAnimation.Running;
                        if (Horse != HorseType.None)
                            animation = MirAnimation.HorseRunning;
                    }
                    break;
                case MirAction.Pushed:
                    animation = MirAnimation.Pushed;
                    break;
                case MirAction.Attack:
                    type = (MagicType)action.Extra[1];
                    animation = Functions.GetAttackAnimation(Class, LibraryWeaponShape, type);
                    break;
                case MirAction.Mining:
                    animation = Functions.GetAttackAnimation(Class, LibraryWeaponShape, MagicType.None);
                    break;
                case MirAction.RangeAttack:
                    animation = MirAnimation.Combat1;
                    break;
                case MirAction.Spell:
                    type = (MagicType) action.Extra[0];
                    
                    switch (type)
                    {
                        case MagicType.SwirlingBlade:
                        case MagicType.MaelstromBlade:
                        case MagicType.ReigningStep:
                            animation = MirAnimation.Combat1;
                            break;
                        default:
                            animation = Functions.GetMagicAnimation(type);
                            break;
                    }

                    if (type == MagicType.PoisonousCloud)
                        DrawWeapon = false;
                    break;
                    // case MirAction.Struck:
                    //    animation = MirAnimation.Struck;
                    // if (Horse != HorseType.None)
                    //    animation = MirAnimation.HorseStruck;
                    //break;
                case MirAction.Die:
                    animation = MirAnimation.Die;
                    break;
                case MirAction.Dead:
                    animation = MirAnimation.Dead;
                    break;
                case MirAction.Harvest:
                    animation = MirAnimation.Harvest;
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }

            CurrentAnimation = animation;
            if (!Frames.TryGetValue(CurrentAnimation, out CurrentFrame))
                CurrentFrame = Frame.EmptyFrame;
        }

        public sealed override void SetFrame(ObjectAction action)
        {
            base.SetFrame(action);

            switch (action.Action)
            {
                case MirAction.Spell:
                case MirAction.Attack:
                    StanceTime = CEnvir.Now.AddSeconds(3);
                    break;
            }

            switch (Class)
            {
                case MirClass.Assassin:
                    switch (CurrentAnimation)
                    {
                        case MirAnimation.Standing:
                            ArmourShift = 0;
                            break;
                        case MirAnimation.Walking:
                            ArmourShift = 1600;
                            break;
                        case MirAnimation.Running:
                            ArmourShift = 1600;
                            break;
                        case MirAnimation.CreepStanding:
                            ArmourShift = 240;
                            break;
                        case MirAnimation.CreepWalkSlow:
                        case MirAnimation.CreepWalkFast:
                            ArmourShift = 240;
                            break;
                        case MirAnimation.Pushed:
                            ArmourShift = 160;
                            //pushed 2 = 160
                            break;
                        case MirAnimation.Combat1:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.Combat2:
                            ;//  throw new NotImplementedException();
                            break;
                        case MirAnimation.Combat3:
                            ArmourShift = 0;
                            break;
                        case MirAnimation.Combat4:
                            ArmourShift = 80;
                            break;
                        case MirAnimation.Combat5:
                            ArmourShift = 400;
                            break;
                        case MirAnimation.Combat6:
                            ArmourShift = 400;
                            break;
                        case MirAnimation.Combat7:
                            ArmourShift = 400;
                            break;
                        case MirAnimation.Combat8:
                            ArmourShift = 720;
                            break;
                        case MirAnimation.Combat9:
                            ArmourShift = -960;
                            break;
                        case MirAnimation.Combat10:
                            ArmourShift = -480;
                            break;
                        case MirAnimation.Combat11:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.Combat12:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.Combat13:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.Combat14:
                        case MirAnimation.DragonRepulseStart:
                        case MirAnimation.DragonRepulseMiddle:
                        case MirAnimation.DragonRepulseEnd:
                            ArmourShift = 0;
                            break;
                        case MirAnimation.Harvest:
                            ArmourShift = 160;
                            break;
                        case MirAnimation.Stance:
                            ArmourShift = 160;
                            break;
                        case MirAnimation.Struck:
                            ArmourShift = -640;
                            break;
                        case MirAnimation.Die:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.Dead:
                            ArmourShift = -400;
                            break;
                        case MirAnimation.HorseStanding:
                            ArmourShift = 80;
                            break;
                        case MirAnimation.HorseWalking:
                            ArmourShift = 80;
                            break;
                        case MirAnimation.HorseRunning:
                            ArmourShift = 80;
                            break;
                        case MirAnimation.HorseStruck:
                            ArmourShift = 80;
                            break;
                        default:
                            throw new ArgumentOutOfRangeException();
                    }
                    break;
            }

        }

        public override void SetAction(ObjectAction action)
        {
            base.SetAction(action);

            switch (CurrentAction)
            {
                case MirAction.Attack:
                    switch (MagicType)
                    {
                        #region Sweet Brier and Karma (Karma should have different attack will do later if can be bothered)
                        case MagicType.SweetBrier:
                        case MagicType.Karma:
                            if (LibraryWeaponShape >= 1200)
                            {
                                Effects.Add(new MirEffect(300, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 20, 70, Globals.NoneColour) //Element style?
                                {
                                    Blend = true,
                                    Target = this,
                                    DrawColour = Globals.NoneColour,
                                    Direction = Direction,
                                });
                            }
                            else if (LibraryWeaponShape >= 1100)
                            {
                                Effects.Add(new MirEffect(100, 6, TimeSpan.FromMilliseconds(100), LibraryFile.MagicEx4, 20, 70, Globals.NoneColour) //Element style?
                                {
                                    Blend = true,
                                    Target = this,
                                    DrawColour = Globals.NoneColour,
                                    Direction = Direction,
                                });
                            }

                            if (Gender == MirGender.Male)
                                DXSoundManager.Play(SoundIndex.SweetBrierMale);
                            else
                                DXSoundManager.Play(SoundIndex.SweetBrierFemale);
                            break;
                            #endregion
                    }
                    break;

            }
        }
        

        
        public override void Draw()
        {
            if (BodyLibrary == null) return;

            switch (Direction)
            {
                case MirDirection.Up:
                case MirDirection.UpRight:
                case MirDirection.Right:
                case MirDirection.Left:
                case MirDirection.UpLeft:
                    break;
                case MirDirection.DownRight:
                case MirDirection.Down:
                case MirDirection.DownLeft:
                    switch (ArmourImage)
                    {
                        //All
                        case 962:
                        case 972:
                        //3.0 翅膀：朝下时先不画，等身体画完再叠在前面
                        case 2033:
                        case 2034:
                        case 2035:
                        case 2036:
                        case 2037:
                        case 2038:
                        case 2039:
                            break;
                        default:
                            DrawWings();
                            break;

                    }
                    break;
            }
            DrawBody(true);


            switch (Direction)
            {
                case MirDirection.Up:
                case MirDirection.UpRight:
                case MirDirection.Right:
                case MirDirection.Left:
                case MirDirection.UpLeft:
                    DrawWings();
                    break;
                case MirDirection.DownRight:
                case MirDirection.Down:
                case MirDirection.DownLeft:
                    switch (ArmourImage)
                    {
                        //All
                        case 962:
                        case 972:
                        //3.0 翅膀：身体画完后叠加在前面
                        case 2033:
                        case 2034:
                        case 2035:
                        case 2036:
                        case 2037:
                        case 2038:
                        case 2039:
                            DrawWings();
                            break;
                    }
                    break;
            }

            DrawWeaponEffect();

            DrawMirrorGhosts();
        }

        // ===== 分身术：幻影分身（纯客户端视觉，跟随本体移动、到期淡出） =====
        public sealed class MirrorGhost
        {
            public int OffX;          // 相对本体的格子偏移：本体走，幻影跟着走
            public int OffY;
            public MirDirection Dir;
            public int Frame;          // 生成那一刻的帧，定格用（不再跟本体动作）
            public DateTime End;
        }

        public List<MirrorGhost> MirrorGhosts = new List<MirrorGhost>();
        private const int MirrorGhostLifeMs = 60000;

        public void SpawnMirrorGhosts(int count = 3)
        {
            if (count < 1) count = 1;
            if (count > 3) count = 3;

            DateTime end = CEnvir.Now.AddMilliseconds(MirrorGhostLifeMs);

            // 幻影还在有效期内：刷新时长；等级升上来后数量不够的，这一次补足，别只延时间
            bool refreshing = MirrorGhosts.Count > 0 && CEnvir.Now < MirrorGhosts[0].End;

            if (refreshing)
            {
                foreach (MirrorGhost g in MirrorGhosts) g.End = end;

                if (MirrorGhosts.Count >= count) return;
            }
            else
            {
                MirrorGhosts.Clear();
            }

            // 在周围 1~2 格随机撒幻影（不含本体脚下），
            // 真身在服务端被随机挪到附近，看起来就是「分不清哪个是真的」
            List<Point> used = new List<Point>();

            foreach (MirrorGhost g in MirrorGhosts)
                used.Add(new Point(g.OffX, g.OffY));

            for (int n = MirrorGhosts.Count; n < count; n++)
            {
                for (int tries = 0; tries < 24; tries++)
                {
                    int ox = CEnvir.Random.Next(-2, 3);
                    int oy = CEnvir.Random.Next(-2, 3);

                    if (ox == 0 && oy == 0) continue;                       // 不给本体脚下放
                    Point pt = new Point(ox, oy);
                    if (used.Contains(pt)) continue;

                    used.Add(pt);
                    MirrorGhosts.Add(new MirrorGhost
                    {
                        OffX = ox,
                        OffY = oy,
                        Dir = Direction,          // 与本体同朝向，帧表就不会错位
                        Frame = DrawFrame,        // 定格在施法瞬间的站立帧
                        End = end,
                    });
                    break;
                }
            }
        }

        private void DrawMirrorGhosts()
        {
            if (MirrorGhosts.Count == 0) return;

            DateTime now = CEnvir.Now;

            if (now >= MirrorGhosts[0].End)
            {
                MirrorGhosts.Clear();
                return;
            }

            int saveX = DrawX, saveY = DrawY;
            MirDirection saveDir = Direction;
            int saveFrame = DrawFrame;
            MirAnimation saveAnim = CurrentAnimation;

            double left = (MirrorGhosts[0].End - now).TotalMilliseconds / MirrorGhostLifeMs;
            // 前 85% 完全实心（和真身一模一样，分不出来），最后 15% 才淡出消失
            float alpha = left > 0.85 ? 1.0f : (float)(left / 0.85);

            // 动作不再定格：幻影和本体同步播放走/跑/攻击/施法动画，
            // 原来这里强制 Standing + 固定帧，才会出现「一个姿势从一格闪到另一格」。
            foreach (MirrorGhost g in MirrorGhosts)
            {
                int gx = CurrentLocation.X + g.OffX;
                int gy = CurrentLocation.Y + g.OffY;

                // 真身正好站在某个幻影格上时，跳过绘制，避免把本体盖住
                if (gx == CurrentLocation.X && gy == CurrentLocation.Y) continue;

                // 世界格坐标 → 屏幕坐标：与地图背景同一套算法（含镜头的平滑位移补偿）
                DrawX = (gx - User.CurrentLocation.X + MapControl.OffSetX) * MapControl.CellWidth - User.MovingOffSet.X;
                DrawY = (gy - User.CurrentLocation.Y + MapControl.OffSetY) * MapControl.CellHeight - User.MovingOffSet.Y;

                if (alpha >= 0.999f)
                {
                    DrawBody(false);                  // 实心，和真身同款
                }
                else
                {
                    DXManager.SetBlend(true, alpha);
                    DrawBody(false);
                    DXManager.SetBlend(false);
                }
            }

            DrawX = saveX;
            DrawY = saveY;
            Direction = saveDir;
            DrawFrame = saveFrame;
            CurrentAnimation = saveAnim;
        }
        public override void DrawBlend()
        {
            if (BodyLibrary == null) return;

            DXManager.SetBlend(true, 0.60F);

            DrawBody(false);
            DXManager.SetBlend(false); 
        }

        public void DrawBody(bool shadow)
        {
            
            Surface oldSurface = DXManager.CurrentSurface;
            DXManager.SetSurface(DXManager.ScratchSurface);
            DXManager.Device.Clear(ClearFlags.Target, 0, 0, 0);
            DXManager.Sprite.Flush();

            int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;


            MirImage image;
            switch (Direction)
            {
                case MirDirection.Up:
                case MirDirection.DownLeft:
                case MirDirection.Left:
                case MirDirection.UpLeft:
                    if (!DrawWeapon) break;
                    image = WeaponLibrary1?.GetImage(WeaponFrame);
                    if (image == null) break;

                    WeaponLibrary1.Draw(WeaponFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);
                    break;
                default:
                    if (!DrawWeapon) break;
                    image = WeaponLibrary2?.GetImage(WeaponFrame);
                    if (image == null) break;

                    WeaponLibrary2.Draw(WeaponFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);

                    break;
            }

            // 背对镜头的方向：盾牌在身体之后（3.0.0.46-C02：与下面那次互斥，否则同一帧画两遍）
            if (Direction == MirDirection.Up || Direction == MirDirection.UpLeft || Direction == MirDirection.UpRight)
                DrawShield(ref l, ref t, ref r, ref b);

            image = BodyLibrary?.GetImage(ArmourFrame);
            if (image != null)
            {
                BodyLibrary.Draw(ArmourFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                if (ArmourColour.ToArgb() != 0)
                    BodyLibrary.Draw(ArmourFrame, DrawX, DrawY, ArmourColour, true, 1F, ImageType.Overlay);

                l = Math.Min(l, DrawX + image.OffSetX);
                t = Math.Min(t, DrawY + image.OffSetY);
                r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                b = Math.Max(b, image.Height + DrawY + image.OffSetY);
            }


            if (HelmetShape > 0)
            {
                image = HelmetLibrary?.GetImage(HelmetFrame);
                if (image != null)
                {
                    HelmetLibrary.Draw(HelmetFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);
                }
            }
            else
            {
                image = HairLibrary.GetImage(HairFrame);
                if (HairType > 0 && image != null)
                {
                    HairLibrary.Draw(HairFrame, DrawX, DrawY, HairColour, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);
                }
            }

            // 面向镜头的方向：盾牌在身体之上、武器之下（3.0.0.46-C02：与上面那次互斥）
            if (Direction != MirDirection.Up && Direction != MirDirection.UpLeft && Direction != MirDirection.UpRight)
                DrawShield(ref l, ref t, ref r, ref b);

            switch (Direction)
            {
                case MirDirection.UpRight:
                case MirDirection.Right:
                case MirDirection.DownRight:
                case MirDirection.Down:
                    if (!DrawWeapon) break;
                    image = WeaponLibrary1?.GetImage(WeaponFrame);
                    if (image == null) break;

                    WeaponLibrary1.Draw(WeaponFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);
                    break;
                default:
                    if (!DrawWeapon) break;
                    image = WeaponLibrary2?.GetImage(WeaponFrame);
                    if (image == null) break;

                    WeaponLibrary2.Draw(WeaponFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

                    l = Math.Min(l, DrawX + image.OffSetX);
                    t = Math.Min(t, DrawY + image.OffSetY);
                    r = Math.Max(r, image.Width + DrawX + image.OffSetX);
                    b = Math.Max(b, image.Height + DrawY + image.OffSetY);
                    break;
            }

            DXManager.SetSurface(oldSurface);
            float oldOpacity = DXManager.Opacity;
            
            if (shadow)
            {
                switch (CurrentAnimation)
                {
                    case MirAnimation.HorseStanding:
                    case MirAnimation.HorseWalking:
                    case MirAnimation.HorseRunning:
                    case MirAnimation.HorseStruck:
                        (Horse == HorseType.JinLion ? HorseJinLionLibrary : HorseLibrary)?.Draw(HorseFrame, DrawX, DrawY, Color.Black, true, 0.5F, ImageType.Shadow);
                        break;
                    default:
                        DrawShadow2(l, t, r, b);
                        break;
                }
            }

            if (oldOpacity != Opacity && !DXManager.Blending) DXManager.SetOpacity(Opacity);


            switch (CurrentAnimation)
            {
                case MirAnimation.HorseStanding:
                case MirAnimation.HorseWalking:
                case MirAnimation.HorseRunning:
                case MirAnimation.HorseStruck:

                    // 5~9 号为转生坐骑（白独角兽/红独角兽/云马/火焰狮/蓝豹·犀牛）。
                    // 马铠分库（铁/银/金/蓝/黑）只在每个 5000 帧块的前两块有画，帧号加上 (Horse-1)*5000 后会整块越界 → 马完全不可见。
                    // 转生坐骑一律直接画 Horse.Zl 对应区块（美术在 2240~2552，覆盖站/走/跑/受击）。
                    // C224：金狮坐骑走独立美术库（Horse_JinLion.Zl，帧号 0 起）
                    if (Horse == HorseType.JinLion)
                    {
                        HorseJinLionLibrary?.Draw(HorseFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                    }
                    else if ((byte)Horse >= 5)
                    {
                        HorseLibrary?.Draw(HorseFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                    }
                    else
                    switch (HorseShape)
                    {
                        case 0:
                            HorseLibrary?.Draw(HorseFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                            break;
                        case 1:
                        case 2:
                        case 3:
                            HorseShapeLibrary?.Draw(HorseFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                            break;
                        case 4:
                            HorseShapeLibrary?.Draw(DrawFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                            break;
                        case 5:
                            HorseShapeLibrary?.Draw(DrawFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                            if(shadow)
                                HorseShapeLibrary2?.DrawBlend(DrawFrame, DrawX, DrawY, Color.White, true, Opacity, ImageType.Image);
                            break;

                    }

                    break;
            }



            DXManager.Sprite.Draw(DXManager.ScratchTexture, Rectangle.FromLTRB(l, t, r, b), Vector3.Zero, new Vector3(l, t, 0), DrawColour);
            CEnvir.DPSCounter++;
            if (oldOpacity != Opacity && !DXManager.Blending) DXManager.SetOpacity(oldOpacity);

        }
        // 世界内画盾牌（只画盾牌贴图，帧号与人体同组同帧），同时把外接矩形撑进 ScratchTexture
        private bool DrawShield(ref int l, ref int t, ref int r, ref int b)
        {
            if (ShieldLibrary == null || ShieldShape < 0) return false;

            MirImage shieldImage = ShieldLibrary.GetImage(ShieldFrame);
            if (shieldImage == null) return false;

            ShieldLibrary.Draw(ShieldFrame, DrawX, DrawY, Color.White, true, 1F, ImageType.Image);

            l = Math.Min(l, DrawX + shieldImage.OffSetX);
            t = Math.Min(t, DrawY + shieldImage.OffSetY);
            r = Math.Max(r, shieldImage.Width + DrawX + shieldImage.OffSetX);
            b = Math.Max(b, shieldImage.Height + DrawY + shieldImage.OffSetY);
            return true;
        }

        // 3.0.0.154-C78：影子形态缓存 + 底部对齐脚底。
        // 同一方向同一动作内，包围盒与帧图参数一律冻结在首帧，走路换帧时影子形状与锚点都不变，
        // 只随 DrawX/DrawY 平移；再用首帧算出的「包围盒底 - 身体底」修正，让影子压在脚下而不是被身体盖住。
        private int _shadowKey = int.MinValue;
        private Rectangle _shadowRel;
        private int _shadowOy, _shadowImgH, _shadowSox, _shadowSoy, _shadowDy;

        public void DrawShadow2(int l, int t, int r, int b)
        {
            MirImage image = BodyLibrary?.GetImage(ArmourFrame);

            if (image == null) return;
            if (r <= l || b <= t) return;

            int key = ((int)Direction << 12) | ((int)CurrentAnimation & 0xFFF);

            if (key != _shadowKey)
            {
                _shadowKey = key;
                _shadowRel = new Rectangle(l - DrawX, t - DrawY, r - l, b - t);
                _shadowOy = image.OffSetY;
                _shadowImgH = image.Height;
                _shadowSox = image.ShadowOffSetX;
                _shadowSoy = image.ShadowOffSetY;
                _shadowDy = b - (DrawY + image.OffSetY + image.Height);
            }

            int sl = DrawX + _shadowRel.Left;
            int st = DrawY + _shadowRel.Top;
            int sr = sl + _shadowRel.Width;
            int sb = st + _shadowRel.Height;

            if (sr <= sl || sb <= st) return;

            Matrix m = Matrix.Scaling(1F, 0.5f, 0);

            m.M21 = -0.50F;
            DXManager.Sprite.Transform = m * Matrix.Translation(
                sl + _shadowSox,
                st + _shadowRel.Height / 2 + _shadowRel.Width / 4 - _shadowDy + _shadowSoy, 0);

            DXManager.Device.SetSamplerState(0, SamplerState.MinFilter, TextureFilter.None);

            float oldOpacity = DXManager.Opacity;
            if (oldOpacity != 0.5F) DXManager.SetOpacity(0.5F);
            DXManager.Sprite.Draw(DXManager.ScratchTexture, Rectangle.FromLTRB(sl, st, sr, sb), Vector3.Zero, Vector3.Zero, Color.Black);

            DXManager.Sprite.Transform = Matrix.Identity;
            DXManager.Device.SetSamplerState(0, SamplerState.MinFilter, TextureFilter.Point);

            if (0.5F != oldOpacity) DXManager.SetOpacity(oldOpacity);
        }

        public override void DrawHealth()
        {
            if (this == User && !Config.ShowUserHealth) return;

            ClientObjectData data;
            if (!GameScene.Game.DataDictionary.TryGetValue(ObjectID, out data)) return;

            if (!GameScene.Game.IsAlly(ObjectID) && User.Buffs.All(x => x.Type != BuffType.Developer)) return;

            if (data.MaxHealth > 0)
            {
                MirLibrary library;

                if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Interface, out library)) return;


                float percent = Math.Min(1, Math.Max(0, data.Health / (float)data.MaxHealth));

                if (percent == 0) return;

                Size size = library.GetSize(79);

                Color color = Color.OrangeRed;

                library.Draw(80, DrawX, DrawY - 55, Color.White, false, 1F, ImageType.Image);
                library.Draw(79, DrawX + 1, DrawY - 55 + 1, color, new Rectangle(0, 0, (int)(size.Width * percent), size.Height), 1F, ImageType.Image);
            }

            if (data.MaxMana > 0)
            {
                MirLibrary library;

                if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Interface, out library)) return;


                float percent = Math.Min(1, Math.Max(0, data.Mana / (float)data.MaxMana));

                if (percent == 0) return;

                Size size = library.GetSize(79);

                Color color = Color.DodgerBlue;


                library.Draw(80, DrawX, DrawY - 51, Color.White, false, 1F, ImageType.Image);
                library.Draw(79, DrawX + 1, DrawY - 51 + 1, color, new Rectangle(0, 0, (int)(size.Width * percent), size.Height), 1F, ImageType.Image);
            }
        }
        private void DrawWeaponEffect()
        {
            if (GameScene.Game?.CharacterBox?.Grid[(int)EquipmentSlot.Weapon]?.Item?.Info?.Rarity == Rarity.Elite 
                && CEnvir.LibraryList.TryGetValue(LibraryFile.EquipEffect_Full, out var effectLibrary))
            {
                switch (WeaponShape)
                {
                    case 67:  //焚天
                        effectLibrary.DrawBlend((Gender == MirGender.Male ? 20000 : 25000) + DrawFrame, DrawX, DrawY, Color.White, true, 0.8f, ImageType.Image);
                        break;
                    case 44: //影魅之刃
                        effectLibrary.DrawBlend((Gender == MirGender.Male ? 40000 : 45000) + DrawFrame, DrawX, DrawY, Color.White, true, 0.8f, ImageType.Image);
                        break;
                }
            }
        }
        private void DrawWings()
        {
            if (!Config.DrawEffects) return;

            switch (CurrentAction)
            {
                case MirAction.Die:
                case MirAction.Dead:
                    break;
                default:
                    MirLibrary library;

                    if (!CEnvir.LibraryList.TryGetValue(LibraryFile.EquipEffect_Part, out library)) return;

                    // 3.0 四套新翅膀：数据库里它们与官方翅膀共用同一个 Image 号
                    // （双龙之翼 1791 / 魔之翼 1813 都是 2039；仙之翼 1814 是 2034，与天使之翼-暗共用），
                    // 所以绝不能用 switch (ArmourImage) 挂着改，必须按物品 Index 拦截分派，
                    // 否则会把官方「天使之翼-暗」「天使之翼-圣」一起改掉。
                    // 素材为每套 8 个朝向各一张真图（4093 起，每向 13 帧共用同一张，靠 sy 做呼吸），
                    // 不再用水平压缩模拟侧转。
                    int equipWingIndex = -1;
                    if (GameScene.Game != null && GameScene.Game.User == this)
                    {
                        var wingItem = GameScene.Game.Equipment[(int)EquipmentSlot.Wing];
                        if (wingItem != null && wingItem.Info != null) equipWingIndex = wingItem.Info.Index;
                    }
                    if (equipWingIndex > 0)
                    {
                        MirLibrary wingStore;
                        if (CEnvir.LibraryList.TryGetValue(LibraryFile.StoreItems, out wingStore))
                        {
                            int wa = (GameScene.Game.MapControl.Animation / 2) % 13;
                            int wdir = (int)Direction;
                            int wbase = -1;
                            if (equipWingIndex == 1813) wbase = 4093;       // 魔之翼
                            else if (equipWingIndex == 1791) wbase = 4197;  // 双龙之翼
                            else if (equipWingIndex == 1814) wbase = 4301;  // 仙之翼
                            else if (equipWingIndex == 1789) wbase = 4405;  // 冰龙之翼

                            if (wbase >= 0)
                            {
                                float pulse = 0.88F * (1F + 0.025F * (float)Math.Sin(Environment.TickCount * 0.0026));
                                int widx = wbase + wdir * 13 + wa;
                                // 素材是 DXT1 低频光化图（透明像素 RGB=0），走官方那条加法混合路径
                                // 才有"光在叠加"的观感；透明区加 0 不会烧白块。
                                wingStore.DrawBlend(widx, DrawX, DrawY, Color.White, true, 0.9f, ImageType.Image, 0, 0.88F, pulse);
                                return;
                            }
                        }
                    }

                    switch (ArmourImage)
                    {
                        //All
                        case 962:
                        case 972:
                            library.DrawBlend(820 + (GameScene.Game.MapControl.Animation / 2) % 13, DrawX, DrawY, Color.White, true, 0.7f, ImageType.Image);
                            //820 ~ 832
                            break;

                        //War
                        case 963:
                        case 973:
                            library.DrawBlend(400 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 400 - 414 // 420 ....
                            break;

                        //Wiz
                        case 964:
                        case 974:
                            library.DrawBlend(200 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 200 - 214 // 220 ....
                            break;

                        //Tao
                        case 965:
                        case 975:
                            library.DrawBlend(0 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 000 - 014 // 020 ....
                            break;

                        //Ass
                        case 2007:
                        case 2017:
                            library.DrawBlend(600 + (GameScene.Game.MapControl.Animation / 2) % 13 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 600 - 614 // 620 ....
                            break;

                        // 3.0 翅膀装备：复用现成的光翼特效段（半透明发光）
                        case 2033: // 冰龙之翼（本机玩家已按 Index 走 4405 分段；此处仅兜底其他玩家）
                        {
                            MirLibrary storeLib;
                            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.StoreItems, out storeLib)) break;
                            storeLib.DrawBlend(2040 + (GameScene.Game.MapControl.Animation / 2) % 13, DrawX, DrawY, Color.White, true, 0.9f, ImageType.Image);
                            break;
                        }

                        case 2034: // 天使之翼-暗（官方，归位，勿改）
                            library.DrawBlend(0 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 000 - 014 // 020 ....
                            break;

                        case 2035: // 天使之翼-火 -> 橙红光翼
                            library.DrawBlend(200 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 0.85f, ImageType.Image);
                            break;

                        case 2036: // 天使之翼-雷 -> 绿光翼
                            library.DrawBlend(400 + (GameScene.Game.MapControl.Animation / 2) % 15 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 0.85f, ImageType.Image);
                            break;

                        case 2037: // 天使之翼-圣（官方，归位，勿改）
                            library.DrawBlend(600 + (GameScene.Game.MapControl.Animation / 2) % 13 + (int)Direction * 20, DrawX, DrawY, Color.White, true, 1f, ImageType.Image);
                            // 600 - 614 // 620 ....
                            break;

                        case 2038: // 大天使之翼 -> 红黄光翼
                            library.DrawBlend(820 + (GameScene.Game.MapControl.Animation / 2) % 13, DrawX, DrawY, Color.White, true, 0.85f, ImageType.Image);
                            break;

                        case 2039: // 双龙之翼 -> 物品库实绘双龙（2123~2135，无方向）
                        {
                            MirLibrary storeLib2;
                            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.StoreItems, out storeLib2)) break;
                            storeLib2.DrawBlend(2123 + (GameScene.Game.MapControl.Animation / 2) % 13, DrawX, DrawY, Color.White, true, 0.9f, ImageType.Image);
                            break;
                        }

                    }


                    break;

            }
        }
        
        public override bool MouseOver(Point p)
        {
            if (BodyLibrary != null && BodyLibrary.VisiblePixel(ArmourFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;

            if (HairType >= 0 && HairLibrary != null && HairLibrary.VisiblePixel(HairFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;

            if (HelmetShape >= 0 && HelmetLibrary != null && HelmetLibrary.VisiblePixel(HelmetFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;

            if (LibraryWeaponShape >= 0 && WeaponLibrary1 != null && WeaponLibrary1.VisiblePixel(WeaponFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;

            if (LibraryWeaponShape >= 0 && WeaponLibrary2 != null && WeaponLibrary2.VisiblePixel(WeaponFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;

            if (ShieldShape >= 0 && ShieldLibrary != null && ShieldLibrary.VisiblePixel(ShieldFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true))
                return true;



            switch (CurrentAnimation)
            {
                case MirAnimation.HorseStanding:
                case MirAnimation.HorseWalking:
                case MirAnimation.HorseRunning:
                case MirAnimation.HorseStruck:
                    if ((Horse == HorseType.JinLion ? HorseJinLionLibrary : HorseLibrary)?.VisiblePixel(HorseFrame, new Point(p.X - DrawX, p.Y - DrawY), false, true) == true)
                        return true;
                    break;
            }

            return false;
        }
        
        public override void PlayStruckSound()
        {
            DXSoundManager.Play(Gender == MirGender.Male ? SoundIndex.MaleStruck : SoundIndex.FemaleStruck);
            DXSoundManager.Play(SoundIndex.GenericStruckPlayer);
        }
        public override void PlayDieSound()
        {
            DXSoundManager.Play(Gender == MirGender.Male ? SoundIndex.MaleDie : SoundIndex.FemaleDie);
        }
        public override void PlayAttackSound()
        {
            if (Class != MirClass.Assassin)
                PlayCommonSounds();
            else
                PlayAssassinSounds();
        }

        private void PlayAssassinSounds()
        {

            if (LibraryWeaponShape >= 1200)
                DXSoundManager.Play(SoundIndex.ClawAttack);
            else if (LibraryWeaponShape >= 1100)
                DXSoundManager.Play(SoundIndex.GlaiveAttack);
            else
                PlayCommonSounds(); //?
        }
        private void PlayCommonSounds()
        {
            switch (LibraryWeaponShape)
            {
                case 100:
                    DXSoundManager.Play(SoundIndex.WandSwing);
                    break;
                case 9:
                case 101:
                    DXSoundManager.Play(SoundIndex.WoodSwing);
                    break;
                case 102:
                    DXSoundManager.Play(SoundIndex.AxeSwing);
                    break;
                case 103:
                    DXSoundManager.Play(SoundIndex.DaggerSwing);
                    break;
                case 104:
                    DXSoundManager.Play(SoundIndex.ShortSwordSwing);
                    break;
                case 26:
                case 105:
                    DXSoundManager.Play(SoundIndex.IronSwordSwing);
                    break;
                default:
                    DXSoundManager.Play(SoundIndex.FistSwing);
                    break;
            }
        }

        #region C289 师徒系统：名字装饰

        /// <summary>是否为师傅（名下有徒弟）。标记只画在人物面板里，头顶不再绘制。</summary>
        public bool IsMaster;

        private string _MasterName = string.Empty;

        /// <summary>师傅名字（徒弟专用）。只在人物面板里显示。</summary>
        public string MasterName
        {
            get => _MasterName;
            set => _MasterName = value ?? string.Empty;
        }

        // C295：头顶的「尊」和（师傅名）全部去掉，师徒标记只在人物面板显示

        #endregion C289 师徒系统：名字装饰
    }
}
