//***************************************************************************
// RenderContext.cs : 한 프레임을 그리는 데 쓰는 공용 상태(카메라/좌표 변환/폰트/브러시 캐시).
// 렌더러는 System.Drawing 만 쓰고 폼/컨트롤을 모른다 — 그래서 PNG 로 찍는 테스트도 가능하다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public sealed class ViewState
    {
        public float CamX = 500, CamY = 500;
        public double Scale = 20;               // px per world unit
        public int Width = 1280, Height = 800;
        public ulong SelectedId;
        public bool HasMouse;
        public int MouseX = -1, MouseY = -1;     // 화면 좌표의 마우스(창 안의 호버 표시용)
        public float MouseWorldX, MouseWorldY;
        public uint HoverNpcId;                 // 마우스가 올라간 NPC(없으면 0)
        public bool ShowInfo = false;       // 경험치바 아래 정보 창(입장 상태/위치/전투 기록)은 기본으로 꺼 두고 단축키(기본 I)로 연다
        public int BagFlashSeq, BagFlashArgb;             // 아이템이 가방 단추에 닿을 때마다 오르는 번호와 반짝일 색(GameCanvas 가 위쪽 단추를 반짝이게 한다)
        public PointF BagTarget = new PointF(-1f, -1f);   // 위쪽 단추 줄의 가방 단추 가운데(획득 아이템이 날아가 들어가는 곳). x < 0 이면 모름
        public float DockLeft;              // 오른쪽 위 창 단추 줄의 왼쪽 끝 x(GameCanvas 가 채움). 재화 알약은 이보다 오른쪽으로 나가지 않는다. 0 이면 모름
        public RectangleF HelpChip;         // 마지막으로 그린 도움말 단추(오른쪽 위 줄) 영역 - 마우스 클릭 판정용
        public RectangleF HelpCard, HelpClose;      // 마지막으로 그린 도움말 카드와 그 닫기 단추 영역 - 마우스 클릭 판정용
        public bool ShowHelp = false;      // 도움말은 기본으로 꺼 두고, 오른쪽 위 줄의 도움말 단추로 열고 닫는다(단축키 없음)
        public int LogMode;                     // 0 떠오르는 줄, 1 탭 로그 창, 2 끔 (L 키로 돈다)
        public bool ShowLog { get { return LogMode == 0; } set { LogMode = value ? 0 : 2; } }
        public GameViewer.Core.Logic.LogTab LogTabSel = GameViewer.Core.Logic.LogTab.All;
        public int LogScroll;                   // 로그 창에서 위로 거슬러 올라간 줄 수
        public int DragSlot = -1;               // 스킬바에서 끌고 있는 칸(1.. = 스킬, -1 없음)
        public bool ChatActive;                 // 채팅 입력 중(입력 칸은 컨트롤이 그린다)
        public string ChatDraft = "";
        public GameViewer.Core.Logic.ViewSettings Settings = new GameViewer.Core.Logic.ViewSettings();
        public string WeatherLabel;             // 지도 밑에 적는 날씨/시간대 문구(없으면 null)
        public string BgmLabel;                 // 지금 흐르는 배경음악 이름(없으면 null)
        public bool IntroBanner = true;         // 존 이름 배너를 보일지(재접속은 검은 화면 페이드만)
        public readonly GameViewer.Core.Logic.RegionTracker Regions = new GameViewer.Core.Logic.RegionTracker();       // 영웅이 있는 지역("대나무 군락" 등)과 그 이름 알림
        public long IntroStartMs = -1;          // 존 입장 연출을 시작한 시각(-1 이면 없음)
        public bool MapOpen;                    // 월드맵 창
        public float MapZoom = 1f, MapCx = float.NaN, MapCy = float.NaN;   // NaN = 월드 가운데
        public bool MapPerfActive;
        public int MapCandidateCount, MapVisibleCount;
        public double MapCollectMs;
        public double FrameMs;                  // 마지막 프레임을 그리는 데 걸린 시간
        public ulong HoverId;                   // 마우스가 올라가 있는 엔티티
        public bool HeroSelectOpen;             // 영웅 선택 창이 열려 있는가 (열려 있으면 게임 입력은 막는다)
        public bool ZoneSelectOpen;             // 존 변경 창이 열려 있는가 (열려 있으면 게임 입력은 막는다)
        public bool EnforceZoneLevel;           // 존 입장 최소 레벨을 적용하는가(서버에 붙은 실행만. 데모는 레벨 제한이 없다)
        public bool ZoneTerrainPick;            // 존 변경 창이 시험장의 지형(1~10) 고르기 단계인가
        public int ZoneSelectIndex;             // 존 변경 창에서 가리키는 줄
        public int HeroSelectIndex;             // 영웅 선택 창에서 가리키는 줄
        public double Fps;
        public string PerfTiming, PerfMemory, PerfReadback, PerfScene;
        public readonly long[] PotionDeniedMs = { -100000, -100000 };   // 물약 칸(체력, 마나)을 못 쓰는 상태에서 누른 시각 - 칸이 좌우로 떤다
        public System.Collections.Generic.IList<GameViewer.Core.Ui.QuestSpot> QuestSpots;      // 월드맵에 표시할 퀘스트 안내 지점(GameCanvas 가 퀘스트 현황이 바뀔 때 채운다)
        public GameViewer.Core.Logic.NpcGuide NpcGuide;   // 판다를 받으러 가라는 안내(NpcGuideHud 가 그린다)
        public GameViewer.Core.Logic.BossRush Rush;   // 보스 돌진 상태(RushHud 가 표시한다). 세션을 새로 만들 때마다 GameCanvas 가 채운다

        // ------------------------------------------------------------------ 좌표 변환
        // 2D(기본): 화면 = (월드 - 카메라) * Scale. 3D(Cam3D 가 있을 때): 지면은 원근으로 보이고, 그리는 코드는 "지역 투영"을 쓴다.
        //   BeginLocal(wx, wy) 를 부르면 그 점 둘레를 직교로 근사한 (카메라/Scale/Ky)로 바꿔서, 기존 2D 그리기 코드가
        //   그 점의 원근 위치/크기대로 그려진다(가까울수록 크고, 지면 세로는 Ky 만큼 눌린다). EndLocal() 로 되돌린다.
        public float Ky = 1f;                                   // 지면 세로(월드 y)가 화면에서 차지하는 비율(2D = 1)
        public GameViewer.App.Forest.ZoneCamera Cam3D;          // null 이면 예전 2D
        private struct LocalFrame { public float CamX, CamY, Ky; public double Scale; }
        private readonly LocalFrame[] _local = new LocalFrame[6];
        private int _localDepth;
        public bool Is3D { get { return Cam3D != null; } }

        /// <summary>프레임 시작에 한 번: 3D 카메라를 지금의 카메라/배율/화면 크기에 맞추고, 전역 Ky 를 가운데 값으로 둔다.</summary>
        public void SyncCamera()
        {
            _localDepth = 0;
            if (Cam3D == null) { Ky = 1f; return; }
            Cam3D.TargetX = CamX; Cam3D.TargetY = CamY; Cam3D.Scale = (float)Scale; Cam3D.Width = Width; Cam3D.Height = Height; Cam3D.Update();
            Ky = Cam3D.GroundKy;
        }

        /// <summary>월드 점 둘레를 지역 투영으로 바꾼다. 3D 가 아니거나 카메라 뒤쪽이면 아무것도 하지 않고 false(그때는 EndLocal 도 부르지 않는다).</summary>
        public bool BeginLocal(float wx, float wy)
        {
            if (Cam3D == null || _localDepth >= _local.Length) return false;
            float cx, cy, k, ky;
            if (!Cam3D.LocalView(wx, wy, out cx, out cy, out k, out ky)) return false;
            LocalFrame f; f.CamX = CamX; f.CamY = CamY; f.Ky = Ky; f.Scale = Scale; _local[_localDepth++] = f;
            Scale = k; Ky = ky; CamX = cx; CamY = cy;
            return true;
        }

        public void EndLocal()
        {
            if (_localDepth <= 0) return;
            LocalFrame f = _local[--_localDepth];
            CamX = f.CamX; CamY = f.CamY; Ky = f.Ky; Scale = f.Scale;
        }

        public float ToScreenX(float wx) { return (float)((wx - CamX) * Scale + Width * 0.5); }
        public float ToScreenY(float wy) { return (float)((wy - CamY) * Scale * Ky + Height * 0.5); }
        public float ToWorldX(float sx) { return (float)((sx - Width * 0.5) / Scale + CamX); }
        public float ToWorldY(float sy) { return (float)((sy - Height * 0.5) / (Scale * Ky) + CamY); }

        /// <summary>월드 지면 점 -> 화면. 3D 에서는 원근 투영으로 정확하게 구한다(화면 가장자리 표시/방향 화살표 같은 "이 점이 화면 어디인가"용).</summary>
        public void ToScreen(float wx, float wy, out float sx, out float sy)
        {
            if (Cam3D != null && _localDepth == 0) { float k; if (Cam3D.Project(wx, wy, 0f, out sx, out sy, out k)) return; }
            sx = ToScreenX(wx); sy = ToScreenY(wy);
        }

        /// <summary>화면 점 -> 지면의 월드 좌표. 3D 에서는 시선을 지면과 교차시켜 정확하게 구한다(마우스 클릭/호버/대상 선택용).</summary>
        public void ToWorld(float sx, float sy, out float wx, out float wy)
        {
            if (Cam3D != null && _localDepth == 0 && Cam3D.Unproject(sx, sy, out wx, out wy)) return;
            wx = ToWorldX(sx); wy = ToWorldY(sy);
        }

        /// <summary>화면(여유 margin px 포함)이 지면에서 덮는 월드 사각형. 그릴 것을 추리는 용도(3D 에서는 멀리 보이는 쪽이 더 넓다). maxDist 밖은 자른다.</summary>
        public void VisibleWorld(float marginPx, out float x0, out float y0, out float x1, out float y1)
        {
            if (Cam3D != null && _localDepth == 0)
            {
                float a, b, c, d; Cam3D.GroundBounds(GameViewer.App.Forest.ZoneCamera.GroundRange, out a, out b, out c, out d);
                float m = marginPx / (float)Math.Max(1.0, Scale);
                x0 = a - m; y0 = b - m; x1 = c + m; y1 = d + m; return;
            }
            x0 = ToWorldX(-marginPx); y0 = ToWorldY(-marginPx); x1 = ToWorldX(Width + marginPx); y1 = ToWorldY(Height + marginPx);
        }

        public float Px(float units) { return (float)(units * Scale); }
    }

    /// <summary>프레임마다 새로 만들지 않도록 폰트/브러시/펜을 모아둔다.</summary>
    public sealed class Resources : IDisposable
    {
        public readonly string FontFamily;
        public readonly Font Small, Normal, Bold, Big, Huge;
        private readonly Dictionary<int, SolidBrush> _brushes = new Dictionary<int, SolidBrush>();
        private readonly Dictionary<long, Pen> _pens = new Dictionary<long, Pen>();
        private readonly Dictionary<long, Pen> _dashPens = new Dictionary<long, Pen>();
        public readonly StringFormat Center = new StringFormat();

        public Resources()
        {
            FontFamily = PickFont(new string[] { "Malgun Gothic", "맑은 고딕", "NanumGothic", "Noto Sans CJK KR", "Segoe UI", "Arial" });
            Small = new Font(FontFamily, 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            Normal = new Font(FontFamily, 10f, FontStyle.Regular, GraphicsUnit.Point);
            Bold = new Font(FontFamily, 10f, FontStyle.Bold, GraphicsUnit.Point);
            Big = new Font(FontFamily, 14f, FontStyle.Bold, GraphicsUnit.Point);
            Huge = new Font(FontFamily, 22f, FontStyle.Bold, GraphicsUnit.Point);
            Center.Alignment = StringAlignment.Center;
            Center.LineAlignment = StringAlignment.Center;
        }

        private static string PickFont(string[] names)
        {
            HashSet<string> have = new HashSet<string>();
            foreach (FontFamily f in System.Drawing.FontFamily.Families) have.Add(f.Name);
            foreach (string n in names) if (have.Contains(n)) return n;
            return System.Drawing.FontFamily.GenericSansSerif.Name;
        }

        public SolidBrush Brush(Color c)
        {
            int key = c.ToArgb();
            SolidBrush b;
            if (!_brushes.TryGetValue(key, out b)) { b = new SolidBrush(c); _brushes[key] = b; }
            return b;
        }
        public SolidBrush Brush(int a, int r, int g, int bl) { return Brush(Color.FromArgb(Clamp(a), Clamp(r), Clamp(g), Clamp(bl))); }

        public Pen Pen(Color c, float width)
        {
            long key = ((long)c.ToArgb() << 16) ^ (long)(width * 10);
            Pen p;
            if (!_pens.TryGetValue(key, out p)) { p = new Pen(c, width); p.LineJoin = LineJoin.Round; _pens[key] = p; }
            return p;
        }
        /// <summary>점선 펜(캐시). 점선이 흘러가는 효과는 offset 으로 준다.</summary>
        public Pen DashPen(Color c, float width, float offset)
        {
            long key = ((long)c.ToArgb() << 16) ^ (long)(width * 10);
            Pen p;
            if (!_dashPens.TryGetValue(key, out p)) { p = new Pen(c, width); p.DashStyle = DashStyle.Dash; p.LineJoin = LineJoin.Round; _dashPens[key] = p; }
            p.DashOffset = offset;
            return p;
        }

        public Pen Pen(int a, int r, int g, int b, float width) { return Pen(Color.FromArgb(Clamp(a), Clamp(r), Clamp(g), Clamp(b)), width); }

        public static int Clamp(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }

        /// <summary>글자에 검은 외곽선을 둘러 어떤 배경에서도 읽히게 그린다.</summary>
        /// <remarks>
        /// 외곽선 글자는 DrawString 을 5번 부르는 비싼 그림이라, (글자, 글꼴, 색, 정렬, 배율)마다 한 번만 비트맵으로 그려 두고 그 비트맵을 찍는다.
        /// 변환이 회전/비균일 배율이면 예전처럼 직접 그린다. 투명도는 찍을 때 곱한다(색의 알파 = 페이드).
        /// </remarks>
        public void OutlinedText(IGfx g, string text, Font font, Color color, float x, float y, StringFormat fmt)
        {
            if (!TextCacheOn || string.IsNullOrEmpty(text) || text.Length > 80 || color.A < 4) { if (!string.IsNullOrEmpty(text) && color.A >= 4) OutlinedTextDirect(g, text, font, color, x, y, fmt); return; }
            float m11, m22, dx, dy;
            {
                float[] e = g.GetTransformElements();
                if (Math.Abs(e[1]) > 0.001f || Math.Abs(e[2]) > 0.001f || Math.Abs(e[0] - e[3]) > 0.01f) { OutlinedTextDirect(g, text, font, color, x, y, fmt); return; }
                m11 = e[0]; m22 = e[3]; dx = e[4]; dy = e[5];
            }
            if (m11 < 0.5f || m11 > 4f) { OutlinedTextDirect(g, text, font, color, x, y, fmt); return; }
            int qs = Math.Abs(m11 - 1f) < 0.01f ? 8 : (int)Math.Round(m11 * 8f);          // 배율은 1/8 단위로 묶는다
            StringAlignment ha = fmt != null ? fmt.Alignment : StringAlignment.Near, va = fmt != null ? fmt.LineAlignment : StringAlignment.Near;
            int rgb = color.ToArgb() & 0xFFFFFF;
            string key = qs + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(font) + "|" + (int)ha + (int)va + "|" + rgb.ToString("x6") + "|" + text;
            TextEntry te;
            if (!_text.TryGetValue(key, out te))
            {
                if (_text.Count >= TextCacheMax) PurgeText();
                te = MakeText(g, text, font, qs / 8f, Color.FromArgb(255, color), ha, va);
                _text[key] = te;
            }
            te.Used = _textTick;
            float px = m11 * x + dx, py = m22 * y + dy;        // 화면(변환 후) 기준점
            float left = ha == StringAlignment.Near ? px - TextPad : (ha == StringAlignment.Center ? px - te.Bmp.Width / 2f : px - te.Bmp.Width + TextPad);
            float top = va == StringAlignment.Near ? py - TextPad : (va == StringAlignment.Center ? py - te.Bmp.Height / 2f : py - te.Bmp.Height + TextPad);
            GfxState st = g.Save();
            g.ResetTransform();
            System.Drawing.Imaging.ImageAttributes ia = color.A >= 252 ? null : AlphaAttr(color.A / 255f);
            Rectangle dst = new Rectangle((int)Math.Round(left), (int)Math.Round(top), te.Bmp.Width, te.Bmp.Height);
            if (ia == null) g.DrawImage(te.Bmp, dst.X, dst.Y, te.Bmp.Width, te.Bmp.Height);
            else g.DrawImage(te.Bmp, dst, 0, 0, te.Bmp.Width, te.Bmp.Height, GraphicsUnit.Pixel, ia);
            g.Restore(st);
        }

        /// <summary>캐시 없이 예전 방식(5번 그리기)으로 그린다.</summary>
        public void OutlinedTextDirect(IGfx g, string text, Font font, Color color, float x, float y, StringFormat fmt)
        {
            SolidBrush shadow = Brush(Color.FromArgb(Math.Min(220, (int)color.A), 0, 0, 0));
            g.DrawString(text, font, shadow, x - 1, y, fmt);
            g.DrawString(text, font, shadow, x + 1, y, fmt);
            g.DrawString(text, font, shadow, x, y - 1, fmt);
            g.DrawString(text, font, shadow, x, y + 1, fmt);
            g.DrawString(text, font, Brush(color), x, y, fmt);
        }

        // ------------------------------------------------------------------ 외곽선 글자 캐시
        public bool TextCacheOn = GameViewer.Core.Config.EngineConfig.Current.Graphics.EnableTextCache;        // 비교/문제 확인용으로 끌 수 있다
        private const int TextPad = 3, TextCacheMax = 600;
        private sealed class TextEntry { public Bitmap Bmp; public long Used; }
        private readonly Dictionary<string, TextEntry> _text = new Dictionary<string, TextEntry>();
        private readonly Dictionary<long, Font> _scaledFonts = new Dictionary<long, Font>();
        private readonly System.Drawing.Imaging.ImageAttributes[] _alphaAttr = new System.Drawing.Imaging.ImageAttributes[17];
        private Bitmap _measBmp; private Graphics _meas;
        private long _textTick;
        public int TextCacheCount { get { return _text.Count; } }
        public int TextCacheMisses;

        /// <summary>프레임마다 한 번 부른다(오래 안 쓴 글자를 비우는 기준 시각).</summary>
        public void TextFrame() { ++_textTick; }

        private System.Drawing.Imaging.ImageAttributes AlphaAttr(float a)
        {
            int k = (int)Math.Round(Math.Max(0f, Math.Min(1f, a)) * 16);
            if (_alphaAttr[k] == null)
            {
                System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = k / 16f;
                System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes(); GfxAttr.SetColorMatrix(ia, cm); _alphaAttr[k] = ia;
            }
            return _alphaAttr[k];
        }

        private Font ScaledFont(Font f, int qs)
        {
            if (qs == 8) return f;
            long key = ((long)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f) << 8) | (uint)qs;
            Font sf;
            if (!_scaledFonts.TryGetValue(key, out sf)) { sf = new Font(f.FontFamily, f.Size * qs / 8f, f.Style, f.Unit); _scaledFonts[key] = sf; }
            return sf;
        }

        private TextEntry MakeText(IGfx like, string text, Font font, float scale, Color color, StringAlignment ha, StringAlignment va)
        {
            ++TextCacheMisses;
            Font f = ScaledFont(font, (int)Math.Round(scale * 8f));
            if (_meas == null) { _measBmp = new Bitmap(4, 4); _meas = Graphics.FromImage(_measBmp); }
            _meas.TextRenderingHint = like.TextRenderingHint;
            SizeF sz = _meas.MeasureString(text, f);
            int bw = (int)Math.Ceiling(sz.Width) + TextPad * 2 + 2, bh = (int)Math.Ceiling(sz.Height) + TextPad * 2;
            Bitmap bmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (GdiGfx lg = GdiGfx.FromImage(bmp))
            using (StringFormat sf = new StringFormat())
            {
                lg.TextRenderingHint = like.TextRenderingHint; lg.SmoothingMode = like.SmoothingMode;
                sf.Alignment = ha; sf.LineAlignment = va; sf.FormatFlags = StringFormatFlags.NoWrap;
                int off = Math.Max(1, (int)Math.Round(scale));
                RectangleF r = new RectangleF(TextPad, TextPad, bw - TextPad * 2, bh - TextPad * 2);
                SolidBrush shadow = Brush(Color.FromArgb(220, 0, 0, 0));
                lg.DrawString(text, f, shadow, new RectangleF(r.X - off, r.Y, r.Width, r.Height), sf);
                lg.DrawString(text, f, shadow, new RectangleF(r.X + off, r.Y, r.Width, r.Height), sf);
                lg.DrawString(text, f, shadow, new RectangleF(r.X, r.Y - off, r.Width, r.Height), sf);
                lg.DrawString(text, f, shadow, new RectangleF(r.X, r.Y + off, r.Width, r.Height), sf);
                lg.DrawString(text, f, Brush(color), r, sf);
            }
            TextEntry te = new TextEntry(); te.Bmp = bmp; te.Used = _textTick;
            return te;
        }

        /// <summary>가득 차면 한동안 안 쓴 글자를 비운다. 그래도 많으면 절반 이상을 비운다.</summary>
        private void PurgeText()
        {
            List<string> dead = new List<string>();
            long cutoff = _textTick - 120;
            foreach (KeyValuePair<string, TextEntry> kv in _text) if (kv.Value.Used < cutoff) dead.Add(kv.Key);
            if (dead.Count < _text.Count / 4)
            {
                long mid = _textTick - 20; dead.Clear();
                foreach (KeyValuePair<string, TextEntry> kv in _text) if (kv.Value.Used < mid) dead.Add(kv.Key);
            }
            foreach (string k in dead) { _text[k].Bmp.Dispose(); _text.Remove(k); }
        }

        public void Dispose()
        {
            Small.Dispose(); Normal.Dispose(); Bold.Dispose(); Big.Dispose(); Huge.Dispose(); Center.Dispose();
            foreach (TextEntry te in _text.Values) te.Bmp.Dispose();
            foreach (Font sf in _scaledFonts.Values) sf.Dispose();
            foreach (System.Drawing.Imaging.ImageAttributes ia in _alphaAttr) if (ia != null) ia.Dispose();
            if (_meas != null) { _meas.Dispose(); _measBmp.Dispose(); }
            foreach (SolidBrush b in _brushes.Values) b.Dispose();
            foreach (Pen p in _pens.Values) p.Dispose();
            foreach (Pen p in _dashPens.Values) p.Dispose();
        }
    }

    public static class Noise
    {
        /// <summary>정수 격자 해시 (결정적, 0..uint.MaxValue).</summary>
        public static uint Hash(int x, int y, uint seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + seed * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return h ^ (h >> 16);
            }
        }
        public static float Hash01(int x, int y, uint seed) { return (Hash(x, y, seed) & 0xFFFFFF) / 16777216f; }

        /// <summary>부드러운 값 노이즈 (0..1).</summary>
        public static float Value(float x, float y, uint seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float tx = x - xi, ty = y - yi;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            float a = Hash01(xi, yi, seed), b = Hash01(xi + 1, yi, seed);
            float c = Hash01(xi, yi + 1, seed), d = Hash01(xi + 1, yi + 1, seed);
            float top = a + (b - a) * tx, bot = c + (d - c) * tx;
            return top + (bot - top) * ty;
        }
    }
}
