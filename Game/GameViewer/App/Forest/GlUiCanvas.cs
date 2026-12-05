//***************************************************************************
// GlUiCanvas.cs : Core/Ui 의 IUiCanvas 를 OpenGL 로 그리는 캔버스(ZoneGl 의 GL 컨텍스트 안에서만 쓴다).
//   도형(둥근 사각형 채움/그라데이션/테두리/선/마름모/부드러운 그림자)은 셰이더의 거리 함수(SDF)로 그려 어떤 크기에서도 모서리가 깨끗하다.
//   글자와 아이콘은 GdiUiCanvas 로 투명 비트맵에 한 번 그려 텍스처로 올리고 재사용한다(같은 모양이 GDI 경로와 똑같이 나온다).
//   창 열기 확대(PushScale)는 셰이더 변환으로, 클리핑(PushClip)은 scissor 로 처리한다. 합성은 곱해진 알파(ONE, ONE_MINUS_SRC_ALPHA).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text;
using GameViewer.App.Render;
using GameViewer.Core.Ui;
using Core.Ui;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    internal sealed class GlUiCanvas : IUiCanvas, IDisposable
    {
        private const string Vs = @"#version 330 core
uniform vec2 uScreen;
uniform vec4 uBox;
uniform vec3 uXf;
out vec2 vP;
void main()
{
    vec2 c = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1));
    vec2 p = uBox.xy + c * uBox.zw;
    vP = p;
    p = p * uXf.x + uXf.yz;
    vec2 n = p / uScreen * 2.0 - 1.0;
    gl_Position = vec4(n.x, -n.y, 0.0, 1.0);
}";
        private const string VsBatch = @"#version 330 core
layout(location=0) in vec2 aPos;
layout(location=1) in vec4 aRect;
layout(location=2) in vec4 aAB;
layout(location=3) in vec4 aParams;
layout(location=4) in vec4 aC0;
layout(location=5) in vec4 aC1;
uniform vec2 uScreen;
uniform vec3 uXf;
out vec2 vP;
flat out vec4 uRect, uAB, vParams, uC0, uC1;
void main() {
    vP=aPos; uRect=aRect; uAB=aAB; vParams=aParams; uC0=aC0; uC1=aC1;
    vec2 p=aPos*uXf.x+uXf.yz;
    vec2 n=p/uScreen*2.0-1.0;
    gl_Position=vec4(n.x,-n.y,0,1);
}";
        private const string FsPrim = @"#version 330 core
flat in vec4 uRect, uAB, vParams, uC0, uC1;
uniform vec3 uXf;
in vec2 vP;
out vec4 oColor;
float sdRound(vec2 p, vec2 hs, float r)
{
    vec2 q = abs(p) - hs + r;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}
void main()
{
    int uMode=int(vParams.x);
    float uRad=vParams.y, uW=vParams.z;
    vec2 hs = uRect.zw * 0.5;
    vec2 ctr = uRect.xy + hs;
    float r = min(uRad, min(hs.x, hs.y));
    float aa = 0.5 / max(uXf.x, 0.25);
    float a = 0.0;
    vec4 col = uC0;
    if (uMode == 0)
    {
        float d = sdRound(vP - ctr, hs, r);
        a = clamp(0.5 - d / (aa * 2.0), 0.0, 1.0);
        col = mix(uC0, uC1, clamp((vP.y - uRect.y) / max(uRect.w, 1.0), 0.0, 1.0));
    }
    else if (uMode == 1)
    {
        float d = abs(sdRound(vP - ctr, hs, r) + uW * 0.5) - uW * 0.5;
        a = clamp(0.5 - d / (aa * 2.0), 0.0, 1.0);
    }
    else if (uMode == 2)
    {
        float d = sdRound(vP - ctr, hs, r);
        float t = 1.0 - smoothstep(-uW, uW, d);
        a = t * t;
    }
    else if (uMode == 3)
    {
        vec2 pa = vP - uAB.xy, ba = uAB.zw - uAB.xy;
        float h = clamp(dot(pa, ba) / max(dot(ba, ba), 0.0001), 0.0, 1.0);
        float d = length(pa - ba * h) - uW * 0.5;
        a = clamp(0.5 - d / (aa * 2.0), 0.0, 1.0);
    }
    else
    {
        vec2 q = abs(vP - uAB.xy);
        float d = (q.x + q.y - uW) * 0.70710678;
        a = clamp(0.5 - d / (aa * 2.0), 0.0, 1.0);
    }
    float al = col.a * a;
    oColor = vec4(col.rgb * al, al);
}";
        private const string FsTex = @"#version 330 core
uniform sampler2D uTex;
uniform vec4 uRect;
uniform float uAlpha;
in vec2 vP;
out vec4 oColor;
void main()
{
    vec2 uv = (vP - uRect.xy) / uRect.zw;
    oColor = texture(uTex, uv) * uAlpha;
}";

        private sealed class Tex { public uint Id; public int W, H; public long Used; }

        private readonly GdiUiCanvas _raster = new GdiUiCanvas();
        private readonly Dictionary<string, Tex> _cache = new Dictionary<string, Tex>();
        private readonly List<KeyValuePair<string, Tex>> _evict = new List<KeyValuePair<string, Tex>>();
        private const long CacheLimitBytes = 64L * 1024 * 1024;
        private const int CacheLimitCount = 900;
        public int MaxTextureSize { get; }
        public long RasterCacheEvictions { get; private set; }
        private bool _disposed;
        public long RasterCacheBytes { get; private set; }
        public int RasterCacheCount => _cache.Count;
        public int RasterCacheHits { get; private set; }
        public int RasterCacheMisses { get; private set; }
        private uint _pPrim, _pTex, _vao, _batchVao, _batchVbo;
        private const int VertexFloats = 22, MaxVertices = 6144;
        private readonly float[] _vertices = new float[VertexFloats * MaxVertices];
        private int _vertexCount;
        private GlSpriteBatch _sprites;
        public int LastSpriteDrawCalls { get; private set; }
        public int LastSpriteCount { get; private set; }
        public int LastDrawCalls { get; private set; }
        public int LastPrimitiveCount { get; private set; }
        public int LastBatchCount { get; private set; }
        private int _lScreenP, _lXfP;
        private int _lScreenT, _lBoxT, _lXfT, _lRectT, _lAlphaT, _lTexT;
        private int _screenW, _screenH;
        private long _frame;
        private uint _cur, _boundTexture;
        private bool _texScreenSet, _texTransformSet;
        private float _texScale, _texCx, _texCy;
        private float _xs = 1, _xtx, _xty;
        private readonly List<(float Scale, float X, float Y)> _scales = new List<(float, float, float)>();
        private readonly List<(int X, int Y, int W, int H)> _clips = new List<(int, int, int, int)>();

        public GlUiCanvas()
        {
            Gl.GetIntegerv(0x0D33u, out int maxTextureSize); // GL_MAX_TEXTURE_SIZE
            if (maxTextureSize <= 0)
                throw new InvalidOperationException("OpenGL texture limit unavailable; a current context is required.");
            MaxTextureSize = maxTextureSize;
            _pPrim = ZoneGl.LinkProgram(VsBatch, FsPrim, "ui prim");
            _pTex = ZoneGl.LinkProgram(Vs, FsTex, "ui tex");
            _lScreenP = Gl.GetUniformLocation(_pPrim, "uScreen"); _lXfP = Gl.GetUniformLocation(_pPrim, "uXf");
            _lScreenT = Gl.GetUniformLocation(_pTex, "uScreen"); _lBoxT = Gl.GetUniformLocation(_pTex, "uBox"); _lXfT = Gl.GetUniformLocation(_pTex, "uXf");
            _lRectT = Gl.GetUniformLocation(_pTex, "uRect"); _lAlphaT = Gl.GetUniformLocation(_pTex, "uAlpha"); _lTexT = Gl.GetUniformLocation(_pTex, "uTex");
            _vao = Gl.GenVao();
            _batchVao = Gl.GenVao(); _batchVbo = Gl.GenBuffer();
            Gl.BindVertexArray(_batchVao);
            Gl.BindBuffer(Gl.ARRAY_BUFFER, _batchVbo);
            for (uint i = 0; i < 6; ++i)
            {
                Gl.EnableVertexAttribArray(i);
                Gl.VertexAttribPointer(i, i == 0 ? 2 : 4, Gl.FLOAT, 0, VertexFloats * 4,
                    (IntPtr)(i == 0 ? 0 : (2 + ((int)i - 1) * 4) * 4));
            }
            Gl.BindVertexArray(0);
            try { _sprites = new GlSpriteBatch(); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Sprite batch fallback: " + ex.Message); }
        }

        // ------------------------------------------------------------ 프레임

        /// <summary>GL 컨텍스트가 현재일 때 한 프레임의 UI 그리기를 시작한다(뷰포트는 이미 창 크기).</summary>
        public void Begin(int w, int h)
        {
            _screenW = w; _screenH = h; ++_frame; _cur = 0;
            _sprites?.Begin(w, h); LastSpriteDrawCalls = LastSpriteCount = 0;
            _vertexCount = 0; LastDrawCalls = LastPrimitiveCount = LastBatchCount = 0;
            _boundTexture = 0;
            _texScreenSet = _texTransformSet = false;
            Gl.ActiveTexture(Gl.TEXTURE0);
            _scales.Clear(); _clips.Clear(); _xs = 1; _xtx = _xty = 0;
            Gl.Disable(Gl.DEPTH_TEST); Gl.Disable(Gl.CULL_FACE); Gl.Disable(Gl.SCISSOR_TEST);
            Gl.Enable(Gl.BLEND); Gl.BlendFunc(Gl.ONE, Gl.ONE_MINUS_SRC_ALPHA);
            Gl.BindVertexArray(_vao);
            RasterCacheHits = RasterCacheMisses = 0;
        }

        public void End()
        {
            Flush();
            _sprites?.End();
            if (_cache.Count > CacheLimitCount || RasterCacheBytes > CacheLimitBytes) Purge();
            Gl.Disable(Gl.SCISSOR_TEST); Gl.Disable(Gl.BLEND);
            _scales.Clear(); _clips.Clear();
        }

        private void Purge()
        {
            // All queued draws have completed submission before eviction.
            _evict.Clear();
            foreach (var kv in _cache) _evict.Add(kv);
            _evict.Sort((a, b) => a.Value.Used.CompareTo(b.Value.Used));
            foreach (var kv in _evict)
            {
                if (_cache.Count <= CacheLimitCount && RasterCacheBytes <= CacheLimitBytes) break;
                Gl.DeleteTex(kv.Value.Id);
                RasterCacheBytes -= (long)kv.Value.W * kv.Value.H * 4;
                _cache.Remove(kv.Key);
                ++RasterCacheEvictions;
            }
            _evict.Clear();
            _boundTexture = 0;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _sprites?.Dispose(); _sprites = null;
            foreach (Tex t in _cache.Values) Gl.DeleteTex(t.Id);
            _cache.Clear(); _evict.Clear(); RasterCacheBytes = 0;
            if (_pPrim != 0) { Gl.DeleteProgram(_pPrim); _pPrim = 0; }
            if (_pTex != 0) { Gl.DeleteProgram(_pTex); _pTex = 0; }
            Gl.DeleteBuf(_batchVbo); _batchVbo = 0;
            Gl.DeleteVao(_batchVao); _batchVao = 0;
            Gl.DeleteVao(_vao); _vao = 0;
            _raster.Dispose();
        }

        // ------------------------------------------------------------ 기본 그리기

        private static void Col(int argb, out float r, out float g, out float b, out float a)
        {
            a = ((argb >> 24) & 255) / 255f; r = ((argb >> 16) & 255) / 255f; g = ((argb >> 8) & 255) / 255f; b = (argb & 255) / 255f;
        }

        private void UsePrim() { if (_cur != _pPrim) { Gl.UseProgram(_pPrim); _cur = _pPrim; } }
        private void UseTex() { if (_cur != _pTex) { Gl.UseProgram(_pTex); _cur = _pTex; } }

        private void Prim(int mode, UiRect r, float rad, float w, int c0, int c1, float ax, float ay, float bx, float by, float pad)
        {
            FlushSprites();
            if (_vertexCount + 6 > MaxVertices) Flush();
            Col(c0, out float r0, out float g0, out float b0, out float a0);
            Col(c1, out float r1, out float g1, out float b1, out float a1);
            for (int k = 0; k < 6; ++k)
            {
                int corner = k == 0 ? 0 : k == 1 ? 1 : k == 2 || k == 3 ? 2 : k == 4 ? 1 : 3;
                int i = _vertexCount++ * VertexFloats;
                _vertices[i++] = r.X - pad + (corner & 1) * (r.W + 2 * pad);
                _vertices[i++] = r.Y - pad + (corner >> 1) * (r.H + 2 * pad);
                _vertices[i++] = r.X; _vertices[i++] = r.Y; _vertices[i++] = r.W; _vertices[i++] = r.H;
                _vertices[i++] = ax; _vertices[i++] = ay; _vertices[i++] = bx; _vertices[i++] = by;
                _vertices[i++] = mode; _vertices[i++] = rad; _vertices[i++] = w; _vertices[i++] = 0;
                _vertices[i++] = r0; _vertices[i++] = g0; _vertices[i++] = b0; _vertices[i++] = a0;
                _vertices[i++] = r1; _vertices[i++] = g1; _vertices[i++] = b1; _vertices[i++] = a1;
            }
            ++LastPrimitiveCount;
        }

        private void FlushSprites()
        {
            if (_sprites == null) return;
            int before = LastSpriteDrawCalls;
            _sprites.Flush();
            LastSpriteDrawCalls = _sprites.DrawCalls; LastSpriteCount = _sprites.SpriteCount;
            if (LastSpriteDrawCalls != before) { LastDrawCalls += LastSpriteDrawCalls - before; _cur = 0; _boundTexture = 0; Gl.BindVertexArray(_vao); }
        }

        private void Flush()
        {
            FlushSprites();
            if (_vertexCount == 0) return;
            UsePrim();
            Gl.Uniform2f(_lScreenP, _screenW, _screenH);
            Gl.Uniform3f(_lXfP, _xs, _xtx, _xty);
            Gl.BindVertexArray(_batchVao);
            Gl.BindBuffer(Gl.ARRAY_BUFFER, _batchVbo);
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(_vertices, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { Gl.BufferData(Gl.ARRAY_BUFFER, (IntPtr)(_vertexCount * VertexFloats * 4), pin.AddrOfPinnedObject(), 0x88E0u); }
            finally { pin.Free(); }
            Gl.DrawArrays(Gl.TRIANGLES, 0, _vertexCount);
            Gl.BindVertexArray(_vao);
            _vertexCount = 0;
            ++LastDrawCalls; ++LastBatchCount;
        }

        public void Fill(UiRect r, int argb, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0 || ((argb >> 24) & 255) == 0) return;
            Prim(0, r, radius, 0, argb, argb, 0, 0, 0, 0, 2);
        }

        public void Gradient(UiRect r, int topArgb, int bottomArgb, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0) return;
            Prim(0, r, radius, 0, topArgb, bottomArgb, 0, 0, 0, 0, 2);
        }

        public void Stroke(UiRect r, int argb, float width = 1, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0 || ((argb >> 24) & 255) == 0) return;
            Prim(1, r, radius, width, argb, argb, 0, 0, 0, 0, 2);
        }

        public void Line(float x1, float y1, float x2, float y2, int argb, float width = 1)
        {
            if (((argb >> 24) & 255) == 0) return;
            float pad = width * 0.5f + 2;
            UiRect box = new UiRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
            Prim(3, box, 0, width, argb, argb, x1, y1, x2, y2, pad);
        }

        private void Shadow(UiRect r, float rad, float blur, int argb)
        {
            Prim(2, r, rad, blur, argb, argb, 0, 0, 0, 0, blur + 2);
        }

        private void Diamond(float cx, float cy, float size, int argb)
        {
            Prim(4, new UiRect(cx - size, cy - size, size * 2, size * 2), 0, size, argb, argb, cx, cy, 0, 0, 2);
        }

        public void Panel(UiRect r, int accentArgb)
        {
            int ac = accentArgb | unchecked((int)0xFF000000);
            int light = Mixc(ac, 255, 0.35f), dark = Mixc(ac, 0, 0.45f);
            Shadow(r.Offset(0, 7), 10, 16, unchecked((int)0x90000000));                                         // 부드러운 바깥 그림자
            Gradient(r, unchecked((int)0xF8222836), unchecked((int)0xFA0E1119), 8);                                // 바탕
            Gradient(new UiRect(r.X + 3, r.Y + 3, r.W - 6, Math.Min(90, r.H * 0.35f)), (0x3C << 24) | (ac & 0xFFFFFF), (ac & 0xFFFFFF), 6);       // 위쪽 강조색 빛
            Stroke(r, unchecked((int)0xFF06080C), 3f, 8);                                                       // 바깥 검은 줄
            Stroke(r, unchecked((int)0xEB000000) | (dark & 0xFFFFFF), 2f, 8);                                  // 금속 테두리(어둡게)
            Stroke(r.Inflate(-2.5f), (0xE0 << 24) | (light & 0xFFFFFF), 1.2f, 6);                              // 금속 하이라이트
            Stroke(r.Inflate(-5), unchecked((int)0x30FFFFFF), 1f, 4);                                          // 안쪽 얇은 줄
            float d = 4.5f;
            float[] xs = { r.X + 6, r.Right - 6, r.X + 6, r.Right - 6 }, ys = { r.Y + 6, r.Y + 6, r.Bottom - 6, r.Bottom - 6 };
            for (int i = 0; i < 4; ++i) { Diamond(xs[i], ys[i], d + 1.2f, unchecked((int)0xE0140E06)); Diamond(xs[i], ys[i], d, unchecked((int)0xFF000000) | (light & 0xFFFFFF)); }
        }

        private static int Mixc(int argb, int to, float t)
        {
            int a = (argb >> 24) & 255, r = (argb >> 16) & 255, g = (argb >> 8) & 255, b = argb & 255;
            r += (int)((to - r) * t); g += (int)((to - g) * t); b += (int)((to - b) * t);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        // ------------------------------------------------------------ 글자 / 아이콘 (GDI 로 한 번 그려 텍스처 재사용)

        public void Measure(string s, UiTextStyle st, float maxWidth, out float width, out float height)
        {
            if (st.Wrap)
            {
                List<string> lines = UiTextMetrics.Wrap(s, st.Size, maxWidth);
                width = 0; foreach (string l in lines) width = Math.Max(width, UiTextMetrics.Width(l, st.Size));
                height = lines.Count * UiTextMetrics.LineHeight(st.Size);
            }
            else { width = UiTextMetrics.Width(s, st.Size); height = UiTextMetrics.LineHeight(st.Size); }
        }

        private uint Upload(Bitmap b)
        {
            if (b.Width > MaxTextureSize || b.Height > MaxTextureSize)
                throw new ArgumentOutOfRangeException(nameof(b), "Bitmap exceeds GL_MAX_TEXTURE_SIZE.");
            uint t = Gl.GenTexture();
            if (t == 0) throw new InvalidOperationException("OpenGL texture allocation failed.");
            try
            {
            Gl.BindTexture(Gl.TEXTURE_2D, t); _boundTexture = t;
            BitmapData bd = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                Gl.PixelStorei(Gl.UNPACK_ALIGNMENT, 4);
                Gl.TexImage2D(Gl.TEXTURE_2D, 0, (int)Gl.RGBA8, b.Width, b.Height, 0, Gl.BGRA, Gl.UNSIGNED_BYTE, bd.Scan0);
            }
            finally { b.UnlockBits(bd); }
            Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MIN_FILTER, Gl.LINEAR); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MAG_FILTER, Gl.LINEAR);
            Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_S, Gl.CLAMP_TO_EDGE); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_T, Gl.CLAMP_TO_EDGE);
            return t;
            }
            catch { Gl.DeleteTex(t); _boundTexture = 0; throw; }
        }

        private Tex Raster(string key, int w, int h, Action<GdiUiCanvas> draw)
        {
            Tex t;
            if (_cache.TryGetValue(key, out t)) { t.Used = _frame; ++RasterCacheHits; return t; }
            ++RasterCacheMisses;
            int limit = Math.Min(2048, MaxTextureSize);
            w = Math.Max(1, Math.Min(limit, w)); h = Math.Max(1, Math.Min(limit, h));
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (GdiGfx g = GdiGfx.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    _raster.Begin(g);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;          // 투명 바탕에서는 ClearType 이 가장자리가 지저분해진다
                    try { draw(_raster); } finally { _raster.End(); }
                }
                t = new Tex { Id = Upload(bmp), W = w, H = h, Used = _frame };
            }
            try { _cache.Add(key, t); }
            catch { Gl.DeleteTex(t.Id); _boundTexture = 0; throw; }
            RasterCacheBytes += (long)t.W * t.H * 4;
            return t;
        }

        private void DrawTex(Tex t, float x, float y, float alpha)
        {
            if (_sprites != null)
            {
                if (_vertexCount != 0) Flush();
                _sprites.Add(t.Id, new RectangleF(x * _xs + _xtx, y * _xs + _xty, t.W * _xs, t.H * _xs), new RectangleF(0, 0, 1, 1), alpha);
                return;
            }
            Flush();
            UseTex();
            if (!_texScreenSet) { Gl.Uniform2f(_lScreenT, _screenW, _screenH); Gl.Uniform1i(_lTexT, 0); _texScreenSet = true; }
            if (!_texTransformSet || _texScale != _xs || _texCx != _xtx || _texCy != _xty)
            {
                Gl.Uniform3f(_lXfT, _xs, _xtx, _xty);
                _texScale = _xs; _texCx = _xtx; _texCy = _xty; _texTransformSet = true;
            }
            Gl.Uniform4f(_lBoxT, x, y, t.W, t.H); Gl.Uniform4f(_lRectT, x, y, t.W, t.H); Gl.Uniform1f(_lAlphaT, alpha);
            if (_boundTexture != t.Id) { Gl.BindTexture(Gl.TEXTURE_2D, t.Id); _boundTexture = t.Id; }
            Gl.DrawArrays(Gl.TRIANGLE_STRIP, 0, 4);
            ++LastDrawCalls;
        }

        public void Text(string s, UiRect r, UiTextStyle st)
        {
            if (string.IsNullOrEmpty(s) || r.W <= 0 || r.H <= 0) return;
            int w = (int)Math.Ceiling(r.W) + 3, h = (int)Math.Ceiling(r.H) + 3;
            StringBuilder k = new StringBuilder(s.Length + 40);
            k.Append('T').Append(st.Size.ToString("0.#")).Append(st.Bold ? 'b' : 'n').Append(st.Wrap ? 'w' : 'o').Append((int)st.Align).Append('|').Append(st.Argb).Append('|').Append(w).Append('x').Append(h).Append('|').Append(s);
            UiRect local = new UiRect(1, 1, r.W, r.H);
            Tex t = Raster(k.ToString(), w, h, delegate (GdiUiCanvas c) { c.Text(s, local, st); });
            DrawTex(t, (float)Math.Round(r.X) - 1, (float)Math.Round(r.Y) - 1, 1f);
        }

        public void Icon(UiIconKind kind, uint id, UiRect r, int grade)
        {
            if (r.W < 2 || r.H < 2) return;
            int w = (int)Math.Ceiling(r.W), h = (int)Math.Ceiling(r.H);
            string key = "I" + (int)kind + "|" + id + "|" + grade + "|" + w + "x" + h;
            Tex t = Raster(key, w + 2, h + 2, delegate (GdiUiCanvas c) { c.Icon(kind, id, new UiRect(1, 1, w, h), grade); });
            DrawTex(t, (float)Math.Round(r.X) - 1, (float)Math.Round(r.Y) - 1, 1f);
        }

        // ------------------------------------------------------------ 클리핑 / 확대

        private void ApplyClip()
        {
            Flush();
            if (_clips.Count == 0) { Gl.Disable(Gl.SCISSOR_TEST); return; }
            var c = _clips[_clips.Count - 1];
            Gl.Enable(Gl.SCISSOR_TEST);
            Gl.Scissor(c.X, _screenH - (c.Y + c.H), c.W, c.H);
        }

        public void PushClip(UiRect r)
        {
            float x0 = r.X, y0 = r.Y, x1 = r.Right, y1 = r.Bottom;
            x0 = x0 * _xs + _xtx; x1 = x1 * _xs + _xtx;
            y0 = y0 * _xs + _xty; y1 = y1 * _xs + _xty;
            int ix0 = (int)Math.Floor(Math.Clamp(x0, 0, _screenW));
            int iy0 = (int)Math.Floor(Math.Clamp(y0, 0, _screenH));
            int ix1 = (int)Math.Ceiling(Math.Clamp(x1, 0, _screenW));
            int iy1 = (int)Math.Ceiling(Math.Clamp(y1, 0, _screenH));
            if (_clips.Count > 0)
            {
                var p = _clips[_clips.Count - 1];
                ix0 = Math.Max(ix0, p.X); iy0 = Math.Max(iy0, p.Y);
                ix1 = Math.Min(ix1, p.X + p.W); iy1 = Math.Min(iy1, p.Y + p.H);
            }
            _clips.Add((ix0, iy0, Math.Max(0, ix1 - ix0), Math.Max(0, iy1 - iy0)));
            ApplyClip();
        }

        public void PopClip() { if (_clips.Count == 0) return; _clips.RemoveAt(_clips.Count - 1); ApplyClip(); }

        public void PushScale(float scale, float cx, float cy)
        {
            Flush();
            _scales.Add((_xs, _xtx, _xty));
            // Parent transform composed with local scale around its logical pivot.
            _xtx += _xs * (1f - scale) * cx;
            _xty += _xs * (1f - scale) * cy;
            _xs *= scale;
        }

        public void PopScale()
        {
            if (_scales.Count == 0) return;
            Flush();
            var p = _scales[_scales.Count - 1]; _scales.RemoveAt(_scales.Count - 1);
            _xs = p.Scale; _xtx = p.X; _xty = p.Y;
        }
    }
}
