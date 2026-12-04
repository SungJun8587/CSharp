//***************************************************************************
// AutoButtonHud.cs : 전투 화면의 자동 전투 단추를 그린다(체력 구슬 왼쪽 옆).
// 위치/상태/판정은 Core/Logic/AutoButton.cs 가 정하고, 여기서는 그리기만 한다.
// 바깥은 체력/MP 구슬과 같은 금속 테두리. 켜짐: 초록 구슬 + 둘레를 도는 빛 호 + 숨 쉬는 광채 / 추적: 호박색, 느린 호 / 대기: 푸른색, 천천히 맥박 / 꺼짐: 어두운 회색.
// 상태가 바뀌면 잠깐 커졌다 돌아오고, 마우스를 올리면 밝아지며 설명이 뜬다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.Ui;

namespace GameViewer.App.Render
{
    public sealed class AutoButtonHud
    {
        private readonly Resources _res;
        private readonly TipBox _tip;
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center };
        private AutoButtonState _last = AutoButtonState.Off;
        private bool _hasLast;
        private long _changeMs = -100000;
        private const long PopMs = 320;

        public AutoButtonHud(Resources res) { _res = res; _tip = new TipBox(res); }

        private static void Palette(AutoButtonState s, out Color body, out Color rim, out Color glyph)
        {
            switch (s)
            {
                case AutoButtonState.On: body = Color.FromArgb(32, 150, 104); rim = Color.FromArgb(160, 244, 196); glyph = Color.FromArgb(244, 255, 248); break;
                case AutoButtonState.Chase: body = Color.FromArgb(188, 128, 36); rim = Color.FromArgb(255, 220, 130); glyph = Color.FromArgb(255, 248, 226); break;
                case AutoButtonState.Standby: body = Color.FromArgb(52, 98, 196); rim = Color.FromArgb(160, 198, 255); glyph = Color.FromArgb(238, 245, 255); break;
                default: body = Color.FromArgb(58, 64, 78); rim = Color.FromArgb(136, 142, 158); glyph = Color.FromArgb(150, 156, 170); break;
            }
        }

        public void Draw(IGfx g, ViewerSession s, ViewState v, AutoPilot pilot, long now)
        {
            float cx, cy;
            HudRenderer.AutoButtonCenter(v, s.MySkills.Count, out cx, out cy);
            AutoButtonState st = AutoButton.State(pilot != null ? pilot.Mode : PilotMode.Off, v.Rush);
            if (!_hasLast) { _last = st; _hasLast = true; }
            if (st != _last) { _last = st; _changeMs = now; }
            bool hover = v.HasMouse && (HudFrame.Ready ? HudFrame.AutoHit(v, v.MouseX, v.MouseY) : AutoButton.Hit(cx, cy, v.MouseX, v.MouseY));
            long age = now - _changeMs;
            float pop = age >= 0 && age < PopMs ? (float)Math.Sin(Math.PI * age / PopMs) : 0f;
            float baseR = AutoButton.Radius;
            if (HudFrame.Ready) { float fcx, fcy; HudFrame.Auto(v, out fcx, out fcy, out baseR); }          // 틀 그림이 있으면 그 구멍 크기에 맞춘다
            float k = 1f + 0.12f * pop + (hover ? 0.06f : 0f), R = baseR * (HudFrame.Ready ? 1f : k);
            Color body, rim, glyph; Palette(st, out body, out rim, out glyph);
            bool live = st != AutoButtonState.Off;
            float breath = 0.5f + 0.5f * (float)Math.Sin(now / (st == AutoButtonState.Standby ? 700.0 : 480.0));

            if (!HudFrame.Ready) BarArt.OrbRing(g, _res, cx, cy, R + AutoButton.RingPad);                                           // 그림자 + 금속 테두리(구슬과 한 벌)
            g.FillEllipse(_res.Brush(255, 8, 10, 16), cx - R - 1f, cy - R - 1f, R * 2f + 2f, R * 2f + 2f);     // 테두리 안쪽 홈
            if (live)                                                                                          // 숨 쉬는 광채
                using (GraphicsPath gp = P.EllipsePath(cx, cy, R * 1.75f, R * 1.75f))
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = Color.FromArgb((int)(60 + 70 * breath), rim.R, rim.G, rim.B);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, rim.R, rim.G, rim.B) };
                    g.FillPath(pb, gp);
                }
            Color top = Color.FromArgb(Math.Min(255, body.R + 46), Math.Min(255, body.G + 46), Math.Min(255, body.B + 46));
            Color bot = Color.FromArgb(body.R * 6 / 10, body.G * 6 / 10, body.B * 6 / 10);
            using (GraphicsPath p = P.EllipsePath(cx, cy, R, R))
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(cx - R, cy - R, R * 2f, R * 2f + 1f), top, bot, LinearGradientMode.Vertical))
            {
                g.FillPath(b, p);
                g.DrawPath(_res.Pen(Color.FromArgb(hover ? 255 : 220, rim), hover ? 2.6f : 2.2f), p);
            }
            g.DrawArc(_res.Pen(80, 255, 255, 255, 1.6f), cx - R + 4f, cy - R + 4f, (R - 4f) * 2f, (R - 4f) * 2f, 200f, 140f);   // 윗면 하이라이트

            if (live)                                                                                          // 둘레를 도는 빛 호
            {
                int arcs = st == AutoButtonState.On ? 3 : (st == AutoButtonState.Chase ? 2 : 1);
                float spin = (float)((now / (st == AutoButtonState.On ? 9.0 : 22.0)) % 360.0), sweep = st == AutoButtonState.Standby ? 70f + 40f * breath : 46f;
                Pen ap = _res.Pen(Color.FromArgb(st == AutoButtonState.Standby ? 150 : 215, rim), 2.4f);
                for (int i = 0; i < arcs; ++i)
                    g.DrawArc(ap, cx - R + 2f, cy - R + 2f, (R - 2f) * 2f, (R - 2f) * 2f, spin + i * (360f / arcs), sweep);
            }

            float u = R / AutoButton.Radius;                                                                  // 교차한 두 칼 모양
            Pen sw = _res.Pen(Color.FromArgb(live ? 255 : 200, glyph), 2.6f * u);
            float gx = cx, gy = cy - 5f * u, a = 7.5f * u;
            g.DrawLine(sw, gx - a, gy - a, gx + a, gy + a);
            g.DrawLine(sw, gx + a, gy - a, gx - a, gy + a);
            Pen gd = _res.Pen(Color.FromArgb(live ? 230 : 170, glyph), 2f * u);
            g.DrawLine(gd, gx - a - 3f * u, gy + a - 3f * u, gx - a + 3f * u, gy + a + 3f * u);
            g.DrawLine(gd, gx + a - 3f * u, gy + a + 3f * u, gx + a + 3f * u, gy + a - 3f * u);
            float labelW = Math.Max(24f, g.MeasureString(AutoButton.Label(st), _res.Small).Width + 8f);
            using (GraphicsPath lp = P.RoundPath(cx - labelW / 2f, cy + 4f * u, labelW, 14f, 4f))
                g.FillPath(_res.Brush(200, 8, 14, 20), lp);
            _res.OutlinedText(g, AutoButton.Label(st), _res.Small, live ? Color.FromArgb(255, 255, 255) : Color.FromArgb(200, 206, 218), cx, cy + 5f * u, _center);

            if (hover)
            {
                List<TipLine> lines = new List<TipLine>();
                lines.Add(new TipLine("자동 전투", TipKind.Title));
                lines.Add(new TipLine(AutoButton.Tip(st, ""), TipKind.Note));
                _tip.Draw(g, lines, cx, cy - R - AutoButton.RingPad - 12f, v.Width, v.Height, true);
            }
        }
    }
}
