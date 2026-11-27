//***************************************************************************
// UiDock.cs : 전투 화면 한쪽에 늘 떠 있는 창 열기 단추 줄(가방/스킬/우편/상점/설정). 단축키 없이 클릭으로 창을 연다.
// 창이 아니라 관리자가 직접 그리고 입력을 받는다(창 위로는 클릭이 가지 않고, 모달 대화상자가 떠 있으면 눌리지 않는다).
//***************************************************************************
using System;
using System.Collections.Generic;

namespace Core.Ui
{
    public sealed class UiDockItem
    {
        public string Label;
        public UiIconKind Icon; public uint IconId;
        public Func<string> Hotkey;            // 키 설정을 따라가도록 그릴 때마다 읽는다(없으면 표시 안 함)
        public Action Click;
        public Func<bool> IsOpen;              // 열려 있으면 강조
        public Func<int> Badge;                // 0 보다 크면 우상단에 숫자(안 읽은 우편 등)
        public int Accent;                     // 단추의 포인트 색(ARGB). 0 이면 금색
    }

    public sealed class UiDock
    {
        public const float Size = 40, Gap = 6, Margin = 12;
        public readonly List<UiDockItem> Items = new List<UiDockItem>();
        public float Top = 10;                 // 화면 위에서의 거리(맨 위 줄. 재화와 도움말 칩은 이 아래에 쌓는다: HudRenderer.WalletTop)
        public bool Visible = true;
        public int Hover = -1;                 // 마우스가 올라간 단추(없으면 -1)
        internal int Down = -1;

        public const long FlashMs = 650;
        private readonly Dictionary<int, long> _flashAt = new Dictionary<int, long>();
        private readonly Dictionary<int, int> _flashArgb = new Dictionary<int, int>();

        /// <summary>단추 하나를 잠깐 반짝이게 한다(예: 아이템이 가방으로 들어갈 때). argb 는 반짝이는 색.</summary>
        public void Flash(int index, long nowMs, int argb)
        {
            if (index < 0 || index >= Items.Count) return;
            _flashAt[index] = nowMs; _flashArgb[index] = argb;
        }

        /// <summary>지금 반짝임의 세기 0..1 (없으면 0).</summary>
        public float FlashLevel(int index, long nowMs)
        {
            long at;
            if (!_flashAt.TryGetValue(index, out at)) return 0f;
            long age = nowMs - at;
            if (age < 0 || age >= FlashMs) return 0f;
            return 1f - (float)age / FlashMs;
        }

        public UiDockItem Add(string label, UiIconKind icon, Action click, Func<string> hotkey = null, Func<bool> isOpen = null, Func<int> badge = null, uint iconId = 0)
        {
            UiDockItem it = new UiDockItem { Label = label, Icon = icon, IconId = iconId, Click = click, Hotkey = hotkey, IsOpen = isOpen, Badge = badge };
            Items.Add(it);
            return it;
        }

        public UiRect RectOf(int i, float screenWidth)
        {
            float total = Items.Count * Size + (Items.Count - 1) * Gap;
            return new UiRect(screenWidth - Margin - total + i * (Size + Gap), Top, Size, Size);
        }

        public int IndexAt(float x, float y, float screenWidth)
        {
            if (!Visible) return -1;
            for (int i = 0; i < Items.Count; ++i) if (RectOf(i, screenWidth).Contains(x, y)) return i;
            return -1;
        }

        private readonly List<float> _hov = new List<float>();   // 단추별 호버 세기 0..1 (부드럽게 따라간다)
        private long _lastMs = long.MinValue;

        private static int Mix(int a, int b, float t)
        {
            if (t <= 0f) return a; if (t >= 1f) return b;
            int aa = (int)(((a >> 24) & 255) * (1 - t) + ((b >> 24) & 255) * t), ar = (int)(((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t);
            int ag = (int)(((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t), ab = (int)((a & 255) * (1 - t) + (b & 255) * t);
            return (aa << 24) | (ar << 16) | (ag << 8) | ab;
        }

        internal void Draw(IUiCanvas c, float screenWidth, long nowMs)
        {
            if (!Visible) return;
            float dt = _lastMs == long.MinValue ? 0f : Math.Max(0, Math.Min(100, nowMs - _lastMs)); _lastMs = nowMs;
            while (_hov.Count < Items.Count) _hov.Add(0f);
            for (int i = 0; i < Items.Count; ++i)
            {
                UiDockItem it = Items[i];
                UiRect r = RectOf(i, screenWidth);
                bool open = it.IsOpen != null && it.IsOpen(), hot = i == Hover, down = i == Down && hot;
                float hv = _hov[i] + (hot ? dt : -dt) / 120f; hv = hv < 0f ? 0f : (hv > 1f ? 1f : hv); _hov[i] = hv;
                int acc = it.Accent != 0 ? it.Accent : UiTheme.Gold;
                float fl = FlashLevel(i, nowMs);
                int badge = it.Badge != null ? it.Badge() : 0;

                // 그림자(바닥에 깔리는 두 겹)
                c.Fill(r.Offset(0, 3.5f), unchecked((int)0x40000000), 10);
                c.Fill(r.Offset(0, 2f), unchecked((int)0x70000000), 9);
                // 몸통: 위는 밝고 아래는 어두운 금속 판. 호버하면 밝아지고 누르면 눌린 듯 어두워진다.
                int top = Mix(unchecked((int)0xF03A4458), unchecked((int)0xF04C586E), hv), bot = Mix(unchecked((int)0xF0161B26), unchecked((int)0xF0222A3A), hv);
                if (down) { top = unchecked((int)0xF01E2430); bot = unchecked((int)0xF00F131B); }
                c.Gradient(r, top, bot, 9);
                // 아래쪽 포인트 색 빛(항상 은은하게, 호버/열림에서 강해짐)
                float glow = 0.35f + 0.65f * hv + (open ? 0.5f : 0f); if (glow > 1f) glow = 1f;
                c.Gradient(new UiRect(r.X + 2, r.Y + r.H * 0.5f, r.W - 4, r.H * 0.5f - 2), UiTheme.WithAlpha(acc, 0), UiTheme.WithAlpha(acc, (int)(70 * glow)), 7);
                // 윗면 포인트 색 테두리 빛과 아랫면 어두운 받침(금속 판의 두께)
                c.Gradient(new UiRect(r.X + 4, r.Y + 1.5f, r.W - 8, 1.6f), UiTheme.WithAlpha(acc, (int)(40 + 110 * (hv > 0f || open ? 1f : 0.55f))), UiTheme.WithAlpha(acc, 0), 0.8f);
                c.Fill(new UiRect(r.X + 4, r.Bottom - 3f, r.W - 8, 1.4f), unchecked((int)0x60000000), 0.7f);
                // 위쪽 유리 광택
                c.Gradient(new UiRect(r.X + 2, r.Y + 2, r.W - 4, r.H * 0.40f), unchecked((int)0x38FFFFFF), unchecked((int)0x04FFFFFF), 7);
                // 안쪽 홈(어두운 선 + 밝은 선)으로 입체감
                c.Stroke(r.Inset(1.5f, 1.5f, 1.5f, 1.5f), unchecked((int)0x50000000), 1f, 7.5f);
                c.Stroke(r.Inset(2.5f, 2.5f, 2.5f, 2.5f), unchecked((int)0x1CFFFFFF), 1f, 6.5f);
                float rv = 2.2f; int rvL = unchecked((int)0x66FFFFFF), rvD = unchecked((int)0x70000000);     // 네 모서리의 작은 리벳
                for (int q = 0; q < 4; ++q)
                {
                    float qx = (q & 1) == 0 ? r.X + 4f : r.Right - 4f - rv, qy = (q & 2) == 0 ? r.Y + 4f : r.Bottom - 4f - rv;
                    c.Fill(new UiRect(qx, qy + 0.7f, rv, rv), rvD, rv / 2f);
                    c.Fill(new UiRect(qx, qy, rv, rv), rvL, rv / 2f);
                }
                if (open) c.Fill(r.Inset(3, 3, 3, 3), UiTheme.WithAlpha(UiTheme.Gold, 34), 6);
                else if (hv > 0f) c.Fill(r.Inset(3, 3, 3, 3), UiTheme.WithAlpha(acc, (int)(26 * hv)), 6);
                // 바깥 테두리
                c.Stroke(r, open ? UiTheme.Gold : Mix(unchecked((int)0xC0090C12), UiTheme.WithAlpha(acc, 230), hv), open ? 2f : 1.5f, 9);
                if (open)                                                    // 열려 있는 창: 위쪽에 금색 표식
                {
                    c.Fill(new UiRect(r.CenterX - 9, r.Y - 1.5f, 18, 4), UiTheme.WithAlpha(UiTheme.Gold, 70), 2);
                    c.Fill(new UiRect(r.CenterX - 7, r.Y - 0.5f, 14, 2.5f), UiTheme.Gold, 1.2f);
                }
                if (fl > 0f)                                                 // 반짝임: 안쪽이 환해지고 바깥으로 고리가 번진다
                {
                    int fc = _flashArgb[i];
                    float grow = (1f - fl) * 9f;
                    c.Fill(r.Inset(1, 1, 1, 1), UiTheme.WithAlpha(fc, (int)(110 * fl)), 8);
                    c.Stroke(new UiRect(r.X - grow, r.Y - grow, r.W + grow * 2, r.H + grow * 2), UiTheme.WithAlpha(fc, (int)(230 * fl)), 2.2f, 9 + grow);
                    c.Stroke(r, UiTheme.WithAlpha(fc, (int)(255 * fl)), 2.4f, 9);
                }

                // 아이콘: 호버하면 살짝 커지고, 누르면 작아지며, 반짝일 때 튄다. 안 읽은 우편이 있으면 주기적으로 통통 튄다.
                float sc = 1f + 0.10f * hv - (down ? 0.10f : 0f) + 0.16f * fl;
                float bob = 0f;
                if (badge > 0) { float ph = (nowMs % 2600) / 2600f; if (ph < 0.22f) bob = -(float)Math.Abs(Math.Sin(ph / 0.22f * Math.PI * 2)) * 2.6f; }
                bool hasHk = it.Hotkey != null && !string.IsNullOrEmpty(it.Hotkey());
                // 아이콘 받침: 포인트 색이 은은하게 도는 원형 메달리온(호버/열림에서 밝아진다)
                UiRect mr = r.Inset(3.5f, 3.5f, 3.5f, hasHk ? 8f : 3.5f); float md = Math.Min(mr.W, mr.H); mr = new UiRect(mr.CenterX - md / 2, mr.CenterY - md / 2, md, md);
                float mg = 0.45f + 0.55f * hv + (open ? 0.4f : 0f); if (mg > 1f) mg = 1f;
                c.Gradient(mr, UiTheme.WithAlpha(acc, (int)(74 * mg)), UiTheme.WithAlpha(acc, (int)(8 * mg)), md / 2);
                c.Stroke(mr, UiTheme.WithAlpha(acc, (int)(70 + 120 * mg)), 1f, md / 2);
                c.Stroke(mr.Inset(1.5f, 1.5f, 1.5f, 1.5f), unchecked((int)0x1EFFFFFF), 1f, md / 2);
                UiRect ir = (hasHk ? r.Inset(4.5f, 3, 4.5f, 8) : r.Inset(3.5f, 3.5f, 3.5f, 3.5f)).Offset(0, bob + (down ? 1f : 0f));
                c.PushScale(sc, ir.CenterX, ir.CenterY);
                c.Icon(it.Icon, it.IconId, ir, 0);
                c.PopScale();

                // 가끔 훑고 지나가는 비스듬한 빛줄기(단추마다 시간이 어긋난다)
                {
                    float cyc = 4200f, ph = ((nowMs + i * 530L) % (long)cyc) / cyc;
                    if (ph < 0.2f)
                    {
                        float t = ph / 0.2f, sx = r.X - 6f + (r.W + 12f) * t, al = (float)Math.Sin(t * Math.PI);
                        c.PushClip(r.Inset(2.5f, 2.5f, 2.5f, 2.5f));
                        c.Line(sx - 5f, r.Bottom, sx + 7f, r.Y, UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(34 * al)), 6f);
                        c.Line(sx + 1f, r.Bottom, sx + 6f, r.Y + r.H * 0.5f, UiTheme.WithAlpha(unchecked((int)0xFFFFFFFF), (int)(26 * al)), 2f);
                        c.PopClip();
                    }
                }
                // 단축키: 단추 아래 가장자리에 걸친 작은 키캡
                string hk = it.Hotkey != null ? it.Hotkey() : null;
                if (!string.IsNullOrEmpty(hk))
                {
                    float kw = Math.Max(15f, UiTextMetrics.Width(hk, 9) + 9);
                    UiRect kr = new UiRect(r.CenterX - kw / 2, r.Bottom - 8.5f, kw, 13);
                    c.Fill(kr.Offset(0, 1.5f), unchecked((int)0x80000000), 4);
                    c.Gradient(kr, unchecked((int)0xF02A3140), unchecked((int)0xF00E1219), 4);
                    c.Stroke(kr, Mix(unchecked((int)0x90A0A8B4), UiTheme.WithAlpha(acc, 230), hv), 1f, 4);
                    c.Text(hk, kr, new UiTextStyle(9, Mix(UiTheme.Text, UiTheme.TextTitle, hv), UiAlign.Center, true));
                }
                // 안 읽은 알림 배지: 흰 테두리의 붉은 구슬, 숨 쉬듯 살짝 커졌다 작아진다
                if (badge > 0)
                {
                    string bs = badge > 99 ? "99+" : badge.ToString();
                    float bw = bs.Length >= 3 ? 25f : (bs.Length == 2 ? 20f : 17f);
                    UiRect br = new UiRect(r.Right - bw + 6, r.Y - 7, bw, 17);
                    float pul = 1f + 0.07f * (float)Math.Sin(nowMs / 260.0);
                    c.PushScale(pul, br.CenterX, br.CenterY);
                    c.Fill(br.Offset(0, 1.5f), unchecked((int)0x90000000), 8.5f);
                    c.Gradient(br, unchecked((int)0xFFFF7A68), unchecked((int)0xFFC3241C), 8.5f);
                    c.Gradient(new UiRect(br.X + 2, br.Y + 1.5f, br.W - 4, br.H * 0.42f), unchecked((int)0x70FFFFFF), unchecked((int)0x08FFFFFF), 6);
                    c.Stroke(br, unchecked((int)0xFFFFFFFF), 1.6f, 8.5f);
                    c.Text(bs, br.Offset(0, 0.5f), new UiTextStyle(10, unchecked((int)0xFFFFFFFF), UiAlign.Center, true));
                    c.PopScale();
                }
            }
            if (Hover >= 0 && Hover < Items.Count)
            {
                UiDockItem hi = Items[Hover];
                int acc = hi.Accent != 0 ? hi.Accent : UiTheme.Gold;
                string hk = hi.Hotkey != null ? hi.Hotkey() : null;
                bool hasKey = !string.IsNullOrEmpty(hk);
                float lw = UiTextMetrics.Width(hi.Label, 12), kw = hasKey ? Math.Max(15f, UiTextMetrics.Width(hk, 9) + 9) : 0f;
                float w = lw + 18 + (hasKey ? kw + 6 : 0);
                UiRect r = RectOf(Hover, screenWidth);
                float tx = Math.Min(Math.Max(4, r.CenterX - w / 2), screenWidth - w - 4);
                UiRect tr = new UiRect(tx, r.Bottom + 11, w, 24);
                c.Fill(tr.Offset(0, 2), unchecked((int)0x70000000), 6);
                c.Gradient(tr, unchecked((int)0xF2222A38), unchecked((int)0xF20C1018), 6);
                c.Gradient(new UiRect(tr.X + 1, tr.Y + 1, tr.W - 2, 2), UiTheme.WithAlpha(acc, 200), UiTheme.WithAlpha(acc, 40), 1);   // 위쪽 포인트 색 줄
                c.Stroke(tr, UiTheme.WithAlpha(acc, 150), 1, 6);
                c.Text(hi.Label, new UiRect(tr.X + 9, tr.Y + 1, lw + 2, tr.H), new UiTextStyle(12, UiTheme.Text, UiAlign.Left));
                if (hasKey)
                {
                    UiRect kr = new UiRect(tr.Right - kw - 6, tr.Y + 5.5f, kw, 13);
                    c.Fill(kr, unchecked((int)0xFF0A0D13), 4);
                    c.Stroke(kr, UiTheme.WithAlpha(acc, 170), 1, 4);
                    c.Text(hk, kr, new UiTextStyle(9, UiTheme.TextTitle, UiAlign.Center, true));
                }
            }
        }
    }
}
