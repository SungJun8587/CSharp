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
    p = uXf.yz + (p - uXf.yz) * uXf.x;
    vec2 n = p / uScreen * 2.0 - 1.0;
    gl_Position = vec4(n.x, -n.y, 0.0, 1.0);
}";
        private const string FsPrim = @"#version 330 core
uniform int uMode;
uniform vec4 uRect;
uniform vec4 uAB;
uniform float uRad;
uniform float uW;
uniform vec4 uC0;
uniform vec4 uC1;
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
        private uint _pPrim, _pTex, _vao;
        private int _lScreenP, _lBoxP, _lXfP, _lModeP, _lRectP, _lAbP, _lRadP, _lWP, _lC0P, _lC1P;
        private int _lScreenT, _lBoxT, _lXfT, _lRectT, _lAlphaT, _lTexT;
        private int _screenW, _screenH;
        private long _frame;
        private uint _cur;
        private float _xs = 1, _xcx, _xcy;
        private readonly List<float[]> _scales = new List<float[]>();
        private readonly List<int[]> _clips = new List<int[]>();

        public GlUiCanvas()
        {
            _pPrim = ZoneGl.LinkProgram(Vs, FsPrim, "ui prim");
            _pTex = ZoneGl.LinkProgram(Vs, FsTex, "ui tex");
            _lScreenP = Gl.GetUniformLocation(_pPrim, "uScreen"); _lBoxP = Gl.GetUniformLocation(_pPrim, "uBox"); _lXfP = Gl.GetUniformLocation(_pPrim, "uXf");
            _lModeP = Gl.GetUniformLocation(_pPrim, "uMode"); _lRectP = Gl.GetUniformLocation(_pPrim, "uRect"); _lAbP = Gl.GetUniformLocation(_pPrim, "uAB");
            _lRadP = Gl.GetUniformLocation(_pPrim, "uRad"); _lWP = Gl.GetUniformLocation(_pPrim, "uW"); _lC0P = Gl.GetUniformLocation(_pPrim, "uC0"); _lC1P = Gl.GetUniformLocation(_pPrim, "uC1");
            _lScreenT = Gl.GetUniformLocation(_pTex, "uScreen"); _lBoxT = Gl.GetUniformLocation(_pTex, "uBox"); _lXfT = Gl.GetUniformLocation(_pTex, "uXf");
            _lRectT = Gl.GetUniformLocation(_pTex, "uRect"); _lAlphaT = Gl.GetUniformLocation(_pTex, "uAlpha"); _lTexT = Gl.GetUniformLocation(_pTex, "uTex");
            _vao = Gl.GenVao();
        }

        // ------------------------------------------------------------ 프레임

        /// <summary>GL 컨텍스트가 현재일 때 한 프레임의 UI 그리기를 시작한다(뷰포트는 이미 창 크기).</summary>
        public void Begin(int w, int h)
        {
            _screenW = w; _screenH = h; ++_frame; _cur = 0;
            _scales.Clear(); _clips.Clear(); _xs = 1; _xcx = _xcy = 0;
            Gl.Disable(Gl.DEPTH_TEST); Gl.Disable(Gl.CULL_FACE); Gl.Disable(Gl.SCISSOR_TEST);
            Gl.Enable(Gl.BLEND); Gl.BlendFunc(Gl.ONE, Gl.ONE_MINUS_SRC_ALPHA);
            Gl.BindVertexArray(_vao);
            if (_cache.Count > 900) Purge();
        }

        public void End()
        {
            Gl.Disable(Gl.SCISSOR_TEST); Gl.Disable(Gl.BLEND);
            _scales.Clear(); _clips.Clear();
        }

        private void Purge()
        {
            List<string> dead = new List<string>();
            foreach (KeyValuePair<string, Tex> kv in _cache) if (kv.Value.Used < _frame - 90) dead.Add(kv.Key);
            foreach (string k in dead) { Gl.DeleteTex(_cache[k].Id); _cache.Remove(k); }
        }

        public void Dispose()
        {
            foreach (Tex t in _cache.Values) Gl.DeleteTex(t.Id);
            _cache.Clear();
            if (_pPrim != 0) { Gl.DeleteProgram(_pPrim); _pPrim = 0; }
            if (_pTex != 0) { Gl.DeleteProgram(_pTex); _pTex = 0; }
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
            UsePrim();
            Gl.Uniform2f(_lScreenP, _screenW, _screenH); Gl.Uniform3f(_lXfP, _xs, _xcx, _xcy);
            Gl.Uniform4f(_lBoxP, r.X - pad, r.Y - pad, r.W + pad * 2, r.H + pad * 2);
            Gl.Uniform1i(_lModeP, mode); Gl.Uniform4f(_lRectP, r.X, r.Y, r.W, r.H); Gl.Uniform4f(_lAbP, ax, ay, bx, by);
            Gl.Uniform1f(_lRadP, rad); Gl.Uniform1f(_lWP, w);
            float cr, cg, cb, ca;
            Col(c0, out cr, out cg, out cb, out ca); Gl.Uniform4f(_lC0P, cr, cg, cb, ca);
            Col(c1, out cr, out cg, out cb, out ca); Gl.Uniform4f(_lC1P, cr, cg, cb, ca);
            Gl.DrawArrays(Gl.TRIANGLE_STRIP, 0, 4);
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

        private static uint Upload(Bitmap b)
        {
            uint t = Gl.GenTexture();
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D, t);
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

        private Tex Raster(string key, int w, int h, Action<GdiUiCanvas> draw)
        {
            Tex t;
            if (_cache.TryGetValue(key, out t)) { t.Used = _frame; return t; }
            w = Math.Max(1, Math.Min(2048, w)); h = Math.Max(1, Math.Min(2048, h));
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
            _cache[key] = t;
            return t;
        }

        private void DrawTex(Tex t, float x, float y, float alpha)
        {
            UseTex();
            Gl.Uniform2f(_lScreenT, _screenW, _screenH); Gl.Uniform3f(_lXfT, _xs, _xcx, _xcy);
            Gl.Uniform4f(_lBoxT, x, y, t.W, t.H); Gl.Uniform4f(_lRectT, x, y, t.W, t.H); Gl.Uniform1f(_lAlphaT, alpha);
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D, t.Id); Gl.Uniform1i(_lTexT, 0);
            Gl.DrawArrays(Gl.TRIANGLE_STRIP, 0, 4);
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
            if (_clips.Count == 0) { Gl.Disable(Gl.SCISSOR_TEST); return; }
            int[] c = _clips[_clips.Count - 1];
            Gl.Enable(Gl.SCISSOR_TEST);
            Gl.Scissor(c[0], _screenH - (c[1] + c[3]), Math.Max(0, c[2]), Math.Max(0, c[3]));
        }

        public void PushClip(UiRect r)
        {
            float x0 = r.X, y0 = r.Y, x1 = r.Right, y1 = r.Bottom;
            if (_xs != 1f) { x0 = _xcx + (x0 - _xcx) * _xs; x1 = _xcx + (x1 - _xcx) * _xs; y0 = _xcy + (y0 - _xcy) * _xs; y1 = _xcy + (y1 - _xcy) * _xs; }
            int ix0 = (int)Math.Floor(x0), iy0 = (int)Math.Floor(y0), ix1 = (int)Math.Ceiling(x1), iy1 = (int)Math.Ceiling(y1);
            if (_clips.Count > 0)
            {
                int[] p = _clips[_clips.Count - 1];
                ix0 = Math.Max(ix0, p[0]); iy0 = Math.Max(iy0, p[1]); ix1 = Math.Min(ix1, p[0] + p[2]); iy1 = Math.Min(iy1, p[1] + p[3]);
            }
            _clips.Add(new[] { ix0, iy0, Math.Max(0, ix1 - ix0), Math.Max(0, iy1 - iy0) });
            ApplyClip();
        }

        public void PopClip() { if (_clips.Count > 0) _clips.RemoveAt(_clips.Count - 1); ApplyClip(); }

        public void PushScale(float scale, float cx, float cy)
        {
            _scales.Add(new[] { _xs, _xcx, _xcy });
            _xs = scale; _xcx = cx; _xcy = cy;
        }

        public void PopScale()
        {
            if (_scales.Count == 0) return;
            float[] p = _scales[_scales.Count - 1]; _scales.RemoveAt(_scales.Count - 1);
            _xs = p[0]; _xcx = p[1]; _xcy = p[2];
        }
    }
}
