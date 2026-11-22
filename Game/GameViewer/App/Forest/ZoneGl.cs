//***************************************************************************
// ZoneGl.cs : 게임 창(컨트롤)에 OpenGL 로 직접 그린다.
//   1) 지면: ZoneGroundTex(위에서 본 바닥 그림)를 원근 카메라(ZoneCamera)가 보는 지면 사각형에 입힌다.
//   2) 겹쳐 그리기: GDI+ 로 그린 한 프레임(스프라이트/이펙트/HUD/창, 투명 배경, 곱해진 알파)을 텍스처로 올려 그 위에 합성한다.
//   예전처럼 GL 을 숨은 FBO 에 그리고 glReadPixels 로 가져오는 비용이 없다. 올리는 것은 GDI 프레임 한 장뿐이다.
//   UI 스레드에서만 부른다. 만들기에 성공하기 전에는 창의 픽셀 포맷을 건드리지 않는다(실패해도 GDI 로 계속할 수 있게).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using GameViewer.App.Render;
using Core.Ui;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    internal sealed class ZoneGl : IDisposable
    {
        private const string GroundVs = @"#version 330 core
uniform mat4 uVP;
uniform vec4 uRect;
out vec2 vUv;
out vec2 vWorld;
void main()
{
    vec2 c = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1));
    vUv = c;
    vec2 w = uRect.xy + c * uRect.zw;
    vWorld = w;
    gl_Position = uVP * vec4(w.x, w.y, 0.0, 1.0);
}";
        private const string GroundFs = @"#version 330 core
uniform sampler2D uTex;
uniform vec2 uTarget;
uniform vec3 uFogColor;
uniform vec2 uFogRange;
in vec2 vUv;
in vec2 vWorld;
out vec4 oColor;
void main()
{
    vec3 c = texture(uTex, vUv).rgb;
    float f = smoothstep(uFogRange.x, uFogRange.y, distance(vWorld, uTarget));
    oColor = vec4(mix(c, uFogColor, f * 0.85), 1.0);
}";
        private const string OverlayVs = @"#version 330 core
out vec2 vUv;
void main()
{
    vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
    vUv = vec2(p.x, 1.0 - p.y);
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}";
        private const string OverlayFs = @"#version 330 core
uniform sampler2D uTex;
in vec2 vUv;
out vec4 oColor;
void main()
{
    oColor = texture(uTex, vUv);
}";

        /// <summary>존 화면을 3D 지면(GL 직접 출력)으로 그릴지. 기본은 2D 지면이고, 환경변수 GAMEVIEWER_3DZONE 을 주면 켠다(GAMEVIEWER_NO3DZONE / GAMEVIEWER_NO3D 가 있으면 항상 끈다).
        /// 3D 영웅/몬스터(MonsterGl)는 이 값과 상관없이 켜져 있다.</summary>
        public static bool Enabled = Environment.GetEnvironmentVariable("GAMEVIEWER_3DZONE") != null && Environment.GetEnvironmentVariable("GAMEVIEWER_NO3DZONE") == null && Environment.GetEnvironmentVariable("GAMEVIEWER_NO3D") == null;

        private GlContext _ctx;
        private uint _progGround, _progOverlay, _vao, _texGround, _texOverlay;
        private int _groundVersion = -1, _overlayW, _overlayH;
        private int _locVP, _locRect, _locGroundTex, _locOverlayTex, _locTarget, _locFogColor, _locFogRange;
        private int _errors;
        private bool _swapSet;
        private GlUiCanvas _ui;
        /// <summary>GL UI 그리기가 한 번이라도 실패하면 true(이후로는 GDI 가 UI 를 그린다).</summary>
        public bool UiFailed { get; private set; }
        public string Info { get; private set; }
        public string LastError { get; private set; }

        /// <summary>
        /// 숨은 창에서 GL 자원을 모두 만들어 검사한 뒤, 마지막에 hwnd 창에 연결한다. 어느 단계든 실패하면 null(창은 건드리지 않았거나 그대로).
        /// </summary>
        public static ZoneGl TryCreate(IntPtr hwnd, out string error)
        {
            error = null;
            ZoneGl z = new ZoneGl();
            try
            {
                z._ctx = new GlContext(); z._ctx.Create();
                z.Info = z._ctx.Description;
                z._progGround = Link(GroundVs, GroundFs, "zone ground"); z._progOverlay = Link(OverlayVs, OverlayFs, "zone overlay");
                z._locVP = Gl.GetUniformLocation(z._progGround, "uVP"); z._locRect = Gl.GetUniformLocation(z._progGround, "uRect"); z._locGroundTex = Gl.GetUniformLocation(z._progGround, "uTex");
                z._locTarget = Gl.GetUniformLocation(z._progGround, "uTarget"); z._locFogColor = Gl.GetUniformLocation(z._progGround, "uFogColor"); z._locFogRange = Gl.GetUniformLocation(z._progGround, "uFogRange");
                z._locOverlayTex = Gl.GetUniformLocation(z._progOverlay, "uTex");
                z._vao = Gl.GenVao();
                z._texGround = Gl.GenTexture(); z._texOverlay = Gl.GenTexture();
                Gl.BindTexture(Gl.TEXTURE_2D, z._texOverlay);
                Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MIN_FILTER, Gl.NEAREST); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MAG_FILTER, Gl.NEAREST);
                Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_S, Gl.CLAMP_TO_EDGE); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_T, Gl.CLAMP_TO_EDGE);
                if (Gl.GetError() != 0) throw new InvalidOperationException("GL 초기화 중 오류");
                if (!z._ctx.AttachDisplay(hwnd)) throw new InvalidOperationException("게임 창에 OpenGL 을 연결하지 못했습니다.");
                return z;
            }
            catch (Exception ex)
            {
                error = ex.Message; z.Dispose(); return null;
            }
        }

        private static uint Compile(uint type, string src, string what)
        {
            uint sh = Gl.CreateShader(type);
            Gl.ShaderSource(sh, 1, new[] { src }, null);
            Gl.CompileShader(sh);
            int ok; Gl.GetShaderiv(sh, Gl.COMPILE_STATUS, out ok);
            if (ok == 0)
            {
                int len; StringBuilder log = new StringBuilder(2048); Gl.GetShaderInfoLog(sh, log.Capacity, out len, log);
                Gl.DeleteShader(sh);
                throw new InvalidOperationException(what + " 셰이더 컴파일 실패: " + log);
            }
            return sh;
        }

        internal static uint LinkProgram(string vs, string fs, string name) { return Link(vs, fs, name); }

        private static uint Link(string vs, string fs, string name)
        {
            uint v = Compile(Gl.VERTEX_SHADER, vs, name + ".vs"), f = Compile(Gl.FRAGMENT_SHADER, fs, name + ".fs");
            uint p = Gl.CreateProgram(); Gl.AttachShader(p, v); Gl.AttachShader(p, f); Gl.LinkProgram(p);
            int ok; Gl.GetProgramiv(p, Gl.LINK_STATUS, out ok);
            if (ok == 0)
            {
                int len; StringBuilder log = new StringBuilder(2048); Gl.GetProgramInfoLog(p, log.Capacity, out len, log);
                throw new InvalidOperationException(name + " 프로그램 링크 실패: " + log);
            }
            Gl.DeleteShader(v); Gl.DeleteShader(f);
            return p;
        }

        private static IntPtr Lock(Bitmap bmp, PixelFormat pf, out BitmapData bd)
        {
            bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, pf);
            return bd.Scan0;
        }

        private void UploadGround(ZoneGroundTex g)
        {
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D, _texGround);
            BitmapData bd; IntPtr p = Lock(g.Bmp, PixelFormat.Format32bppArgb, out bd);
            try
            {
                if (bd.Stride != g.Bmp.Width * 4) throw new InvalidOperationException("지면 그림의 줄 간격이 예상과 다릅니다.");
                Gl.PixelStorei(Gl.UNPACK_ALIGNMENT, 4);
                Gl.TexImage2D(Gl.TEXTURE_2D, 0, (int)Gl.RGBA8, g.Bmp.Width, g.Bmp.Height, 0, Gl.BGRA, Gl.UNSIGNED_BYTE, p);
            }
            finally { g.Bmp.UnlockBits(bd); }
            Gl.GenerateMipmap(Gl.TEXTURE_2D);
            Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MIN_FILTER, Gl.LINEAR_MIPMAP_LINEAR); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MAG_FILTER, Gl.LINEAR);
            Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_S, Gl.CLAMP_TO_EDGE); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_T, Gl.CLAMP_TO_EDGE);
            float maxA; Gl.GetFloatv(Gl.MAX_TEXTURE_MAX_ANISOTROPY, out maxA);
            if (maxA >= 2f) Gl.TexParameterf(Gl.TEXTURE_2D, Gl.TEXTURE_MAX_ANISOTROPY, Math.Min(8f, maxA));
            Gl.GetError();                                          // 비등방성 확장이 없으면 생기는 오류는 무시
            _groundVersion = g.Version;
        }

        private void UploadOverlay(Bitmap frame)
        {
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D, _texOverlay);
            BitmapData bd; IntPtr p = Lock(frame, PixelFormat.Format32bppPArgb, out bd);
            try
            {
                Gl.PixelStorei(Gl.UNPACK_ALIGNMENT, 4);
                if (frame.Width != _overlayW || frame.Height != _overlayH)
                {
                    Gl.TexImage2D(Gl.TEXTURE_2D, 0, (int)Gl.RGBA8, frame.Width, frame.Height, 0, Gl.BGRA, Gl.UNSIGNED_BYTE, p);
                    _overlayW = frame.Width; _overlayH = frame.Height;
                }
                else Gl.TexSubImage2D(Gl.TEXTURE_2D, 0, 0, 0, frame.Width, frame.Height, Gl.BGRA, Gl.UNSIGNED_BYTE, p);
            }
            finally { frame.UnlockBits(bd); }
        }

        /// <summary>
        /// 한 프레임을 창에 올린다. cam/ground 가 있으면 지면을 원근으로 그리고(없으면 검은 바탕), 그 위에 overlay(PArgb 프레임)를 합성한다.
        /// 이미 그린 프레임이 있고 clear 색은 지면 밖(멀리)이 비칠 때의 색이다.
        /// </summary>
        public bool Present(int w, int h, ZoneCamera cam, ZoneGroundTex ground, Bitmap overlay, float clearR, float clearG, float clearB, Action<IUiCanvas> uiDraw = null)
        {
            if (_ctx == null || !_ctx.BeginDisplay()) return false;
            try
            {
                if (!_swapSet) { _swapSet = true; _ctx.SetSwapInterval(1); }                     // 수직 동기화(확장이 없으면 무시)
                Gl.Viewport(0, 0, w, h);
                Gl.Disable(Gl.DEPTH_TEST); Gl.Disable(Gl.CULL_FACE); Gl.Disable(Gl.BLEND);
                Gl.ClearColor(clearR, clearG, clearB, 1f); Gl.Clear(Gl.COLOR_BUFFER_BIT);
                if (cam != null && ground != null && ground.Bmp != null)
                {
                    if (_groundVersion != ground.Version) UploadGround(ground);
                    Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D, _texGround);
                    Gl.UseProgram(_progGround);
                    Gl.Mat(_locVP, cam.ViewProj());
                    Gl.Uniform4f(_locRect, ground.OriginX, ground.OriginY, ground.WorldW, ground.WorldH);
                    Gl.Uniform1i(_locGroundTex, 0);
                    Gl.Uniform2f(_locTarget, cam.TargetX, cam.TargetY);
                    Gl.Uniform3f(_locFogColor, clearR, clearG, clearB);
                    Gl.Uniform2f(_locFogRange, ZoneCamera.GroundRange * 0.45f, ZoneCamera.GroundRange);          // 멀어질수록 지면 밖 색으로 풀려 먼 가장자리가 보이지 않게 한다
                    Gl.BindVertexArray(_vao); Gl.DrawArrays(Gl.TRIANGLE_STRIP, 0, 4);
                }
                if (overlay != null)
                {
                    UploadOverlay(overlay);
                    Gl.Enable(Gl.BLEND); Gl.BlendFunc(Gl.ONE, Gl.ONE_MINUS_SRC_ALPHA);          // 곱해진 알파(PArgb)
                    Gl.UseProgram(_progOverlay); Gl.Uniform1i(_locOverlayTex, 0);
                    Gl.BindVertexArray(_vao); Gl.DrawArrays(Gl.TRIANGLES, 0, 3);
                    Gl.Disable(Gl.BLEND);
                }
                if (uiDraw != null && !UiFailed)           // 새 UI 창은 GDI 프레임 위에 GL 로 직접 그린다(창/툴팁/도크/토스트)
                {
                    try
                    {
                        if (_ui == null) _ui = new GlUiCanvas();
                        _ui.Begin(w, h);
                        try { uiDraw(_ui); } finally { _ui.End(); }
                    }
                    catch (Exception ex) { UiFailed = true; LastError = "GL UI: " + ex.Message; Console.Error.WriteLine("GL UI 를 쓸 수 없어 GDI 로 전환합니다: " + ex); }
                }
                uint e; while ((e = Gl.GetError()) != 0) if (_errors++ < 5) LastError = "GL 오류 0x" + e.ToString("X");
            }
            finally { _ctx.EndDisplay(); }
            return true;
        }

        public void Dispose()
        {
            if (_ctx == null) return;
            try
            {
                _ctx.EnsureCurrent();
                if (_ui != null) { _ui.Dispose(); _ui = null; }
                Gl.DeleteTex(_texGround); Gl.DeleteTex(_texOverlay); Gl.DeleteVao(_vao);
                if (_progGround != 0) Gl.DeleteProgram(_progGround); if (_progOverlay != 0) Gl.DeleteProgram(_progOverlay);
            }
            catch (Exception) { }
            _ctx.Dispose(); _ctx = null;
        }
    }
}
