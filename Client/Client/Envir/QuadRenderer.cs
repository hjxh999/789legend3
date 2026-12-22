using System;
using System.Runtime.InteropServices;
using SlimDX;
using SlimDX.Direct3D9;

namespace Client.Envir
{
    // 3.0.0.156-C80：绕开 ID3DXSprite 的自绘四边形渲染器。
    //
    // 背景：ID3DXSprite 绘制非缩放精灵时会把顶点吸附到整数像素（实测模板对齐残差恒为 0），
    // 所以地图大件图块（树、建筑等）只能整像素平移，速度约 0.89px/帧时会周期性"某帧不动"，
    // 视觉上就是树/树影高频闪。Sprite.Transform 能突破吸附，但会让 D3DXSprite 退回 CPU 变换的
    // 通用路径，并且每行都要 Flush + 切采样器，实测带来走动卡顿。
    //
    // 这里改用 PositionTransformed 顶点 + 动态顶点缓冲直接提交：顶点是屏幕坐标，保留小数，
    // 采样走 Linear，得到真正的亚像素平移，且没有 Transform 的额外开销。
    public static class QuadRenderer
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct QuadVertex
        {
            public float X;
            public float Y;
            public float Z;
            public float Rhw;
            public int Colour;
            public float U;
            public float V;
        }

        // XYZRHW | DIFFUSE | TEX1
        private const int Fvf = 0x144;

        private const int VertexSize = 28;
        private const int MaxVertices = 6 * 8192;

        private static readonly QuadVertex[] Vertices = new QuadVertex[MaxVertices];
        private static VertexBuffer _buffer;

        private static int _count;
        private static Texture _texture;
        // 0 = 未知，1 = Point，2 = Linear。
        // 不能只用一个 bool：Sprite.Begin / SetBlend 等操作会在帧间把采样器打回 Point，
        // 若沿用 bool 缓存，第一帧之后就不会再真正设置，导致实际一直跑 Point。
        private static int _samplerState;

        // 诊断：本帧提交了多少次 DrawPrimitives / 多少个四边形
        public static int DrawCalls;
        public static int QuadCount;

        public static void Begin()
        {
            _count = 0;
            _texture = null;
            _samplerState = 0;
            DrawCalls = 0;
            QuadCount = 0;
        }

        public static void SetSampler(bool linear)
        {
            int state = linear ? 2 : 1;
            if (_samplerState == state) return;
            _samplerState = state;

            TextureFilter filter = linear ? TextureFilter.Linear : TextureFilter.Point;

            DXManager.Device.SetSamplerState(0, SamplerState.MinFilter, filter);
            DXManager.Device.SetSamplerState(0, SamplerState.MagFilter, filter);
        }

        // x / y 为左上角屏幕坐标，允许小数；texWidth / texHeight 为该图在纹理中的实际尺寸（含 4 字节对齐补边）
        public static void Draw(Texture texture, float x, float y, float width, float height, float texWidth, float texHeight, int argb)
        {
            if (texture == null || width <= 0F || height <= 0F || texWidth <= 0F || texHeight <= 0F) return;

            if (!ReferenceEquals(_texture, texture) || _count + 6 > MaxVertices)
                Flush();

            _texture = texture;

            float u1 = width / texWidth;
            float v1 = height / texHeight;

            float x1 = x + width;
            float y1 = y + height;

            QuadVertex v = new QuadVertex
            {
                Z = 0F,
                Rhw = 1F,
                Colour = argb
            };

            v.X = x; v.Y = y; v.U = 0F; v.V = 0F; Vertices[_count++] = v;
            v.X = x1; v.Y = y; v.U = u1; v.V = 0F; Vertices[_count++] = v;
            v.X = x1; v.Y = y1; v.U = u1; v.V = v1; Vertices[_count++] = v;

            v.X = x; v.Y = y; v.U = 0F; v.V = 0F; Vertices[_count++] = v;
            v.X = x1; v.Y = y1; v.U = u1; v.V = v1; Vertices[_count++] = v;
            v.X = x; v.Y = y1; v.U = 0F; v.V = v1; Vertices[_count++] = v;

            QuadCount++;
        }

        public static void Flush()
        {
            if (_count == 0)
            {
                _texture = null;
                return;
            }

            Device device = DXManager.Device;

            if (_buffer == null)
                _buffer = new VertexBuffer(device, MaxVertices*VertexSize, Usage.Dynamic | Usage.WriteOnly, (VertexFormat) Fvf, Pool.Default);

            DataStream stream = _buffer.Lock(0, 0, LockFlags.Discard);
            stream.Position = 0;
            stream.WriteRange(Vertices, 0, _count);
            _buffer.Unlock();

            device.SetStreamSource(0, _buffer, 0, VertexSize);
            device.VertexFormat = (VertexFormat) Fvf;
            device.SetTexture(0, _texture);
            device.DrawPrimitives(PrimitiveType.TriangleList, 0, _count/3);

            DrawCalls++;

            _count = 0;
            _texture = null;
        }
    }
}
