using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Client.Envir;
using Client.Scenes;
using Library;
using SlimDX;

namespace Client.Models
{
    public class MirEffect
    {
        public MapObject Target;
        public Point MapTarget;

        public MirLibrary Library;

        public DateTime StartTime;
        public int StartIndex;
        public int FrameCount;
        public TimeSpan[] Delays;

        public int FrameIndex;
        public Color DrawColour { get; set; } = Color.White;
        public bool Blend;
        public bool Reversed;
        public float Opacity = 1F;
        public float BlendRate = 0.9F;
        public bool UseOffSet = true;
        public bool Loop = false;
        public bool IsRemoved = false;
        public float Scale = 1F;

        public int DrawX
        {
            get { return _DrawX; }
            set
            {
                if (_DrawX == value) return;

                _DrawX = value;
                InvalidateMap();
            }
        }
        private int _DrawX;

        public int DrawY
        {
            get { return _DrawY; }
            set
            {
                if (_DrawY == value) return;

                _DrawY = value;
                InvalidateMap();
            }
        }
        private int _DrawY;

        public int DrawFrame
        {
            get { return _DrawFrmae; }
            set
            {
                if (_DrawFrmae == value) return;

                _DrawFrmae = value;
                InvalidateMap();
                FrameAction?.Invoke();
            }
        }
        private int _DrawFrmae;

        private bool _InitialDraw = true;

        private void InvalidateMap()
        {
            if (_InitialDraw || !Loop)
            {
                _InitialDraw = false;
                GameScene.Game.MapControl.TextureValid = false;
            }
        }

        public DrawType DrawType = DrawType.Object;



        public int Skip { get; set; }
        public MirDirection Direction { get; set; }
        
        public Color[] LightColours;
        public int StartLight, EndLight;

        public float FrameLight 
        {
            get
            {
                if (CEnvir.Now < StartTime) return 0;

                TimeSpan enlapsed = CEnvir.Now - StartTime;

                if (Loop)
                    enlapsed = TimeSpan.FromTicks(enlapsed.Ticks % TotalDuration.Ticks);

                return StartLight + (EndLight - StartLight)*enlapsed.Ticks/TotalDuration.Ticks;

            }
        }
        public Color FrameLightColour => LightColours[FrameIndex];
        public Point CurrentLocation => Target?.CurrentLocation ?? MapTarget;
        public Point MovingOffSet => Target?.MovingOffSet ?? Point.Empty;

        public Action CompleteAction;
        public Action FrameAction;

        public Point AdditionalOffSet { get; set; }

        public TimeSpan TotalDuration
        {
            get
            {
                TimeSpan temp = TimeSpan.Zero;

                foreach (TimeSpan delay in Delays)
                    temp += delay;

                return temp;
            }
        }
        
        public MirEffect(int startIndex, int frameCount, TimeSpan frameDelay, LibraryFile file, int startLight, int endLight, Color lightColour)
        {
            StartIndex = startIndex;
            FrameCount = frameCount;
            Skip = 10;

            StartTime = CEnvir.Now;
            StartLight = startLight;
            EndLight = endLight;

            Delays = new TimeSpan[FrameCount];
            LightColours = new Color[FrameCount];
            for (int i = 0; i < frameCount; i++)
            {
                Delays[i] = frameDelay;
                //Light[i] = startLight + (endLight - startLight)/frameCount*i;
                LightColours[i] = lightColour;
            }

            CEnvir.LibraryList.TryGetValue(file, out Library);

            GameScene.Game.MapControl.Effects.Add(this);
        }

        public virtual void Process()
        {
            if (CEnvir.Now < StartTime) return;
            
            if (Target != null)
            {
                DrawX = Target.DrawX + AdditionalOffSet.X;
                DrawY = Target.DrawY + AdditionalOffSet.Y;
            }
            else
            {
                DrawX = (MapTarget.X - MapObject.User.CurrentLocation.X + MapObject.OffSetX) * MapObject.CellWidth - MapObject.User.MovingOffSet.X + AdditionalOffSet.X;
                DrawY = (MapTarget.Y - MapObject.User.CurrentLocation.Y + MapObject.OffSetY) * MapObject.CellHeight - MapObject.User.MovingOffSet.Y + AdditionalOffSet.Y;
            }

            int frame = GetFrame();


            if (frame == FrameCount)
            {
                CompleteAction?.Invoke();
                Remove();
                return;
            }
            if (Reversed)
                frame = FrameCount - frame - 1;

            FrameIndex = frame;
            DrawFrame = FrameIndex + StartIndex+ (int)Direction * Skip;
        }
    
        protected virtual int GetFrame()
        {
            TimeSpan enlapsed = CEnvir.Now - StartTime;

            if (Loop)
                enlapsed = TimeSpan.FromTicks(enlapsed.Ticks%TotalDuration.Ticks);

            if (Reversed)
            {
                for (int i = 0; i < Delays.Length; i++)
                {
                    enlapsed -= Delays[Delays.Length - 1 - i];
                    if (enlapsed >= TimeSpan.Zero) continue;

                    return i;
                }
            }
            else
            {
                for (int i = 0; i < Delays.Length; i++)
                {
                    enlapsed -= Delays[i];
                    if (enlapsed >= TimeSpan.Zero) continue;

                    return i;
                }
            }

            return FrameCount;
        }


        public void Draw()
        {
            if (CEnvir.Now < StartTime || Library == null) return;
            if (Loop && Target != null && !Target.Visible) return;

            //if (Blend)
            //    Library.DrawBlend(DrawFrame, DrawX, DrawY, DrawColour, UseOffSet, BlendRate, ImageType.Image);
            //else
            //    Library.Draw(DrawFrame, DrawX, DrawY, DrawColour, UseOffSet, Opacity, ImageType.Image);


            if (Blend)
            { 
                if (DrawColour != Color.White)
                {                
                    Library.DrawBlend(DrawFrame, DrawX, DrawY, Color.White, UseOffSet, BlendRate * 1 / 10, ImageType.Image, 0, Scale, Scale);
                    Library.DrawBlend(DrawFrame, DrawX, DrawY, DrawColour, UseOffSet, BlendRate * 9 / 10, ImageType.Image, 0, Scale, Scale);
                }
                else
                    Library.DrawBlend(DrawFrame, DrawX, DrawY, DrawColour, UseOffSet, BlendRate, ImageType.Image, 0, Scale, Scale);
            }
            else
                Library.Draw(DrawFrame, DrawX, DrawY, DrawColour, UseOffSet, Opacity, ImageType.Image, Scale, Scale);


        }

        public void Remove()
        {
            IsRemoved = true;
            CompleteAction = null;
            FrameAction = null;
            GameScene.Game.MapControl.Effects.Remove(this);
            Target?.Effects.Remove(this);
        }
    }

    /// <summary>
    /// 可缩放的持续特效：按总时长从 StartScaleValue 线性增长到 EndScaleValue，
    /// 后段（FadeStart 之后）透明度同步淡出，用于「逐渐扩大然后消失」的旋风类表现。
    /// </summary>
    public class ScalingEffect : MirEffect
    {
        public float StartScaleValue = 1F;
        public float EndScaleValue = 1F;
        public float FadeStart = 0.55F;

        private readonly float _baseBlendRate;

        public ScalingEffect(int startIndex, int frameCount, TimeSpan frameDelay, LibraryFile file, int startLight, int endLight, Color lightColour, float startScale, float endScale)
            : base(startIndex, frameCount, frameDelay, file, startLight, endLight, lightColour)
        {
            StartScaleValue = startScale;
            EndScaleValue = endScale;
            Scale = startScale;
            _baseBlendRate = BlendRate;
        }

        public override void Process()
        {
            if (CEnvir.Now >= StartTime)
            {
                double total = TotalDuration.TotalMilliseconds;
                if (total < 1) total = 1;

                float t = (float)((CEnvir.Now - StartTime).TotalMilliseconds / total);
                if (t > 1F) t = 1F;
                if (t < 0F) t = 0F;

                Scale = StartScaleValue + (EndScaleValue - StartScaleValue) * t;

                float fade = t <= FadeStart ? 1F : 1F - (t - FadeStart) / (1F - FadeStart);
                if (fade < 0F) fade = 0F;

                BlendRate = _baseBlendRate * fade;
            }

            base.Process();
        }
    }

    public enum DrawType
    {
        Floor,
        Object,
        Final,
    }}
