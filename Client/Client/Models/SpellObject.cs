using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Client.Envir;
using Client.Scenes;
using Library;
using SlimDX;
using SlimDX.Direct3D9;
using Frame = Library.Frame;
using S = Library.Network.ServerPackets;

namespace Client.Models
{
    public sealed class SpellObject : MapObject
    {
        public override ObjectType Race => ObjectType.Spell;

        public override bool Blocking => false;

        public SpellEffect Effect;

        public MirLibrary BodyLibrary;
        public bool Blended;
        public float BlendRate = 1f;

        public int Power { get;set; }

        public SpellObject(S.ObjectSpell info)
        {
            ObjectID = info.ObjectID;
            Direction = info.Direction;

            CurrentLocation = info.Location;

            Effect = info.Effect;
            Power = info.Power;

            UpdateLibraries();

            // 临时诊断：业火领域到底有没有建出来、库有没有取到（写 %TEMP%\zircon_spell.log）
            try
            {
                if (Effect == SpellEffect.SwordOfVengeance || Effect == SpellEffect.DarkSoulPrison)
                    System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon_spell.log"),
                        string.Format("{0:HH:mm:ss.fff} 建法术对象 effect={1}({2}) 位置={3} 库空={4}\r\n",
                            DateTime.Now, Effect, (int)Effect, CurrentLocation, BodyLibrary == null));
            }
            catch { }

            SetFrame(new ObjectAction(MirAction.Standing, Direction, CurrentLocation));
            switch (Effect)
            {
                case SpellEffect.FireWall:
                case SpellEffect.MonsterFireWall:
                case SpellEffect.MonsterDeathCloud:
                    FrameStart -= TimeSpan.FromMilliseconds(CEnvir.Random.Next(300));
                    break;
                case SpellEffect.Tempest:
                    FrameStart -= TimeSpan.FromMilliseconds(CEnvir.Random.Next(1350));
                    break;

            }


            GameScene.Game.MapControl.AddObject(this);
        }

        public void UpdateLibraries()
        {
            Frames = new Dictionary<MirAnimation, Frame>();
            switch (Effect)
            {
                case SpellEffect.SafeZone:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.Magic, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(649, 1, 0, TimeSpan.FromDays(365));
                    Blended = true;
                    BlendRate =0.3f;
                    break;
                case SpellEffect.FireWall:
                case SpellEffect.MonsterFireWall:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.Magic, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(920, 3, 0, TimeSpan.FromMilliseconds(150));
                    Blended = true;
                    LightColour = Color.LightSalmon;
                    BlendRate = 0.55f;
                    Light = 15;
                    break;
                case SpellEffect.Tempest:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.MagicEx2, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(920, 10, 0, TimeSpan.FromMilliseconds(150));
                    Blended = true;
                    LightColour = Globals.WindColour;
                    BlendRate = 0.55f;
                    Light = 15;
                    break;
                case SpellEffect.TrapOctagon:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.Magic, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(640, 10, 0, TimeSpan.FromMilliseconds(100));
                    Blended = true;
                    BlendRate = 0.8f;
                    break;
                case SpellEffect.PoisonousCloud:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.MagicEx4, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(400, 15, 0, TimeSpan.FromMilliseconds(100));
                    DefaultColour = Color.SaddleBrown;
                    Blended = true;
                    Light = 0;
                    DXSoundManager.Play(SoundIndex.PoisonousCloudStart);
                    break;
                case SpellEffect.MonsterDeathCloud:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.MonMagicEx2, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(850, 10, 0, TimeSpan.FromMilliseconds(100));
                    Blended = true;
                    Light = 0;
                    BlendRate = 1F;
                    DXSoundManager.Play(SoundIndex.JinchonDevilAttack3);
                    break;
                case SpellEffect.QierBian:          // 齐天大圣「七十二变」(AI 164)：目标格现出大圣分身，紫色半透明
                    CEnvir.LibraryList.TryGetValue(LibraryFile.Mon_61, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(30000, 10, 0, TimeSpan.FromMilliseconds(150));
                    Blended = true;
                    BlendRate = 0.98f;
                    DefaultColour = Color.FromArgb(255, 150, 45, 255);
                    Light = 0;
                    DXSoundManager.Play(SoundIndex.QierBianStart);
                    break;
                case SpellEffect.DarkSoulPrison:    // 黑暗囚笼(342)：精修原版——MagicEx6 700 起 10 帧暗色囚笼领域（100ms/帧，覆盖 7×7）
                    CEnvir.LibraryList.TryGetValue(LibraryFile.MagicEx6, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(700, 10, 0, TimeSpan.FromMilliseconds(100));
                    Blended = true;
                    Light = 0;
                    break;
                case SpellEffect.SwordOfVengeance:  // 业火(442)：落点 3x3 地面火圈持续燃烧（Magic 918-919 地面火环两帧循环；900-909 那套"落火砸地"只留给施法瞬间）
                    CEnvir.LibraryList.TryGetValue(LibraryFile.Magic, out BodyLibrary);
                    Frames[MirAnimation.Standing] = new Frame(918, 2, 0, TimeSpan.FromMilliseconds(150));
                    Blended = true;
                    BlendRate = 0.85f;
                    LightColour = Color.Orange;
                    Light = 15;
                    break;
                case SpellEffect.Rubble:
                    CEnvir.LibraryList.TryGetValue(LibraryFile.ProgUse, out BodyLibrary);
                    int index ;

                    if (Power > 20)
                        index = 234;
                    else if (Power > 15)
                        index = 233;
                    else if (Power > 10)
                        index = 232;
                    else if (Power > 5)
                        index = 231;
                    else 
                        index = 230;

                    Frames[MirAnimation.Standing] = new Frame(index, 1, 0, TimeSpan.FromMilliseconds(100));

                    Light = 0;
                    break;
            }

        }

        public override void SetAnimation(ObjectAction action)
        {
            CurrentAnimation = MirAnimation.Standing;
            if (!Frames.TryGetValue(CurrentAnimation, out CurrentFrame))
                CurrentFrame = Frame.EmptyFrame;
        }

        /// <summary>七十二变：结算前把大圣分身从站立帧切成挥棒攻击帧（Combat1 30560，5 帧 ×150ms），从头播一遍。</summary>
        public void PlayQierBianAttack()
        {
            if (Effect != SpellEffect.QierBian || BodyLibrary == null) return;

            Frames[MirAnimation.Standing] = new Frame(30560, 5, 0, TimeSpan.FromMilliseconds(150));
            SetFrame(new ObjectAction(MirAction.Standing, Direction, CurrentLocation));

            try
            {
                System.IO.File.AppendAllText(@"D:\doubao\t\qierbian_atk.log",
                    DateTime.Now.ToString("HH:mm:ss.fff") + " attack loc=" + CurrentLocation + " id=" + ObjectID + "\r\n");
            }
            catch { }
        }
        public override void Draw()
        {
            if (BodyLibrary == null) return;

            if (Effect == SpellEffect.SwordOfVengeance)
            {
                // 业火(442)：九宫格铺满 3×3 地面火环，加色叠加成整片火海；帧相位按格错开，避免整片同步闪
                long tick = DateTime.Now.Ticks / (TimeSpan.TicksPerMillisecond * 150L);
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int idx = ((int)(tick + dx * 2 + dy + 4) & 1) == 0 ? 918 : 919;
                        BodyLibrary.DrawBlend(idx, DrawX + dx * CellWidth, DrawY + dy * CellHeight, DrawColour, true, BlendRate, ImageType.Image);
                    }
                }
                return;
            }

            if (Blended)
                BodyLibrary.DrawBlend(DrawFrame, DrawX, DrawY, Effect == SpellEffect.QierBian ? Color.FromArgb(255, 150, 45, 255) : DrawColour, true, BlendRate, ImageType.Image);
            else 
                BodyLibrary.Draw(DrawFrame, DrawX, DrawY, DrawColour, true, 1F, ImageType.Image);
        }

        public override bool MouseOver(Point p)
        {
            return false;
        }
    }
}
