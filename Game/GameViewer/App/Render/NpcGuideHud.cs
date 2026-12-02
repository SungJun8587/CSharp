//***************************************************************************
// NpcGuideHud.cs : "판다를 받을 수 있습니다" 안내 배너(위쪽 가운데). 누르면 NPC 에게 자동으로 간다.
// 규칙은 Core/Logic/NpcGuide.cs, 누름 처리는 GameCanvas 가 한다. 여기서는 그리기와 눌림 영역만 맡는다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public sealed class NpcGuideHud
    {
        private const long InMs = 300;
        private readonly Resources _res;
        private readonly StringFormat _left = new StringFormat();

        public NpcGuideHud(Resources res) { _res = res; }

        /// <summary>배너의 화면 영역(눌림 판정과 그리기가 같이 쓴다). 보스 돌진 배너와 같은 자리다.</summary>
        public static RectangleF Rect(ViewState v) { return new RectangleF((v.Width - 420f) / 2f, Math.Max(54f, HudTopFrame.Inset + 8f), 420f, 68f); }

        public void Draw(IGfx g, ViewerSession s, ViewState v, long now)
        {
            NpcGuide gd = v.NpcGuide;
            if (gd == null || gd.Npc == null || s.State != SessionState.InZone || (v.Rush != null && v.Rush.Active)) return;
            RectangleF r = Rect(v);
            float k = Math.Min(1f, (now - gd.ShownMs) / (float)InMs), ease = 1f - (1f - k) * (1f - k);
            long left = NpcGuide.LifeMs - (now - gd.ShownMs);
            if (left < 600) ease *= Math.Max(0f, left / 600f);                              // 닫히기 직전에 옅어진다
            if (ease <= 0f) return;
            float x = r.X, y = r.Y - (1f - ease) * 30f, w = r.Width, h = r.Height;
            float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 220.0);
            bool hover = v.HasMouse && r.Contains(v.MouseX, v.MouseY);
            int Al(int a) { return Resources.Clamp((int)(a * ease)); }
            Color accent = Color.FromArgb(255, 206, 90), accent2 = Color.FromArgb(255, 244, 190);

            g.FillRectangle(_res.Brush(Al(120), 0, 0, 0), x + 3, y + 5, w, h);
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(Al(hover ? 245 : 232), 70, 46, 18), Color.FromArgb(Al(hover ? 245 : 232), 24, 14, 8), LinearGradientMode.Vertical))
                g.FillRectangle(bg, x, y, w, h);
            g.DrawRectangle(_res.Pen(Al(235), 12, 6, 8, 3f), x, y, w, h);
            g.DrawRectangle(_res.Pen(Al((int)(190 + 60 * pulse)), accent.R, accent.G, accent.B, hover ? 2.2f : 1.4f), x + 1.5f, y + 1.5f, w - 3f, h - 3f);
            g.FillRectangle(_res.Brush(Al(255), accent.R, accent.G, accent.B), x + 10, y, w - 20, 2.5f);

            float cx = x + 34f, cy = y + h / 2f + (float)Math.Sin(now / 260.0) * 2f;       // 왼쪽의 금빛 느낌표(NPC 머리 위 표시와 같은 모양)
            g.FillEllipse(_res.Brush(Al((int)(60 + 50 * pulse)), 255, 200, 70), cx - 17f, cy - 17f, 34f, 34f);
            _res.OutlinedText(g, "!", _res.Big, Color.FromArgb(Al(255), 255, 220, 100), cx, cy - 11f, _res.Center);

            float tx0 = x + 66f;
            _res.OutlinedText(g, "N P C", _res.Small, Color.FromArgb(Al(255), accent2.R, accent2.G, accent2.B), tx0, y + 8f, _left);
            _res.OutlinedText(g, gd.Npc.IsPromote ? "진급 심사를 받을 수 있습니다" : gd.Npc.Name + "가 찾고 있습니다", _res.Big, Color.FromArgb(Al(255), 255, 244, 224), tx0, y + 27f, _left);
            _res.OutlinedText(g, "눌러서 만나러 가기 (자동 이동)", _res.Small, Color.FromArgb(Al(hover ? 255 : 200), 235, 215, 190), x + w / 2f, y + h + 13f, _res.Center);
        }
    }
}
