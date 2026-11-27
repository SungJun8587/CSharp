//***************************************************************************
// StartScreen.cs : 클라이언트 시작 화면. 로딩바 -> 영웅 선택 -> 게임 시작 버튼.
// System.Drawing 만 쓰므로 PNG 스냅샷 도구도 같은 코드를 쓴다. 입력 처리는 GameCanvas 가 하고, 여기는 그리기와 판정 영역만 맡는다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GameViewer.App.Forest;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Model3D;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;
using GameViewer.Core.Net;

namespace GameViewer.App.Render
{
    /// <summary>시작 화면의 서버 선택 칸에 쓰는 데이터: 서버 목록, 접속 측정 결과, 고른 서버.</summary>
    public sealed class ServerPanel
    {
        public List<ServerEntry> List = new List<ServerEntry>();
        public ServerProbe Probe;
        public int Selected;
    }

    public sealed class StartScreen : IDisposable
    {
        private readonly Resources _res;
        private readonly ImageAttributes _dim = new ImageAttributes();
        private readonly TipBox _tip;
        public KeyBindings Keys = new KeyBindings();
        public ServerPanel Servers;                 // null 이면 서버 선택 칸을 그리지 않는다(데모)
        public int HoverServer = -1;
        public int HoverSkillCard = -1, HoverSkill = -1;        // 마우스가 올라간 영웅 카드의 스킬 아이콘(툴팁)
        public const int MaxServerRows = 6;

        private string TipText(int i)
        {
            string hh = KeyBindings.KeyName(Keys.Get(BindAction.HeroSelect)), b = KeyBindings.KeyName(Keys.Get(BindAction.SelectBoss));
            switch (i % TipCount)
            {
                case 0: return "좌클릭으로 이동하고 몬스터를 누르면 쫓아가서 공격합니다";
                case 1: return KeyBindings.KeyName(Keys.Get(BindAction.Skill1)) + "~" + KeyBindings.KeyName(Keys.Get(BindAction.Skill9)) + " 키로 영웅 스킬을 쓰고, 체력 구슬 옆 단추로 자동 전투를 켤 수 있습니다";
                case 2: return "게임 중 " + hh + " 키로 언제든 다른 영웅으로 다시 접속할 수 있습니다";
                case 3: return b + " 키는 가장 가까운 보스에게 몬스터를 무시하고 돌진합니다 (다른 키나 클릭으로 멈춤)";
                case 4: return "스킬 칸에 마우스를 올리면 사거리·재사용 시간·피해 설명이 나옵니다. 키는 오른쪽 위 환경설정 단추에서 바꿀 수 있습니다";
                case 5: return "배경의 숲길에서 대나무를 먹거나 뒹굴며 노는 아기 판다들을 찾아보세요";
                default: return "영웅 선택 화면에서 영웅을 끌어 돌리면 360도로 둘러볼 수 있습니다";
            }
        }

        public StartScreen(Resources res)
        {
            _res = res;
            _tip = new TipBox(res);
            ColorMatrix m = new ColorMatrix(new float[][] {
                new float[] { 0.82f, 0, 0, 0, 0 }, new float[] { 0, 0.82f, 0, 0, 0 }, new float[] { 0, 0, 0.86f, 0, 0 },
                new float[] { 0, 0, 0, 0.92f, 0 }, new float[] { 0, 0, 0, 0, 1 } });
            GfxAttr.SetColorMatrix(_dim, m);
        }

        public void Dispose() { _dim.Dispose(); foreach (Bitmap b in _cardDim.Values) b.Dispose(); _cardDim.Clear(); }

        // ------------------------------------------------------------------ 판정 영역

        private const float CardGap = 16f;

        /// <summary>3D 숲이 켜져 있으면 왼쪽 일부를 비워 고른 영웅이 숲 길에 서 있게 한다(카드, 시작 버튼, 서버 칸은 나머지 오른쪽 영역에 놓는다). 숲이 없으면 0.</summary>
        public static float Inset(int w)
        {
            if (!ForestBackdrop.Enabled || !ForestBackdrop.IsReady || w < 900) return 0f;
            return Math.Min(w * 0.30f, 440f);
        }

        private static float CardW(int w, int n) { return Math.Max(120f, Math.Min(230f, (w - 80f - (n - 1) * CardGap) / Math.Max(1, n))); }
        private static float CardH(int h) { return Math.Max(270f, Math.Min(420f, h * 0.56f)); }
        private static float CardTop(int h) { return Math.Max(90f, h * 0.22f); }

        /// <summary>영웅 카드 i 의 화면 영역.</summary>
        public static RectangleF CardRect(int w, int h, int n, int i)
        {
            float ox = Inset(w), aw = w - ox;
            float cw = CardW((int)aw, n), total = n * cw + (n - 1) * CardGap;
            return new RectangleF(ox + (aw - total) / 2f + i * (cw + CardGap), CardTop(h), cw, CardH(h));
        }

        private const float StartShiftLeft = 100f;

        /// <summary>"게임 시작" 버튼 영역.</summary>
        public static RectangleF StartRect(int w, int h)
        {
            float y = Math.Min(h - 96f, CardTop(h) + CardH(h) + 28f);
            float ox = Inset(w);
            float x = Math.Max(ox + 8f, ox + (w - ox - 240f) / 2f - StartShiftLeft);       // 가운데에서 왼쪽으로 StartShiftLeft 만큼 옮긴다(서버 칸과 맵 칸도 이 버튼을 따라간다)
            return new RectangleF(x, y, 240f, 50f);
        }

        /// <summary>맵(존) 선택 칸 i: "게임 시작" 버튼 오른쪽에 나란히 놓는다.</summary>
        public static RectangleF ZoneRect(int w, int h, int i)
        {
            RectangleF b = StartRect(w, h);
            float x0 = Math.Max(b.Right + 4f, Math.Min(b.Right + 28f, w - 8f - (6 * 78f - 6f)));
            int perRow = Math.Max(2, Math.Min(6, (int)((w - 8f - x0 + 6f) / 78f)));        // 창이 좁으면 줄을 바꾼다
            int row = i / perRow, col = i % perRow;
            return new RectangleF(x0 + col * 78f, b.Y - 4f + row * 36f, 72f, 32f);
        }

        /// <summary>서버 선택 칸 i: "게임 시작" 버튼 왼쪽에 세로로 놓는다.</summary>
        public static RectangleF ServerRect(int w, int h, int i)
        {
            RectangleF b = StartRect(w, h);
            float wd = Math.Max(120f, Math.Min(214f, b.X - 30f - 8f));        // 좁은 창에서는 칸이 시작 버튼을 침범하지 않게 줄인다
            return new RectangleF(Math.Max(8f, b.X - 30f - wd), b.Y - 4f + i * 34f, wd, 30f);
        }

        /// <summary>화면 아래로 넘치지 않고 그릴 수 있는 서버 칸 수(1..MaxServerRows). 낮은 창에서는 줄어든다.</summary>
        public static int ServerRows(int w, int h)
        {
            RectangleF b = StartRect(w, h);
            int rows = (int)((h - (b.Y - 4f) - 8f) / 34f);
            return Math.Max(1, Math.Min(MaxServerRows, rows));
        }

        /// <summary>(x,y) 아래의 서버 칸 번호, 없으면 -1.</summary>
        public static int ServerAt(int w, int h, int count, float x, float y)
        {
            for (int i = 0; i < Math.Min(ServerRows(w, h), count); ++i) if (ServerRect(w, h, i).Contains(x, y)) return i;
            return -1;
        }

        /// <summary>영웅 카드의 스킬 아이콘 k (n 개 중). 카드 맨 아래 줄에 가운데 정렬해서 놓는다.</summary>
        public static RectangleF SkillIconRect(int w, int h, int cards, int card, int k, int n)
        {
            RectangleF rc = CardRect(w, h, cards, card);
            float size = Math.Min(30f, (rc.Width - 16f - (n - 1) * 4f) / Math.Max(1, n));
            float total = n * size + (n - 1) * 4f;
            return new RectangleF(rc.X + (rc.Width - total) / 2f + k * (size + 4f), rc.Bottom - size - 8f, size, size);
        }

        public const int MaxCardSkills = 6;

        /// <summary>(x,y) 아래의 영웅 카드 스킬 아이콘. 없으면 false.</summary>
        public static bool SkillIconAt(int w, int h, GameData d, float x, float y, out int card, out int k)
        {
            List<uint> ids = d.HeroIds();
            for (int c = 0; c < ids.Count; ++c)
            {
                int n = Math.Min(MaxCardSkills, d.SkillsOf(ids[c]).Count);
                for (int i = 0; i < n; ++i)
                    if (SkillIconRect(w, h, ids.Count, c, i, n).Contains(x, y)) { card = c; k = i; return true; }
            }
            card = -1; k = -1; return false;
        }

        /// <summary>(x,y) 아래의 맵 칸 번호, 없으면 -1.</summary>
        public static int ZoneAt(int w, int h, float x, float y)
        {
            for (int i = 0; i < ZoneTheme.Zones.Length; ++i) if (ZoneRect(w, h, i).Contains(x, y)) return i;
            return -1;
        }

        /// <summary>(x,y) 아래의 카드 번호, 없으면 -1.</summary>
        public static int CardAt(int w, int h, int n, float x, float y)
        {
            for (int i = 0; i < n; ++i) if (CardRect(w, h, n, i).Contains(x, y)) return i;
            return -1;
        }

        // ------------------------------------------------------------------ 공통

        private bool _forestDrawn;
        private bool _loadingScreen;            // 지금 그리는 화면이 로딩 화면인가(숲 GL 초기화를 미룬다)
        private static uint _bigHero;           // 이번 그리기에서 숲 위에 얹을 3D 영웅(0 없음)

        private void Background(IGfx g, int w, int h, int dark)
        {
            _forestDrawn = false;
            // 배경 우선순위: 3D 숲(OpenGL) > Assets/backdrop 이미지 > 초록 그라데이션. 숲을 만드는 동안(Pending)과 GL 을 못 쓸 때(Unavailable)는 다음 것으로 넘어간다.
            // 로딩 화면에서는 숲이 아직 준비 안 됐으면 여기서 GL 을 초기화하지 않는다(그 프레임이 길어져 로딩바가 안 보인다). 준비는 로딩 단계에서 따로 한다.
            ForestResult fr = (_loadingScreen && !ForestBackdrop.IsReady) ? ForestResult.Pending : ForestBackdrop.Draw(g, w, h);
            if (fr == ForestResult.Drawn) { g.FillRectangle(_res.Brush(Math.Max(8, dark - 90), 4, 10, 6), 0, 0, w, h); _forestDrawn = true; }
            else if (Backdrop.Draw(g, w, h)) g.FillRectangle(_res.Brush(dark, 4, 10, 6), 0, 0, w, h);
            else
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, 0, w, h + 1), Color.FromArgb(22, 54, 34), Color.FromArgb(6, 14, 10), LinearGradientMode.Vertical))
                    g.FillRectangle(b, 0, 0, w, h);
            }
        }

        /// <summary>계정 로그인/캐릭터 선택 화면의 배경(3D 숲 + 제목). 월드와 HUD 는 존에 들어간 뒤에만 그린다.</summary>
        public void DrawAccountBackdrop(IGfx g, int w, int h)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Background(g, w, h, 90);
            long now = Environment.TickCount64;
            LoadingShade(g, w, h);
            LoadingMotes(g, w, h, now);
            LogoGlow(g, w, h, 1f, now);
            Title(g, w, h);
            LogoRule(g, w, h, 1f);
        }

        private void Title(IGfx g, int w, int h) { Title(g, w, h, 1f, 0f); }

        /// <summary>제목과 부제. alpha 로 페이드, dy 로 위아래 이동(로딩 화면 입장 연출).</summary>
        private void Title(IGfx g, int w, int h, float alpha, float dy)
        {
            if (alpha < 0.01f) return;
            RectangleF r = new RectangleF(0, Math.Max(14f, h * 0.05f) + dy, w, 50);
            _res.OutlinedText(g, "GAME VIEWER", _res.Huge, Color.FromArgb((int)(255 * alpha), 255, 235, 150), w / 2f, r.Y, TitleFmt(w));
            g.DrawString("MMORPG 필드 전투 뷰어", _res.Normal, _res.Brush(Color.FromArgb((int)(210 * alpha), 225, 235, 215)), new RectangleF(0, r.Y + 42, w, 22), _res.Center);
        }

        /// <summary>3D 숲을 쓰지 못할 때(사용 안 함/오류) 원인을 화면 왼쪽 아래에 작게 적는다. 정상이면 아무것도 그리지 않는다.</summary>
        private void ForestNote(IGfx g, int w, int h)
        {
            string st = ForestBackdrop.Status;
            if (!ForestBackdrop.Enabled || ForestBackdrop.IsReady || st == null || !st.StartsWith("사용 안 함", StringComparison.Ordinal)) return;
            g.DrawString("3D 숲 " + st + " (ForestGL.log)", _res.Small, _res.Brush(Color.FromArgb(220, 255, 190, 150)), 10, h - 22);
        }

        private StringFormat _titleFmt;
        private StringFormat TitleFmt(int w)
        {
            if (_titleFmt == null) { _titleFmt = new StringFormat(); _titleFmt.Alignment = StringAlignment.Center; }
            return _titleFmt;
        }

        // ------------------------------------------------------------------ 로딩

        private long _loadStart = -1, _loadLast = -1;        // 이번 로딩 화면이 처음 그려진 시각(입장 연출용)과 마지막으로 그려진 시각
        private const int TipCount = 7;

        private static float Ease(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }
        private static Color Lerp(Color a, Color b, float t) { t = Math.Max(0f, Math.Min(1f, t)); return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

        /// <summary>양 끝이 반원인 알약 모양 길(채우기/테두리/클립용). 호출한 쪽이 닫는다.</summary>
        private static GraphicsPath Pill(float x, float y, float w, float h)
        {
            GraphicsPath p = new GraphicsPath();
            float r = Math.Min(h, w) / 2f;
            if (r < 0.5f) { p.AddRectangle(new RectangleF(x, y, Math.Max(1f, w), Math.Max(1f, h))); return p; }
            p.AddArc(x, y, 2 * r, 2 * r, 90f, 180f);
            p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270f, 180f);
            p.CloseFigure();
            return p;
        }

        /// <summary>로딩 화면. shown 은 화면에 보이는 진행률(0..1), label 은 지금 읽는 것.</summary>
        public void DrawLoading(IGfx g, int w, int h, float shown, string label, long now)
        {
            shown = Math.Max(0f, Math.Min(1f, shown));
            if (_loadStart < 0 || now - _loadLast > 1500) _loadStart = now;            // 한동안 안 그렸다면 새 로딩: 입장 연출을 처음부터
            _loadLast = now;
            float age = (now - _loadStart) / 1000f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            _loadingScreen = true;
            Background(g, w, h, 90);
            _loadingScreen = false;
            LoadingShade(g, w, h);
            LoadingMotes(g, w, h, now);

            float ta = Ease((age - 0.15f) / 0.9f);                                       // 제목은 살짝 늦게, 위에서 내려오며 나타난다
            LogoGlow(g, w, h, ta, now);
            Title(g, w, h, ta, (1f - ta) * -16f);
            LogoRule(g, w, h, ta);
            ForestNote(g, w, h);

            float bw = Math.Min(640f, w - 120f), bh = 14f, x = (w - bw) / 2f, y = h * 0.62f;
            float ba = Ease((age - 0.35f) / 0.7f);                                       // 막대와 안내도 따라서 나타난다
            LoadingBar(g, x, y + (1f - ba) * 14f, bw, bh, shown, label, now, ba);
            LoadingTip(g, w, y + 44f + (1f - ba) * 14f, now, ba);
            LoadingCredit(g, w, h, ba);

            float black = 1f - Ease(age / 0.8f);                                         // 검은 화면에서 서서히 밝아진다
            if (black > 0.01f) g.FillRectangle(_res.Brush((int)(255 * black), 0, 0, 0), 0, 0, w, h);
        }

        /// <summary>위아래를 어둡게 눌러 영화처럼 보이게 하고(제목과 막대가 숲 위에서 읽힌다), 양옆도 살짝 어둡게 한다.</summary>
        private void LoadingShade(IGfx g, int w, int h)
        {
            float th = h * 0.30f, bh = h * 0.38f, sw = w * 0.16f;
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, 0, w, th), Color.FromArgb(85, 3, 8, 5), Color.FromArgb(0, 3, 8, 5), LinearGradientMode.Vertical)) g.FillRectangle(b, 0, 0, w, th);
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, h - bh, w, bh + 1), Color.FromArgb(0, 3, 8, 5), Color.FromArgb(105, 3, 8, 5), LinearGradientMode.Vertical)) g.FillRectangle(b, 0, h - bh, w, bh + 1);
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, 0, sw, h), Color.FromArgb(40, 3, 8, 5), Color.FromArgb(0, 3, 8, 5), LinearGradientMode.Horizontal)) g.FillRectangle(b, 0, 0, sw, h);
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(w - sw, 0, sw, h), Color.FromArgb(0, 3, 8, 5), Color.FromArgb(40, 3, 8, 5), LinearGradientMode.Horizontal)) g.FillRectangle(b, w - sw, 0, sw, h);
        }

        /// <summary>떠다니는 반딧불/먼지 빛. 시간의 함수라 상태가 없다.</summary>
        private void LoadingMotes(IGfx g, int w, int h, long now)
        {
            float t = now / 1000f;
            for (int i = 0; i < 40; ++i)
            {
                float x0 = global::Core.Gfx.FNoise.Hash01(i, 1, 41), sp = 0.010f + 0.022f * global::Core.Gfx.FNoise.Hash01(i, 2, 41), ph = global::Core.Gfx.FNoise.Hash01(i, 3, 41) * 6.2832f;
                float rise = global::Core.Gfx.FNoise.Hash01(i, 4, 41) + t * sp; rise -= (float)Math.Floor(rise);
                float px = x0 * w + (float)Math.Sin(t * 0.55f + ph) * 22f, py = h * (1.02f - rise * 1.04f);
                float fade = (float)Math.Sin(rise * Math.PI);                                   // 아래/위 끝에서 사라진다
                float tw = 0.55f + 0.45f * (float)Math.Sin(t * (1.4f + global::Core.Gfx.FNoise.Hash01(i, 5, 41)) + ph);
                float a = fade * tw, r = 1.3f + 2.2f * global::Core.Gfx.FNoise.Hash01(i, 6, 41);
                if (a < 0.03f) continue;
                g.FillEllipse(_res.Brush((int)(a * 38), 255, 236, 170), px - r * 3f, py - r * 3f, r * 6f, r * 6f);
                g.FillEllipse(_res.Brush((int)(a * 200), 255, 244, 200), px - r, py - r, r * 2f, r * 2f);
            }
        }

        /// <summary>제목 뒤의 은은한 금빛 번짐(천천히 숨 쉰다).</summary>
        private void LogoGlow(IGfx g, int w, int h, float alpha, long now)
        {
            float cy = Math.Max(14f, h * 0.05f) + 30f, br = 0.85f + 0.15f * (float)Math.Sin(now / 900.0);
            for (int k = 0; k < 4; ++k)
            {
                float rx = 150f + k * 70f, ry = 26f + k * 16f;
                g.FillEllipse(_res.Brush((int)((20 - k * 4) * alpha * br), 255, 220, 120), w / 2f - rx, cy - ry, rx * 2f, ry * 2f);
            }
        }

        /// <summary>부제 아래의 장식선: 가운데 마름모, 양쪽으로 옅어지는 금색 줄.</summary>
        private void LogoRule(IGfx g, int w, int h, float alpha)
        {
            float cy = Math.Max(14f, h * 0.05f) + 74f, cx = w / 2f, len = Math.Min(220f, w * 0.22f) * alpha;
            if (len < 4f) return;
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(cx - 12f - len, cy, len, 1.6f), Color.FromArgb(0, 255, 220, 130), Color.FromArgb((int)(210 * alpha), 255, 220, 130), LinearGradientMode.Horizontal)) g.FillRectangle(b, cx - 12f - len, cy, len, 1.6f);
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(cx + 12f, cy, len, 1.6f), Color.FromArgb((int)(210 * alpha), 255, 220, 130), Color.FromArgb(0, 255, 220, 130), LinearGradientMode.Horizontal)) g.FillRectangle(b, cx + 12f, cy, len, 1.6f);
            g.FillPolygon(_res.Brush((int)(240 * alpha), 255, 226, 140), new PointF[] { new PointF(cx, cy - 4.2f), new PointF(cx + 5f, cy + 0.8f), new PointF(cx, cy + 5.8f), new PointF(cx - 5f, cy + 0.8f) });
        }

        /// <summary>유리 틀 안의 알약 막대: 진행할수록 초록에서 금빛으로, 윗면 광택, 지나가는 빛줄기, 끝의 번쩍임, 25% 눈금.</summary>
        private void LoadingBar(IGfx g, float x, float y, float bw, float bh, float shown, string label, long now, float alpha)
        {
            string txt = label.Length > 0 ? "불러오는 중 - " + label : (shown >= 1f ? "준비 완료" : "불러오는 중");
            if (shown < 1f) txt += new string('.', (int)((now / 380) % 4));
            g.DrawString(txt, _res.Normal, _res.Brush((int)(240 * alpha), 235, 240, 235), x + 4f, y - 36f);
            g.DrawString((int)(shown * 100f) + "%", _res.Big, _res.Brush((int)(255 * alpha), 255, 232, 140), new RectangleF(x, y - 42f, bw - 2f, 28f), RightFmt());

            float pulse = shown >= 1f ? 0.5f + 0.5f * (float)Math.Sin(now / 260.0) : 0f;
            using (GraphicsPath frame = Pill(x - 6f, y - 6f, bw + 12f, bh + 12f))
            {
                g.FillPath(_res.Brush((int)(150 * alpha), 6, 12, 9), frame);
                g.DrawPath(_res.Pen((int)((150 + 80 * pulse) * alpha), 235, 205, 120, 1.4f), frame);
            }
            using (GraphicsPath track = Pill(x, y, bw, bh))
            {
                using (LinearGradientBrush tb = GfxBrush.Linear(new RectangleF(x, y, bw, bh + 1f), Color.FromArgb((int)(235 * alpha), 4, 9, 6), Color.FromArgb((int)(235 * alpha), 26, 40, 30), LinearGradientMode.Vertical)) g.FillPath(tb, track);
                float fw = bw * shown;
                if (fw >= 2f)
                {
                    GfxState old = g.Save();
                    g.SetClip(track, CombineMode.Replace);
                    Color tip = Lerp(Color.FromArgb(110, 215, 120), Color.FromArgb(255, 214, 100), shown);
                    using (LinearGradientBrush fb = GfxBrush.Linear(new RectangleF(x, y, Math.Max(2f, fw), bh), Color.FromArgb((int)(255 * alpha), 46, 140, 84), Color.FromArgb((int)(255 * alpha), tip.R, tip.G, tip.B), LinearGradientMode.Horizontal)) g.FillRectangle(fb, x, y, fw, bh);
                    using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(x, y, Math.Max(2f, fw), bh * 0.55f + 1f), Color.FromArgb((int)(120 * alpha), 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical)) g.FillRectangle(gl, x, y, fw, bh * 0.55f);
                    g.FillRectangle(_res.Brush((int)(70 * alpha), 0, 20, 10), x, y + bh - 3f, fw, 3f);
                    float sx = x + (float)((now % 1500) / 1500.0) * (fw + 90f) - 60f;
                    using (LinearGradientBrush s1 = GfxBrush.Linear(new RectangleF(sx, y, 22f, bh), Color.FromArgb(0, 255, 255, 255), Color.FromArgb((int)(90 * alpha), 255, 255, 255), LinearGradientMode.Horizontal)) g.FillRectangle(s1, sx, y, 22f, bh);
                    using (LinearGradientBrush s2 = GfxBrush.Linear(new RectangleF(sx + 22f, y, 22f, bh), Color.FromArgb((int)(90 * alpha), 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Horizontal)) g.FillRectangle(s2, sx + 22f, y, 22f, bh);
                    g.Restore(old);
                    if (shown < 1f)                                                              // 막대 끝의 번쩍임
                    {
                        float cx = x + fw, cy = y + bh / 2f;
                        g.FillEllipse(_res.Brush((int)(34 * alpha), 255, 244, 190), cx - 20f, cy - 20f, 40f, 40f);
                        g.FillEllipse(_res.Brush((int)(70 * alpha), 255, 244, 190), cx - 11f, cy - 11f, 22f, 22f);
                        g.FillEllipse(_res.Brush((int)(210 * alpha), 255, 250, 220), cx - 4f, cy - 4f, 8f, 8f);
                    }
                }
            }
            for (int k = 1; k < 4; ++k) g.FillRectangle(_res.Brush((int)(70 * alpha), 0, 0, 0), x + bw * k / 4f - 0.5f, y + 2f, 1.2f, bh - 4f);
        }

        /// <summary>막대 아래의 안내 한 줄: 금색 TIP 표시와 서서히 바뀌는 문구.</summary>
        private void LoadingTip(IGfx g, int w, float y, long now, float alpha)
        {
            int idx = (int)((now / 3500) % TipCount); float ph = (now % 3500) / 3500f;
            float fa = Math.Min(1f, Math.Min(ph * 5f, (1f - ph) * 5f)) * alpha;
            string tip = TipText(idx);
            float tw = g.MeasureString(tip, _res.Small).Width, cw = Math.Min(w - 60f, Math.Max(380f, tw + 96f)), cx = (w - cw) / 2f, ch = 28f;
            using (GraphicsPath card = Pill(cx, y, cw, ch))
            {
                g.FillPath(_res.Brush((int)(100 * alpha), 4, 10, 7), card);
                g.DrawPath(_res.Pen((int)(60 * alpha), 220, 230, 210, 1f), card);
            }
            using (GraphicsPath badge = Pill(cx + 6f, y + 5f, 38f, ch - 10f)) g.FillPath(_res.Brush((int)(235 * alpha), 245, 205, 100), badge);
            g.DrawString("TIP", _res.Small, _res.Brush((int)(255 * alpha), 40, 28, 8), new RectangleF(cx + 6f, y + 5f, 38f, ch - 10f), _res.Center);
            g.DrawString(tip, _res.Small, _res.Brush((int)(235 * fa), 214, 228, 212), new RectangleF(cx + 50f, y, cw - 56f, ch), _res.Center);
        }

        /// <summary>화면 맨 아래의 작은 출처 표기(대나무 판다 모델은 CC-BY 라 화면에서 밝혀야 한다).</summary>
        private void LoadingCredit(IGfx g, int w, int h, float alpha)
        {
            g.DrawString("Panda models: \"Cute cartoon panda with bamboo\" by Tetsuya19217113 (CC BY 4.0), \"Cute Panda\" by kenchoo, pet gait after \"TZ_Panda\" by niktonigde (CC BY 4.0), \"Bamboo\" by 1-3D.com (CC BY-SA 4.0) - Sketchfab", _res.Small, _res.Brush((int)(120 * alpha), 200, 215, 200), new RectangleF(0, h - 26f, w, 18f), _res.Center);
        }

        private StringFormat _rightFmt;
        private StringFormat RightFmt()
        {
            if (_rightFmt == null) { _rightFmt = new StringFormat(); _rightFmt.Alignment = StringAlignment.Far; }
            return _rightFmt;
        }

        // ------------------------------------------------------------------ 영웅 선택

        /// <summary>선택된 영웅을 이번 그리기의 3D 숲 위에 세우도록 부탁해 둔다(Background 보다 먼저). 영웅 템플릿 1~4 = 전사/궁수/마법사/창기사, 그 밖은 영웅 없이 숲만 보인다.</summary>
        private static void RequestHero(List<uint> ids, int sel, int w)
        {
            _bigHero = 0;
            float ox = Inset(w);
            if (ox <= 0f || ids.Count == 0) return;
            uint id = ids[Math.Max(0, Math.Min(ids.Count - 1, sel))];
            if (id < 1 || id > 4) return;
            ModelSpec spec = MonsterModels.Get(false, id);
            bool body3d = spec != null && MonsterGl.Usable;                        // glTF 영웅을 쓸 수 있으면 처음부터 절차적 몸은 빼고 마법진만(읽는 동안은 빈 숲)
            if (spec != null) { _bigHero = id; _bigHeroSeen = true; }
            ForestBackdrop.ShowHero((int)id - 1, (ox * 0.5f) / Math.Max(1, w) * 2f - 1f, body3d);
        }

        // ------------------------------------------------------------------ 왼쪽 영웅 회전 (마우스로 끌면 360도)

        private const float DragRadPerPx = (float)(2 * Math.PI) / 540f;       // 540px 끌면 한 바퀴
        private float _heroYaw; private bool _heroDrag; private int _heroDragX;
        public bool HeroDragging { get { return _heroDrag; } }

        /// <summary>왼쪽 영웅이 서 있는 자리(숲이 비워 둔 왼쪽 띠)인지. 3D 영웅이 보일 때만 true.</summary>
        public static bool HeroViewHit(int w, int h, float x, float y)
        {
            float ox = Inset(w);
            return ox > 0f && x >= 0f && x < ox && y > h * 0.05f && y < h * 0.98f && _bigHeroSeen;
        }
        private static bool _bigHeroSeen;      // 3D 영웅이 한 번이라도 그려졌는지(그리는 사이 잠깐 비는 일 없이 판정하려고 따로 둔다)
        /// <summary>마우스 휠로도 돌린다(한 칸 = 15도).</summary>
        public void RotateHero(int wheelDelta) { _heroYaw += (wheelDelta / 120f) * (float)(Math.PI / 12.0); }
        public void BeginHeroDrag(int x) { _heroDrag = true; _heroDragX = x; }
        public void HeroDrag(int x) { if (!_heroDrag) return; _heroYaw += (x - _heroDragX) * DragRadPerPx; _heroDragX = x; }
        public void EndHeroDrag() { _heroDrag = false; }

        private readonly Dictionary<uint, Entity> _bigEnt = new Dictionary<uint, Entity>();
        private long _bigNext; private uint _bigLast;

        /// <summary>숲 길에 선 자리(마법진 한가운데)에 glTF 영웅을 얹는다. 크기와 발 위치는 숲 카메라 투영에서 얻고, 5초 남짓마다 공격 동작(마법진 충격 고리와 같은 박자)을 한다.</summary>
        private void DrawBigHero(IGfx g, int w, int h, long now)
        {
            if (_bigHero == 0 || !_forestDrawn) return;
            uint id = _bigHero;
            AssetSet s = AssetSprites.Find(false, id); ModelSpec spec = MonsterModels.Get(false, id);
            float fx, fy, hy;
            if (s == null || spec == null || !ForestBackdrop.HeroScreen(out fx, out fy, out hy)) return;
            Entity e;
            if (!_bigEnt.TryGetValue(id, out e)) { e = new Entity(); e.Id = 0xF1000000UL + id; e.TemplateId = id; e.Type = (byte)EntityType.Player; _bigEnt[id] = e; }
            if (_bigLast != id) { _bigLast = id; _heroYaw = 0f; _bigNext = now + (long)(HeroShowcase.AtkStart * 1000f); }
            if (now >= _bigNext) { e.AttackAnimMs = now; _bigNext = now + (long)(HeroShowcase.Period * 1000f); }          // 마법진 충격 고리와 같은 박자로 한 바퀴마다 한 번
            float ya = 0.25f + _heroYaw; e.FaceX = (float)Math.Sin(ya); e.FaceY = (float)Math.Cos(ya);                                                                                         // 카메라를 거의 정면으로 바라본다
            float hPx = (fy - hy) * h;                                                                                              // 모델 키 3 단위가 화면에서 차지하는 높이(px)
            if (hPx < 40f) return;
            float H = Math.Max(0.5f, s.Look.H);
            double ppu = hPx * 1.4 / H;                                                                                           // 영웅마다 키가 달라도(2.8~3.6) 화면에서 같은 높이로 맞춘다(머리가 잘리지 않게 위에 여유)
            g.FillEllipse(_res.Brush(60, 0, 0, 0), fx * w - hPx * 0.2f, fy * h - hPx * 0.035f, hPx * 0.4f, hPx * 0.07f);          // 발 밑 그림자
            Bitmap bmp = MonsterGl.Frame(e, spec, H, ppu, now, false);
            if (bmp == null) return;
            float cw = MonsterCamera.CellWorld(H) * (float)ppu;
            InterpolationMode im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.NearestNeighbor;
            // 비트맵 크기 그대로(늘이거나 줄이지 않고) 정수 좌표에 그린다: 소수 좌표/배율이 있으면 GDI+ 가 픽셀마다 보간하는 느린 길로 간다.
            // 그림 칸은 필요한 크기보다 최대 15px 크게 잡혀 있어 화면에서 거의 차이가 없다.
            g.DrawImage(bmp, new Rectangle((int)Math.Round(fx * w - bmp.Width / 2f), (int)Math.Round(fy * h - bmp.Height * MonsterCamera.FootRowFrac), bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = im;
        }

        /// <summary>영웅 선택 화면. sel 은 선택된 카드, hover 는 마우스가 올라간 카드(-1 없음), target 은 접속 대상 설명.</summary>
        public void DrawSelect(IGfx g, int w, int h, GameData data, int sel, int hover, string target, long now) { DrawSelect(g, w, h, data, sel, hover, target, now, uint.MaxValue); }

        /// <summary>zoneId 가 uint.MaxValue(존 없음)가 아니면 시작 버튼 옆에 맵 선택 칸을 그린다. hover: -2 시작 버튼, -3-i 맵 칸 i.</summary>
        public void DrawSelect(IGfx g, int w, int h, GameData data, int sel, int hover, string target, long now, uint zoneId)
        {
            List<uint> ids = data.HeroIds();
            ComputeMaxes(data, ids);
            RequestHero(ids, sel, w);
            Background(g, w, h, 130);
            DrawBigHero(g, w, h, now);
            Title(g, w, h);
            ForestNote(g, w, h);
            if (ids.Count == 0)
            {
                g.DrawString("GameData 에 Hero 시트가 없어 서버 기본 영웅으로 시작합니다", _res.Normal, _res.Brush(Color.FromArgb(255, 200, 170)), new RectangleF(0, h * 0.4f, w, 24), _res.Center);
            }
            else
            {
                g.DrawString("영웅을 선택하세요", _res.Big, _res.Brush(Color.FromArgb(240, 245, 235)), new RectangleF(Inset(w), CardTop(h) - 38, w - Inset(w), 30), _res.Center);
                sel = Math.Max(0, Math.Min(ids.Count - 1, sel));
                for (int i = 0; i < ids.Count; ++i) DrawCard(g, w, h, data, ids, i, i == sel, i == hover, now);
            }
            RectangleF b = StartRect(w, h);
            bool hot = hover == -2;
            using (LinearGradientBrush br = GfxBrush.Linear(b, hot ? Color.FromArgb(150, 235, 130) : Color.FromArgb(110, 200, 100), hot ? Color.FromArgb(70, 170, 90) : Color.FromArgb(50, 140, 70), LinearGradientMode.Vertical))
                g.FillRectangle(br, b.X, b.Y, b.Width, b.Height);
            g.DrawRectangle(_res.Pen(230, 230, 255, 200, 1.6f), b.X, b.Y, b.Width, b.Height);
            g.DrawString("게임 시작", _res.Big, _res.Brush(Color.FromArgb(14, 30, 16)), b, _res.Center);
            if (Servers != null && Servers.List.Count > 0) DrawServers(g, w, h, now);
            if (zoneId != uint.MaxValue)
            {
                RectangleF z0 = ZoneRect(w, h, 0);
                g.DrawString("맵 (Tab)", _res.Small, _res.Brush(Color.FromArgb(200, 215, 200)), z0.X, z0.Y - 20);
                for (int i = 0; i < ZoneTheme.Zones.Length; ++i)
                {
                    uint id = ZoneTheme.Zones[i];
                    RectangleF zr = ZoneRect(w, h, i);
                    bool on = id == zoneId, zh = hover == -3 - i;
                    Color c1, c2;
                    switch (ZoneTheme.For(id))
                    {
                        case MapKind.Desert: c1 = Color.FromArgb(232, 190, 110); c2 = Color.FromArgb(170, 112, 56); break;
                        case MapKind.Snow: c1 = Color.FromArgb(236, 246, 255); c2 = Color.FromArgb(120, 164, 214); break;
                        case MapKind.Volcano: c1 = Color.FromArgb(255, 150, 60); c2 = Color.FromArgb(150, 36, 20); break;
                        case MapKind.Swamp: c1 = Color.FromArgb(150, 176, 90); c2 = Color.FromArgb(50, 80, 56); break;
                        case MapKind.Ruins: c1 = Color.FromArgb(214, 208, 192); c2 = Color.FromArgb(110, 104, 94); break;
                        case MapKind.Coast: c1 = Color.FromArgb(120, 226, 224); c2 = Color.FromArgb(220, 190, 130); break;
                        case MapKind.Crystal: c1 = Color.FromArgb(150, 130, 255); c2 = Color.FromArgb(40, 30, 90); break;
                        case MapKind.Sky: c1 = Color.FromArgb(255, 250, 220); c2 = Color.FromArgb(170, 200, 246); break;
                        case MapKind.Dark: c1 = Color.FromArgb(170, 100, 240); c2 = Color.FromArgb(34, 18, 52); break;
                        default: c1 = Color.FromArgb(110, 190, 110); c2 = Color.FromArgb(40, 110, 60); break;
                    }
                    using (LinearGradientBrush br = GfxBrush.Linear(zr, on ? c1 : Color.FromArgb(60, 70, 64), on ? c2 : Color.FromArgb(26, 32, 28), LinearGradientMode.Vertical))
                        g.FillRectangle(br, zr.X, zr.Y, zr.Width, zr.Height);
                    g.DrawRectangle(_res.Pen(on ? 255 : (zh ? 190 : 110), on ? 255 : 210, on ? 240 : 225, on ? 190 : 200, on ? 2.2f : 1f), zr.X, zr.Y, zr.Width, zr.Height);
                    g.DrawString(id + "  " + ZoneTheme.NameOf(id), _res.Bold, _res.Brush(on ? Color.FromArgb(24, 20, 10) : Color.FromArgb(215, 225, 215)), zr, _res.Center);
                }
            }
            float hintLeft = Servers != null && Servers.List.Count > 0 ? ServerRect(w, h, 0).Right + 8f : 0f;       // 서버 칸 오른쪽에서 가운데 정렬
            g.DrawString("← → / 1~9 선택     Enter 또는 더블클릭: 시작" + (Servers != null && Servers.List.Count > 1 ? "     S: 서버 바꾸기" : ""), _res.Small, _res.Brush(Color.FromArgb(215, 225, 215)), new RectangleF(hintLeft, Math.Max(h - 50f, b.Bottom + 6f), w - hintLeft, 18), _res.Center);
            g.DrawString(target, _res.Small, _res.Brush(Color.FromArgb(170, 190, 170)), new RectangleF(0, h - 24, w, 18), _res.Center);
            if (HoverSkillCard >= 0 && HoverSkillCard < ids.Count)
            {
                List<uint> sk = data.SkillsOf(ids[HoverSkillCard]);
                int n = Math.Min(MaxCardSkills, sk.Count);
                SkillRow row = HoverSkill >= 0 && HoverSkill < n ? data.Skill(sk[HoverSkill]) : null;
                if (row != null)
                {
                    RectangleF ir = SkillIconRect(w, h, ids.Count, HoverSkillCard, HoverSkill, n);
                    _tip.Draw(g, SkillTip.Build(data, row, ""), ir.X + ir.Width / 2f, ir.Y - 6f, w, h, true);
                }
            }
        }

        private int _mxHp = 1, _mxAtk = 1, _mxDef = 1; private double _mxRange = 1;
        private StringFormat _wrapFmt;
        private StringFormat WrapFmt() { if (_wrapFmt == null) _wrapFmt = new StringFormat(); return _wrapFmt; }
        private StringFormat _clipFmt;
        private StringFormat ClipFmt()
        {
            if (_clipFmt == null) { _clipFmt = new StringFormat(); _clipFmt.Trimming = StringTrimming.EllipsisCharacter; _clipFmt.FormatFlags = StringFormatFlags.NoWrap; }
            return _clipFmt;
        }

        private void ComputeMaxes(GameData data, List<uint> ids)
        {
            _mxHp = 1; _mxAtk = 1; _mxDef = 1; _mxRange = 1;
            for (int i = 0; i < ids.Count; ++i)
            {
                HeroRow r = data.Hero(ids[i]);
                _mxHp = Math.Max(_mxHp, r.MaxHp); _mxAtk = Math.Max(_mxAtk, r.Attack); _mxDef = Math.Max(_mxDef, r.Defense); _mxRange = Math.Max(_mxRange, r.AttackRange);
            }
        }

        /// <summary>능력치 한 줄: 이름 / 영웅들 중 가장 높은 값을 100% 로 한 막대 / 값.</summary>
        private void StatBar(IGfx g, float x, float y, float w, string label, string value, float ratio, Color c)
        {
            g.DrawString(label, _res.Small, _res.Brush(Color.FromArgb(190, 205, 192)), x, y);
            float bx = x + 34f, bw = w - 34f - 44f;
            g.FillRectangle(_res.Brush(160, 6, 10, 8), bx, y + 4f, bw, 7f);
            g.FillRectangle(_res.Brush(c), bx, y + 4f, bw * Math.Max(0.04f, Math.Min(1f, ratio)), 7f);
            g.FillRectangle(_res.Brush(70, 255, 255, 255), bx, y + 4f, bw * Math.Max(0.04f, Math.Min(1f, ratio)), 2f);
            g.DrawString(value, _res.Small, _res.Brush(Color.FromArgb(232, 240, 232)), new RectangleF(x + w - 44f, y, 44f, 16f), RightFmt());
        }

        private void DrawCard(IGfx g, int w, int h, GameData data, List<uint> ids, int i, bool sel, bool hover, long now)
        {
            RectangleF rc = CardRect(w, h, ids.Count, i);
            HeroRow r = data.Hero(ids[i]);
            g.FillRectangle(_res.Brush(sel ? 225 : (hover ? 205 : 180), 12, 20, 15), rc.X, rc.Y, rc.Width, rc.Height);
            if (sel) g.FillRectangle(_res.Brush(60, 120, 190, 130), rc.X, rc.Y, rc.Width, rc.Height);
            g.DrawRectangle(_res.Pen(sel ? 255 : (hover ? 170 : 90), 210, 230, 190, sel ? 2.4f : 1f), rc.X, rc.Y, rc.Width, rc.Height);

            // 그림: 카드 위쪽. 고른/마우스가 올라간 영웅은 걷는 모습으로 움직인다(미리보기).
            RectangleF art = new RectangleF(rc.X + 8, rc.Y + 8, rc.Width - 16, Math.Max(60f, rc.Height - 166f));
            DrawHeroArt(g, ids[i], art, sel || hover, now);

            float ty = art.Bottom + 4f, bx = rc.X + 10f, bw = rc.Width - 20f;
            g.DrawString(r.Name, _res.Big, _res.Brush(Color.FromArgb(255, 245, 210)), new RectangleF(rc.X, ty, rc.Width, 26), _res.Center);
            ty += 28f;
            StatBar(g, bx, ty, bw, "체력", r.MaxHp.ToString(), r.MaxHp / (float)_mxHp, Color.FromArgb(220, 96, 86));
            StatBar(g, bx, ty + 16f, bw, "공격", r.Attack.ToString(), r.Attack / (float)_mxAtk, Color.FromArgb(236, 170, 80));
            StatBar(g, bx, ty + 32f, bw, "방어", r.Defense.ToString(), r.Defense / (float)_mxDef, Color.FromArgb(96, 160, 230));
            StatBar(g, bx, ty + 48f, bw, "사거리", r.AttackRange.ToString("0.#"), (float)(r.AttackRange / _mxRange), Color.FromArgb(140, 214, 120));

            // 스킬 아이콘(마우스를 올리면 설명)
            List<uint> sk = data.SkillsOf(ids[i]);
            int n = Math.Min(MaxCardSkills, sk.Count);
            for (int k = 0; k < n; ++k)
            {
                RectangleF ir = SkillIconRect(w, h, ids.Count, i, k, n);
                bool hot = HoverSkillCard == i && HoverSkill == k;
                Bitmap ico = SkillIcons.Get(sk[k]);
                g.FillRectangle(_res.Brush(220, 20, 24, 30), ir);
                if (ico != null) g.DrawImage(ico, ir.X, ir.Y, ir.Width, ir.Height);
                else g.DrawString(data.SkillName(sk[k]).Substring(0, 1), _res.Bold, _res.Brush(Color.FromArgb(200, 220, 255)), ir, _res.Center);
                g.DrawRectangle(_res.Pen(hot ? 255 : 150, hot ? 255 : 210, hot ? 226 : 190, hot ? 150 : 120, hot ? 2f : 1f), ir.X, ir.Y, ir.Width, ir.Height);
            }
            g.DrawString((i + 1).ToString(), _res.Bold, _res.Brush(Color.FromArgb(200, 230, 230, 200)), rc.X + 8, rc.Y + 4);
        }

        private void DrawServers(IGfx g, int w, int h, long now)
        {
            ServerPanel sp = Servers;
            RectangleF r0 = ServerRect(w, h, 0);
            g.DrawString("서버 (S)", _res.Small, _res.Brush(Color.FromArgb(200, 215, 200)), r0.X, r0.Y - 20);
            int n = Math.Min(ServerRows(w, h), sp.List.Count);
            for (int i = 0; i < n; ++i)
            {
                RectangleF r = ServerRect(w, h, i);
                bool sel = i == sp.Selected, hot = i == HoverServer;
                ProbeResult pr = sp.Probe != null ? sp.Probe.Get(i) : new ProbeResult();
                g.FillRectangle(_res.Brush(sel ? 215 : (hot ? 195 : 165), 12, 20, 15), r);
                if (sel) g.FillRectangle(_res.Brush(55, 120, 190, 130), r);
                g.DrawRectangle(_res.Pen(sel ? 255 : (hot ? 180 : 100), 210, 230, 190, sel ? 2f : 1f), r.X, r.Y, r.Width, r.Height);
                Color dot;
                switch (pr.State)
                {
                    case ProbeState.Online: dot = Color.FromArgb(90, 224, 112); break;
                    case ProbeState.Offline: dot = Color.FromArgb(232, 82, 72); break;
                    case ProbeState.Probing: dot = ((now / 300) & 1) == 0 ? Color.FromArgb(240, 210, 90) : Color.FromArgb(150, 130, 60); break;
                    default: dot = Color.FromArgb(130, 134, 130); break;
                }
                g.FillEllipse(_res.Brush(dot), r.X + 8, r.Y + r.Height / 2f - 5f, 10, 10);
                g.DrawString(sp.List[i].Name, sel ? _res.Bold : _res.Normal, _res.Brush(Color.FromArgb(sel ? 255 : 225, 245, 230, sel ? 190 : 220)), new RectangleF(r.X + 24, r.Y + 6, r.Width - 24 - 74, 20), ClipFmt());
                string st = pr.State == ProbeState.Online ? pr.Ms + "ms " + ServerProbe.Grade(pr.Ms) : (pr.State == ProbeState.Offline ? "접속 불가" : (pr.State == ProbeState.Probing ? "확인 중" : ""));
                Color sc = pr.State == ProbeState.Online ? (pr.Ms < 60 ? Color.FromArgb(150, 235, 160) : (pr.Ms < 150 ? Color.FromArgb(235, 226, 150) : Color.FromArgb(255, 180, 130))) : (pr.State == ProbeState.Offline ? Color.FromArgb(255, 150, 140) : Color.FromArgb(180, 190, 180));
                g.DrawString(st, _res.Small, _res.Brush(sc), new RectangleF(r.X + r.Width - 82, r.Y + 8, 76, 16), RightFmt());
            }
        }

        private readonly Dictionary<uint, Entity> _heroEnt = new Dictionary<uint, Entity>();
        private readonly Dictionary<uint, Bitmap> _cardDim = new Dictionary<uint, Bitmap>();       // 선택 안 된 카드의 어둡게 만든 3D 그림(약 8fps 로 갱신)
        private readonly Dictionary<uint, long> _cardKey = new Dictionary<uint, long>();

        /// <summary>영웅 카드의 3D 모습. 카드마다 가짜 엔티티 하나로 MonsterGl 에 맡긴다(대기 동작, 선택된 카드는 살짝 좌우로 돈다). 모델을 읽는 중이면 false(색 원).</summary>
        private bool Draw3DHero(IGfx g, uint id, AssetSet s, RectangleF art, float footY, bool sel, long now)
        {
            ModelSpec spec = MonsterModels.Get(false, id);
            if (spec == null) return false;
            Entity e;
            if (!_heroEnt.TryGetValue(id, out e)) { e = new Entity(); e.Id = 0xF0000000UL + id; e.TemplateId = id; e.Type = (byte)EntityType.Player; _heroEnt[id] = e; }
            e.FaceX = sel ? 0.55f * (float)Math.Sin(now / 700.0) : 0f; e.FaceY = 1f;
            float h = Math.Max(0.5f, s.Look.H);
            double ppu = (art.Height - 16f) / h;
            Bitmap bmp, dimBmp = null;
            if (sel)
            {
                bmp = MonsterGl.Frame(e, spec, h, ppu, now, false);
                if (bmp == null) return false;
            }
            else
            {
                // 선택 안 된 카드는 어둡게 그리는데, 밝기 행렬(ImageAttributes)을 쓴 그리기가 프레임마다 느리다. 약 8fps 로만 새로 그려서
                // 어둡게 만든 그림을 따로 보관해 두고, 그 사이 프레임은 그 그림을 그대로 복사한다.
                long key = now / 125, lastKey;
                _cardDim.TryGetValue(id, out dimBmp);
                if (dimBmp != null && _cardKey.TryGetValue(id, out lastKey) && lastKey == key) bmp = dimBmp;
                else
                {
                    Bitmap src = MonsterGl.Frame(e, spec, h, ppu, now, false);
                    if (src == null) return false;
                    if (dimBmp == null || dimBmp.Width != src.Width || dimBmp.Height != src.Height)
                    {
                        if (dimBmp != null) dimBmp.Dispose();
                        dimBmp = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        _cardDim[id] = dimBmp;
                    }
                    try
                    {
                        using (GdiGfx dg = GdiGfx.FromImage(dimBmp))
                        {
                            dg.Clear(Color.Transparent);
                            dg.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, _dim);
                        }
                    }
                    catch (Exception) { return false; }
                    _cardKey[id] = key; bmp = dimBmp;
                }
            }
            g.FillEllipse(_res.Brush(90, 0, 0, 0), art.X + art.Width * 0.22f, footY - 7, art.Width * 0.56f, 14);          // 발 밑 그림자(모습이 나올 때만)
            float cw = MonsterCamera.CellWorld(h) * (float)ppu;
            RectangleF dst = new RectangleF(art.X + (art.Width - cw) / 2f, footY - cw * MonsterCamera.FootRowFrac, cw, cw);
            InterpolationMode im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(bmp, new Rectangle((int)Math.Round(art.X + art.Width / 2f - bmp.Width / 2f), (int)Math.Round(footY - bmp.Height * MonsterCamera.FootRowFrac), bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = im;
            return true;
        }

        /// <summary>영웅 하나의 상세 칸(캐릭터 만들기 화면): 움직이는 그림 + 이름 + 능력치 막대 + 스킬 아이콘. area 는 가로 330px 이상, 세로 170px 이상을 권장한다.</summary>
        public void DrawHeroDetail(IGfx g, GameData data, uint heroId, RectangleF area, long now)
        {
            HeroRow r; if (!data.Heroes.TryGetValue(heroId, out r)) return;
            ComputeMaxes(data, data.HeroIds());
            Color tint = WorldRenderer.HeroColor(heroId);
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(area.X, area.Y, area.Width, area.Height + 1f), Color.FromArgb(235, 10 + tint.R / 7, 12 + tint.G / 7, 16 + tint.B / 7), Color.FromArgb(240, 6, 8, 12), LinearGradientMode.Vertical))
                g.FillRectangle(bg, area.X, area.Y, area.Width, area.Height);
            g.DrawRectangle(_res.Pen(150, 214, 190, 120, 1.2f), area.X, area.Y, area.Width, area.Height);
            g.DrawRectangle(_res.Pen(40, 255, 255, 255, 1f), area.X + 2f, area.Y + 2f, area.Width - 4f, area.Height - 4f);
            float aw = Math.Max(150f, Math.Min(area.Width * 0.4f, area.Height * 0.9f));
            RectangleF art = new RectangleF(area.X + 6f, area.Y + 6f, aw, area.Height - 12f);
            // 영웅 뒤 조명: 영웅 색의 부드러운 빛 무리와 발 밑 받침
            float scx = art.X + art.Width / 2f, scy = art.Bottom - art.Height * 0.38f;
            for (int k = 0; k < 6; ++k)
            {
                float rw = art.Width * (0.95f - k * 0.12f), rh = art.Height * (0.80f - k * 0.10f);
                g.FillEllipse(_res.Brush(Color.FromArgb(16, Math.Min(255, tint.R + 40), Math.Min(255, tint.G + 40), Math.Min(255, tint.B + 40))), scx - rw / 2f, scy - rh / 2f, rw, rh);
            }
            g.FillEllipse(_res.Brush(Color.FromArgb(70, tint)), art.X + art.Width * 0.12f, art.Bottom - 24f, art.Width * 0.76f, 18f);
            g.DrawEllipse(_res.Pen(150, Math.Min(255, tint.R + 60), Math.Min(255, tint.G + 60), Math.Min(255, tint.B + 60), 1.2f), art.X + art.Width * 0.12f, art.Bottom - 24f, art.Width * 0.76f, 18f);
            DrawHeroArt(g, heroId, art, true, now);
            float x = art.Right + 12f, w = area.Right - x - 12f, y = area.Y + 10f;
            g.DrawString(r.Name, _res.Big, _res.Brush(Color.FromArgb(255, 245, 210)), new RectangleF(x, y, w, 26f), ClipFmt());
            y += 32f;
            StatBar(g, x, y, w, "체력", r.MaxHp.ToString(), r.MaxHp / (float)_mxHp, Color.FromArgb(220, 96, 86));
            StatBar(g, x, y + 16f, w, "공격", r.Attack.ToString(), r.Attack / (float)_mxAtk, Color.FromArgb(236, 170, 80));
            StatBar(g, x, y + 32f, w, "방어", r.Defense.ToString(), r.Defense / (float)_mxDef, Color.FromArgb(96, 160, 230));
            StatBar(g, x, y + 48f, w, "사거리", r.AttackRange.ToString("0.#"), (float)(r.AttackRange / _mxRange), Color.FromArgb(140, 214, 120));
            List<uint> sk = data.SkillsOf(heroId);
            int n = Math.Min(MaxCardSkills, sk.Count);
            bool big = area.Height >= 220f;
            float size = big ? 40f : 30f, sy = y + (big ? 92f : 70f);
            g.DrawString("스킬", _res.Small, _res.Brush(Color.FromArgb(222, 188, 112)), x, sy - 22f);
            g.DrawLine(_res.Pen(110, 222, 188, 112, 1f), x + 34f, sy - 14f, x + w, sy - 14f);
            float slot = Math.Min(size + 30f, w / Math.Max(1, n));
            for (int k = 0; k < n; ++k)
            {
                RectangleF ir = new RectangleF(x + slot * k + (slot - size) / 2f, sy, size, size);
                Bitmap ico = SkillIcons.Get(sk[k]);
                g.FillRectangle(_res.Brush(230, 16, 20, 26), ir.X - 2f, ir.Y - 2f, ir.Width + 4f, ir.Height + 4f);
                if (ico != null) g.DrawImage(ico, ir.X, ir.Y, ir.Width, ir.Height);
                else g.DrawString(data.SkillName(sk[k]).Substring(0, 1), _res.Bold, _res.Brush(Color.FromArgb(200, 220, 255)), ir, _res.Center);
                g.DrawRectangle(_res.Pen(210, 222, 188, 112, 1.4f), ir.X - 2f, ir.Y - 2f, ir.Width + 4f, ir.Height + 4f);
                g.DrawString(data.SkillName(sk[k]), _res.Small, _res.Brush(Color.FromArgb(205, 215, 205)), new RectangleF(x + slot * k, ir.Bottom + 5f, slot, 34f), CenterWrapFmt());
            }
        }

        private StringFormat _centerWrapFmt;
        private StringFormat CenterWrapFmt() { if (_centerWrapFmt == null) { _centerWrapFmt = new StringFormat(); _centerWrapFmt.Alignment = StringAlignment.Center; } return _centerWrapFmt; }

        private void DrawHeroArt(IGfx g, uint id, RectangleF art, bool sel, long now)
        {
            AssetSet s = AssetSprites.Find(false, id);
            float footY = art.Bottom - 10;
            if (s != null && s.Frames == null && MonsterModels.Has(false, id) && MonsterGl.Usable) { Draw3DHero(g, id, s, art, footY, sel, now); return; }       // 3D 전용 영웅: OpenGL 로 그린다(읽는 동안은 아무것도 그리지 않는다: 색 원/그림자 없음)
            g.FillEllipse(_res.Brush(90, 0, 0, 0), art.X + art.Width * 0.22f, footY - 7, art.Width * 0.56f, 14);          // 발 밑 그림자
            if (s == null || s.Frames == null || s.Frames.Length == 0)
            {
                Color accent = WorldRenderer.HeroColor(id);
                float d = Math.Min(art.Width, art.Height) * 0.6f;
                g.FillEllipse(_res.Brush(accent), art.X + (art.Width - d) / 2, footY - d, d, d);
                return;
            }
            int n = s.Frames.Length;
            Bitmap bmp = s.Frames[sel ? (int)((now / 140) % n) : 0];
            float halfPx = s.Look.HalfW / s.Scale, hPx = s.Look.H / s.Scale;
            RectangleF src = new RectangleF(s.Cx - halfPx, s.Foot - hPx, halfPx * 2f, hPx);
            if (src.X < 0) { src.Width += src.X; src.X = 0; }
            if (src.Right > bmp.Width) src.Width = bmp.Width - src.X;
            float k = Math.Min((art.Width - 6f) / src.Width, (art.Height - 16f) / src.Height);
            float dw = src.Width * k, dh = src.Height * k;
            RectangleF dst = new RectangleF(art.X + (art.Width - dw) / 2f, footY - dh, dw, dh);
            InterpolationMode im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.Bilinear;
            if (sel) g.DrawImage(bmp, Rectangle.Round(dst), src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel);
            else g.DrawImage(bmp, Rectangle.Round(dst), (int)src.X, (int)src.Y, (int)src.Width, (int)src.Height, GraphicsUnit.Pixel, _dim);
            g.InterpolationMode = im;
        }
    }
}
