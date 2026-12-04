//***************************************************************************
// MiniMap.cs : 오른쪽 아래 미니맵. 바뀌지 않는 부분(지형, 장애물, 서식지, 관문, 테두리)은 비트맵에 한 번만 그려 두고 붙이고,
// 움직이는 부분(캐릭터, 몬스터, 보스, 목적지, 화면 범위, 글자 칩)만 프레임마다 그린다.
// 영역은 HudRenderer.MiniMapRect 와 같다(클릭 이동에 쓰므로 여기서 바꾸지 않는다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public sealed class MiniMapView : IDisposable
    {
        private const float Pad = 8f;                       // 비트맵 가장자리 여백(그림자가 들어간다)
        private readonly Resources _res;
        private readonly StringFormat _left = new StringFormat();
        private readonly StringFormat _right = new StringFormat { Alignment = StringAlignment.Far };
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center };
        private Bitmap _base;
        private string _key = "";
        private GameData _baseData;
        private Game.MapCore.MapFile _baseMap;

        public MiniMapView(Resources res) { _res = res; }

        public void Dispose()
        {
            if (_base != null) _base.Dispose();
            _base = null;
            _left.Dispose();
            _right.Dispose();
            _center.Dispose();
        }

        // ------------------------------------------------------------------ 프레임마다

        public void Draw(IGfx g, ViewerSession s, ViewState v, long now, RectangleF mr)
        {
            GameData d = s.Data;
            float x = (float)Math.Floor(mr.X), y = (float)Math.Floor(mr.Y), w = mr.Width, h = mr.Height;
            float wx0 = d.WorldMinX, wy0 = d.WorldMinY, ww = d.WorldMaxX - d.WorldMinX, wh = d.WorldMaxY - d.WorldMinY;
            if (ww <= 0f || wh <= 0f || w < 1f || h < 1f) return;
            float k = w / ww;
            MapColors pal = MapPalette.For(ZoneTheme.Current);

            string key = ZoneTheme.CurrentZoneId + "|" + (int)ZoneTheme.Current + "|" + (int)Math.Ceiling(w) + "x" + (int)Math.Ceiling(h) + "|" + d.Blocks.Count + "|" + d.Spawns.Count + "|" + d.Gates.Count + "|" + (d.Map != null ? "map" : "");
            if (_base == null || key != _key || !ReferenceEquals(_baseData, d) || !ReferenceEquals(_baseMap, d.Map))
            {
                if (_base != null) _base.Dispose();
                _base = BuildBase(d, pal, w, h, k);
                _key = key;
                _baseData = d;
                _baseMap = d.Map;
            }
            g.DrawImageUnscaled(_base, (int)(x - Pad), (int)(y - Pad));
            if (d.Map != null && d.Map.Regions.Count > 0)                                                    // 지역: 영역 + 아이콘 + 작은 이름(영역은 지도 안으로 자른다)
            {
                GfxState rs = g.Save();
                using (GraphicsPath cp = P.RoundPath(x, y, w, h, 8f)) g.SetClip(cp, CombineMode.Intersect);
                foreach (Game.MapCore.MapRegion rg in d.Map.Regions)
                {
                    float rcx = x + (rg.X - wx0) * k, rcy = y + (rg.Y - wy0) * k, rrx = rg.Rx * k, rry = rg.Ry * k;
                    float isz = 18f;
                    RegionMarks.Icon(g, _res, rg.Icon, rcx, rcy, isz);
                    float lw = g.MeasureString(rg.Name, _res.Small).Width + 4f, lh = _res.Small.Height + 2f;                    // 이름 리본은 영역 아래에(모자라면 위에), 지도 안으로 밀어 넣는다
                    float ly = rcy + isz * 0.72f; if (ly + lh > y + h - 2f) ly = rcy - isz * 0.72f - lh;
                    float lcx = Math.Max(x + lw / 2f + 2f, Math.Min(x + w - lw / 2f - 2f, rcx));
                    RegionMarks.Label(g, _res, rg.Name, lcx, Math.Max(y + 2f, ly), _res.Small, RegionMarks.TintOf(rg));
                }
                g.Restore(rs);
            }

            // NPC markers use the same role colors as the world nameplates.
            GfxState markers = g.Save();
            using (GraphicsPath clip = P.RoundPath(x, y, w, h, 8f)) g.SetClip(clip, CombineMode.Intersect);
            foreach (NpcRow npc in d.Npcs)
            {
                if (npc.IsGate) continue; // already represented by the portal
                float nx = x + (npc.X - wx0) * k, ny = y + (npc.Y - wy0) * k;
                Color nc = Color.FromArgb(npc.AccentArgb);
                if (npc.IsShop || npc.IsPromote || npc.IsPetGift)
                    MapMarks.Diamond(g, _res, nx, ny, 3.8f, nc, Color.FromArgb(240, 15, 20, 25));
                else MapMarks.Dot(g, _res, nx, ny, 2.8f, nc, Color.FromArgb(240, 15, 20, 25));
            }
            Entity me = s.World.Self;
            // 아이템 -> 죽은 몬스터 -> 산 몬스터 -> 동료 순으로 그려 중요한 것이 위에 온다
            for (int pass = 0; pass < 4; ++pass)
            {
                foreach (KeyValuePair<ulong, Entity> kv in s.World.Entities)
                {
                    Entity e = kv.Value;
                    if (e.Id == s.World.SelfId || (e.IsBoss && !e.Dead)) continue;
                    int layer = e.IsItem ? 0 : (e.IsMonster ? (e.Dead ? 1 : 2) : 3);
                    if (layer != pass) continue;
                    float ex, ey; e.PosAt(now, out ex, out ey);
                    float cx = x + (ex - wx0) * k, cy = y + (ey - wy0) * k;
                    if (pass == 0) MapMarks.Diamond(g, _res, cx, cy, 2.3f, Color.FromArgb(235, 255, 214, 90), Color.FromArgb(200, 70, 46, 6));
                    else if (pass == 1) g.FillEllipse(_res.Brush(110, 130, 130, 136), cx - 1.6f, cy - 1.6f, 3.2f, 3.2f);
                    else MapMarks.Dot(g, _res, cx, cy, 2.3f, pass == 2 ? Color.FromArgb(255, 255, 84, 84) : Color.FromArgb(255, 112, 190, 255), pass == 2 ? Color.FromArgb(230, 70, 8, 8) : Color.FromArgb(230, 8, 30, 70));
                }
            }

            // 보스: 맥박처럼 퍼지는 고리 + 별 표시
            foreach (KeyValuePair<ulong, Entity> kv in s.World.Entities)
            {
                Entity be = kv.Value;
                if (!be.IsBoss || be.Dead) continue;
                float bx, by; be.PosAt(now, out bx, out by);
                float cx = x + (bx - wx0) * k, cy = y + (by - wy0) * k;
                float ph = (now % 1400) / 1400f;
                float pr = 5f + 13f * ph;
                g.DrawEllipse(_res.Pen((int)(210 * (1f - ph)), 255, 200, 60, 1.6f), cx - pr, cy - pr, pr * 2, pr * 2);
                g.FillEllipse(_res.Brush(70, 255, 190, 50), cx - 9f, cy - 9f, 18f, 18f);
                MapMarks.Star(g, _res, cx, cy, 6.2f, Color.FromArgb(255, 255, 214, 74), Color.FromArgb(240, 90, 44, 0));
            }

            // 내가 가는 곳(이동 목적지)
            if (me != null && !me.Dead && me.Moving)
            {
                float dx = x + (me.DestX - wx0) * k, dy = y + (me.DestY - wy0) * k;
                float mx, my; me.PosAt(now, out mx, out my);
                float pr = 3f + 1.6f * (float)Math.Abs(Math.Sin(now / 220.0));
                g.DrawLine(_res.Pen(170, 0, 0, 0, 2.6f), x + (mx - wx0) * k, y + (my - wy0) * k, dx, dy);
                g.DrawLine(_res.Pen(210, 255, 238, 130, 1.2f), x + (mx - wx0) * k, y + (my - wy0) * k, dx, dy);
                g.DrawLine(_res.Pen(230, 0, 0, 0, 3.4f), dx - pr, dy - pr, dx + pr, dy + pr);
                g.DrawLine(_res.Pen(230, 0, 0, 0, 3.4f), dx - pr, dy + pr, dx + pr, dy - pr);
                g.DrawLine(_res.Pen(245, 255, 246, 150, 1.8f), dx - pr, dy - pr, dx + pr, dy + pr);
                g.DrawLine(_res.Pen(245, 255, 246, 150, 1.8f), dx - pr, dy + pr, dx + pr, dy - pr);
            }

            // 현재 화면 범위(미니맵 안으로 자른다)
            float vx0 = Math.Max(x, x + (v.ToWorldX(0) - wx0) * k), vy0 = Math.Max(y, y + (v.ToWorldY(0) - wy0) * k);
            float vx1 = Math.Min(x + w, x + (v.ToWorldX(v.Width) - wx0) * k), vy1 = Math.Min(y + h, y + (v.ToWorldY(v.Height) - wy0) * k);
            if (vx1 - vx0 > 3f && vy1 - vy0 > 3f)
            {
                g.DrawRectangle(_res.Pen(110, 0, 0, 0, 3f), vx0, vy0, vx1 - vx0, vy1 - vy0);
                g.DrawRectangle(_res.Pen(225, 255, 255, 255, 1.2f), vx0, vy0, vx1 - vx0, vy1 - vy0);
            }

            // 나: 이동/바라보는 방향을 가리키는 화살촉 + 번지는 빛
            if (me != null && !me.Dead)
            {
                float mx, my; me.PosAt(now, out mx, out my);
                float cx = x + (mx - wx0) * k, cy = y + (my - wy0) * k;
                float fx = me.Moving ? me.DestX - mx : me.FaceX, fy = me.Moving ? me.DestY - my : me.FaceY;
                float fl = (float)Math.Sqrt(fx * fx + fy * fy);
                if (fl < 0.0001f) { fx = 0f; fy = -1f; } else { fx /= fl; fy /= fl; }
                float px = -fy, py = fx;
                float glow = 8.5f + 1.4f * (float)Math.Sin(now / 300.0);
                g.FillEllipse(_res.Brush(70, 255, 232, 90), cx - glow, cy - glow, glow * 2, glow * 2);
                PointF[] arrow = new PointF[]
                {
                    new PointF(cx + fx * 8f, cy + fy * 8f),
                    new PointF(cx - fx * 4.2f + px * 4.4f, cy - fy * 4.2f + py * 4.4f),
                    new PointF(cx - fx * 1.8f, cy - fy * 1.8f),
                    new PointF(cx - fx * 4.2f - px * 4.4f, cy - fy * 4.2f - py * 4.4f),
                };
                using (Pen o = new Pen(Color.FromArgb(235, 40, 26, 0), 2.6f) { LineJoin = LineJoin.Round }) g.DrawPolygon(o, arrow);
                g.FillPolygon(_res.Brush(255, 255, 240, 170), arrow);
                using (Pen hi = new Pen(Color.FromArgb(230, 255, 255, 220), 1f) { LineJoin = LineJoin.Round }) g.DrawPolygon(hi, arrow);
            }

            // 살아 있는 효과: 내 둘레로 퍼지는 레이더 파문 + 가끔 지도를 비스듬히 훑는 빛
            {
                GfxState fs = g.Save();
                using (GraphicsPath cp2 = P.RoundPath(x, y, w, h, 8f)) g.SetClip(cp2, CombineMode.Intersect);
                if (me != null && !me.Dead)
                {
                    float mx, my; me.PosAt(now, out mx, out my);
                    float pcx = x + (mx - wx0) * k, pcy = y + (my - wy0) * k;
                    {
                        float ph = (now % 2200) / 2200f, rr = 4f + 30f * ph;
                        g.DrawEllipse(_res.Pen((int)(150 * (1f - ph)), 255, 236, 120, 1.4f), pcx - rr, pcy - rr, rr * 2f, rr * 2f);
                    }
                }
                float st2 = (now % 7000) / 7000f;
                if (st2 < 0.3f && d.Map == null)
                {
                    float f = st2 / 0.3f, sw = w * 0.22f, sxp = x - sw + (w + sw * 2f) * f, al = (float)Math.Sin(f * Math.PI);
                    PointF[] band = { new PointF(sxp, y + h), new PointF(sxp + sw, y + h), new PointF(sxp + sw + h * 0.5f, y), new PointF(sxp + h * 0.5f, y) };
                    g.FillPolygon(_res.Brush((int)(46 * al), 200, 230, 255), band);
                }
                g.Restore(fs);
            }

            g.Restore(markers);

            // Information lives outside the clickable terrain rectangle.
            RectangleF panel = HudRenderer.MiniMapPanelRect(mr);
            float row = HudRenderer.MiniMapHeader, right = panel.Right - 6f;
            DrawInfoBand(g, new RectangleF(panel.X, panel.Y, panel.Width, HudRenderer.MiniMapHeader));
            float titleX = panel.X + MapButton.Inset + MapButton.Size + 4f;
            // WeatherLabel is the existing scene's combined time/weather label.
            // Clear daytime is represented by null when weather is enabled.
            string label = v.WeatherLabel ?? "";
            string tod = label.Contains("밤") ? "밤" : label.Contains("해질녘") ? "해질녘" : "낮";
            string weather = label.Replace("해질녘", "").Replace("밤", "").Replace("·", "").Trim();
            if (weather.Length == 0) weather = "맑음";
            float coordRight = right;
            if (v.Settings.WeatherOn)
            {
                float cy = panel.Y + row * 0.5f;
                float textWidth = g.MeasureString(weather, _res.Small).Width + 4f;
                bool showText = right - titleX >= textWidth + 100f;
                float wx = right - (showText ? textWidth : 0f) - 9f;
                float tx = wx - 23f;
                DrawStatusIcon(g, tx, cy, tod);
                DrawStatusIcon(g, wx, cy, weather);
                if (showText)
                    g.DrawString(weather, _res.Small, _res.Brush(Color.FromArgb(245, 218, 232, 238)), new RectangleF(wx + 10f, panel.Y, textWidth, row), _res.Center);
                coordRight = tx - 10f;
                if (v.MouseY >= panel.Y && v.MouseY < panel.Y + row && v.MouseX >= tx - 10f && v.MouseX <= right)
                {
                    string tip = tod + " · " + weather;
                    float tw = g.MeasureString(tip, _res.Small).Width + 16f;
                    RectangleF tr = new RectangleF(Math.Max(0f, right - tw), Math.Max(0f, panel.Y - 27f), tw, 23f);
                    DrawInfoBand(g, tr);
                    g.DrawString(tip, _res.Small, _res.Brush(Color.FromArgb(245, 218, 232, 238)), tr, _res.Center);
                }
            }
            if (me != null)
            {
                float mx, my; me.PosAt(now, out mx, out my);
                Chip(g, ((int)mx).ToString() + ", " + ((int)my).ToString(), titleX, panel.Y, false, Color.FromArgb(245, 218, 232, 238), coordRight - titleX, row);
            }
        }

        private void DrawStatusIcon(IGfx g, float x, float y, string state)
        {
            Color c = Color.FromArgb(245, 239, 198, 104);
            if (state == "밤")
            {
                g.FillEllipse(_res.Brush(Color.FromArgb(245, 184, 209, 245)), x - 7f, y - 7f, 14f, 14f);
                g.FillEllipse(_res.Brush(245, 22, 32, 42), x - 1f, y - 8f, 12f, 12f);
            }
            else if (state == "낮" || state == "맑음" || state == "해질녘")
            {
                if (state == "해질녘") c = Color.FromArgb(245, 255, 155, 91);
                g.FillEllipse(_res.Brush(c), x - 4f, y - 4f, 8f, 8f);
                for (int i = 0; i < 8; ++i)
                {
                    double a = i * Math.PI / 4;
                    float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
                    g.DrawLine(_res.Pen(c, 1.2f), x + dx * 6f, y + dy * 6f, x + dx * 8f, y + dy * 8f);
                }
            }
            else
            {
                c = state.Contains("모래") ? Color.FromArgb(245, 218, 183, 125) : Color.FromArgb(245, 174, 205, 230);
                g.FillEllipse(_res.Brush(c), x - 8f, y - 4f, 10f, 7f);
                g.FillEllipse(_res.Brush(c), x - 3f, y - 7f, 10f, 10f);
                g.FillEllipse(_res.Brush(c), x + 1f, y - 3f, 8f, 6f);
                for (int i = -1; i <= 1; ++i)
                {
                    float px = x + i * 5f;
                    if (state.Contains("눈")) g.FillEllipse(_res.Brush(c), px - 1f, y + 5f, 2f, 2f);
                    else if (state == "비" || state == "폭풍") g.DrawLine(_res.Pen(c, 1.3f), px, y + 4f, px - 2f, y + 8f);
                    else g.DrawLine(_res.Pen(c, 1.2f), x - 7f, y + 5f + i * 2f, x + 7f, y + 5f + i * 2f);
                }
            }
        }

        private void DrawInfoBand(IGfx g, RectangleF r)
        {
            using (GraphicsPath p = P.RoundPath(r.X, r.Y, r.Width, r.Height, 5f))
            {
                g.FillPath(_res.Brush(245, 22, 32, 42), p);
                g.DrawPath(_res.Pen(220, 181, 153, 103, 1f), p);
            }
        }

        private void Chip(IGfx g, string text, float x, float y, bool right, Color textColor, float maxWidth, float ch)
        {
            if (string.IsNullOrEmpty(text) || maxWidth < 20f) return;
            float available = maxWidth - 12f;
            if (g.MeasureString(text, _res.Small).Width > available)
            {
                string suffix = "…";
                if (g.MeasureString(suffix, _res.Small).Width > available) return;
                int length = text.Length;
                while (length > 0 && g.MeasureString(text.Substring(0, length) + suffix, _res.Small).Width > available) --length;
                if (length > 0 && char.IsHighSurrogate(text[length - 1])) --length;
                text = text.Substring(0, length) + suffix;
            }
            float cw = Math.Min(maxWidth, g.MeasureString(text, _res.Small).Width + 12f);
            float cx = right ? x - cw : x;
            g.DrawString(text, _res.Small, _res.Brush(textColor), new RectangleF(cx, y, cw, ch), _res.Center);
        }

        // ------------------------------------------------------------------ 한 번만 그리는 바탕

        private static void VGrad(IGfx g, RectangleF r, Color a, Color b, float angle)
        {
            using (LinearGradientBrush br = GfxBrush.Linear(r, a, b, angle)) g.FillRectangle(br, r.X, r.Y, r.Width, r.Height);
        }

        private Bitmap BuildBase(GameData d, MapColors pal, float w, float h, float k)
        {
            int bw = (int)Math.Ceiling(w + Pad * 2), bh = (int)Math.Ceiling(h + Pad * 2);
            Bitmap bmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (GdiGfx g = GdiGfx.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Paint(g, d, pal, w, h, k);
            }
            return bmp;
        }

        private void Paint(IGfx g, GameData d, MapColors pal, float w, float h, float k)
        {
            float x = Pad, y = Pad;
            float wx0 = d.WorldMinX, wy0 = d.WorldMinY;

            // 부드러운 그림자
            for (int i = 0; i < 4; ++i)
                using (GraphicsPath sp = P.RoundPath(x - i + 1f, y - i + 3f, w + 2 * i, h + 2 * i, 9f + i))
                    g.FillPath(_res.Brush(26, 0, 0, 0), sp);

            using (GraphicsPath mp = P.RoundPath(x, y, w, h, 8f))
            {
                GfxState st = g.Save();
                g.SetClip(mp, CombineMode.Intersect);

                // 바탕: 왼쪽 위가 밝고 오른쪽 아래가 어두운 그라데이션
                using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Col.Light(pal.Bg, 0.12f), Col.Dark(pal.Bg, 0.28f), LinearGradientMode.ForwardDiagonal))
                    g.FillPath(bg, mp);
                if (d.Map != null)          // 맵 파일 존: 지형 바탕을 맵 그림으로
                    MapOverview.Draw(g, d.Map, x - wx0 * k, y - wy0 * k, x + (d.Map.WorldWidth - wx0) * k, y + (d.Map.WorldHeight - wy0) * k);

                // 격자(100 단위)
                float gx = (float)Math.Ceiling(wx0 / 100f) * 100f;
                for (; gx < d.WorldMaxX; gx += 100f)
                    g.DrawLine(_res.Pen(20, 255, 255, 255, 1f), x + (gx - wx0) * k, y, x + (gx - wx0) * k, y + h);
                float gy = (float)Math.Ceiling(wy0 / 100f) * 100f;
                for (; gy < d.WorldMaxY; gy += 100f)
                    g.DrawLine(_res.Pen(20, 255, 255, 255, 1f), x, y + (gy - wy0) * k, x + w, y + (gy - wy0) * k);

                // 몬스터 서식지: 가운데가 진하고 가장자리로 옅어지는 붉은 빛
                for (int i = 0; i < d.Spawns.Count; ++i)
                {
                    SpawnRow sp = d.Spawns[i];
                    float r = Math.Max(3.5f, sp.Radius * k) + 2f;
                    float cx = x + (sp.X - wx0) * k, cy = y + (sp.Y - wy0) * k;
                    using (GraphicsPath ep = P.EllipsePath(cx, cy, r, r))
                    using (PathGradientBrush pb = new PathGradientBrush(ep))
                    {
                        pb.CenterColor = Color.FromArgb(78, 236, 92, 80);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, 236, 92, 80) };
                        g.FillPath(pb, ep);
                    }
                }

                // 장애물
                for (int i = 0; i < d.Blocks.Count; ++i)
                {
                    BlockRow b = d.Blocks[i];
                    if (b.IsCircle)
                    {
                        float r = Math.Max(d.Map != null ? 0.45f : 1.8f, b.R * k);
                        float cx = x + (b.X - wx0) * k, cy = y + (b.Y - wy0) * k;
                        if (d.Map == null) g.FillEllipse(_res.Brush(70, 0, 0, 0), cx - r + 0.8f, cy - r + 1.2f, r * 2, r * 2);
                        g.FillEllipse(_res.Brush(Color.FromArgb(d.Map != null ? 110 : 255, pal.Tree)), cx - r, cy - r, r * 2, r * 2);
                        if (d.Map == null) g.FillEllipse(_res.Brush(Color.FromArgb(110, Col.Light(pal.Tree, 0.6f))), cx - r * 0.62f, cy - r * 0.7f, r * 1.0f, r * 0.85f);
                        if (d.Map == null) g.DrawEllipse(_res.Pen(Color.FromArgb(150, Col.Dark(pal.Tree, 0.55f)), 1f), cx - r, cy - r, r * 2, r * 2);
                    }
                    else
                    {
                        float rx = x + (b.X - wx0) * k, ry = y + (b.Y - wy0) * k, rw = Math.Max(2f, b.W * k), rh = Math.Max(2f, b.H * k);
                        bool pool = ZoneTheme.IsPool(ZoneTheme.CurrentZoneId, b.X, b.Y, b.W, b.H);
                        Color c = pool ? pal.Pool : pal.Rock;
                        float rad = Math.Min(2.5f, Math.Min(rw, rh) / 3f);
                        if (!pool)
                            using (GraphicsPath sh = P.RoundPath(rx + 0.8f, ry + 1.2f, rw, rh, rad))
                                g.FillPath(_res.Brush(70, 0, 0, 0), sh);
                        using (GraphicsPath rp = P.RoundPath(rx, ry, rw, rh, rad))
                        {
                            using (LinearGradientBrush rb = GfxBrush.Linear(new RectangleF(rx, ry, rw, rh + 1f), Col.Light(c, pool ? 0.22f : 0.3f), Col.Dark(c, 0.22f), LinearGradientMode.Vertical))
                                g.FillPath(rb, rp);
                            g.DrawPath(_res.Pen(Color.FromArgb(pool ? 120 : 160, Col.Dark(c, 0.6f)), 1f), rp);
                        }
                        if (pool && rw > 6f && rh > 6f)      // 물/용암: 안쪽에 밝은 결
                            g.DrawLine(_res.Pen(Color.FromArgb(120, Col.Light(c, 0.7f)), 1f), rx + rw * 0.2f, ry + rh * 0.38f, rx + rw * 0.62f, ry + rh * 0.38f);
                    }
                }

                // 가장자리를 어둡게(비네트): 가운데로 시선이 모인다
                using (GraphicsPath vp = new GraphicsPath())
                {
                    vp.AddRectangle(new RectangleF(x, y, w, h));
                    using (PathGradientBrush pb = new PathGradientBrush(vp))
                    {
                        pb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                        pb.SurroundColors = new Color[] { Color.FromArgb(28, 0, 0, 0) };
                        g.FillPath(pb, vp);
                    }
                }

                // 관문: 가장자리의 밝은 띠, 바깥을 가리키는 화살표, 건너편 존 이름
                for (int i = 0; i < d.Gates.Count; ++i)
                    PaintGate(g, d, d.Gates[i], x, y, w, h, k);

                // 가장자리 어둠(비네트)과 위쪽 유리빛: 지도가 안쪽으로 모여 보이고 판이 입체적으로 보인다
                const float Vg = 30f;
                VGrad(g, new RectangleF(x, y, w, Vg), Color.FromArgb(76, 0, 6, 14), Color.FromArgb(0, 0, 6, 14), 90f);
                VGrad(g, new RectangleF(x, y + h - Vg, w, Vg), Color.FromArgb(0, 0, 6, 14), Color.FromArgb(76, 0, 6, 14), 90f);
                VGrad(g, new RectangleF(x, y, Vg, h), Color.FromArgb(60, 0, 6, 14), Color.FromArgb(0, 0, 6, 14), 0f);
                VGrad(g, new RectangleF(x + w - Vg, y, Vg, h), Color.FromArgb(0, 0, 6, 14), Color.FromArgb(60, 0, 6, 14), 0f);
                VGrad(g, new RectangleF(x, y, w, h * 0.38f), Color.FromArgb(34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
                g.Restore(st);
            }

            // 테두리: 금속 + 안쪽 어두운 선 + 네 모서리 장식
            using (GraphicsPath op = P.RoundPath(x - 1f, y - 1f, w + 2f, h + 2f, 9f))
            using (LinearGradientBrush eb = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(255, 241, 221, 177), Color.FromArgb(255, 128, 98, 61), LinearGradientMode.Vertical))
            using (Pen ep = new Pen(eb, 3f))
                g.DrawPath(ep, op);
            using (GraphicsPath ip = P.RoundPath(x + 1.2f, y + 1.2f, w - 2.4f, h - 2.4f, 7f))
                g.DrawPath(_res.Pen(160, 0, 0, 0, 1.2f), ip);
        }

        private void PaintGate(IGfx g, GameData d, ZoneGate gt, float x, float y, float w, float h, float k)
        {
            float cx, cy; ZoneGates.CenterOf(gt, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY, out cx, out cy);
            float gx = x + (cx - d.WorldMinX) * k, gy = y + (cy - d.WorldMinY) * k;
            float half = Math.Max(5f, gt.Width * k * 0.5f);
            float ox = 0f, oy = 0f;                                  // 바깥 방향
            switch (gt.Edge) { case 'W': ox = -1f; break; case 'E': ox = 1f; break; case 'N': oy = -1f; break; default: oy = 1f; break; }
            float ax = Math.Abs(oy), ay = Math.Abs(ox);              // 가장자리를 따라가는 방향
            Color ac = MapPalette.For(ZoneTheme.For(gt.TargetZone)).Accent;
            Color lit = Color.FromArgb(255, Math.Min(255, ac.R + 40), Math.Min(255, ac.G + 40), Math.Min(255, ac.B + 40));

            // 가장자리 띠(안쪽으로 번지는 빛 + 밝은 선)
            g.DrawLine(_res.Pen(Color.FromArgb(70, ac), 7f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);
            g.DrawLine(_res.Pen(Color.FromArgb(150, 0, 0, 0), 3.6f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);
            g.DrawLine(_res.Pen(lit, 2f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);

            // 바깥을 가리키는 화살표(가장자리에서 안쪽으로 6px 들어온 곳)
            MapMarks.Portal(g, _res, gx - ox * 7f, gy - oy * 7f, 8f, ay > 0.5f ? false : true, ac, lit, Environment.TickCount);         // 차원의 문 아이콘

            // 건너편 존 이름
            string name = "존 " + gt.TargetZone;
            if (string.IsNullOrEmpty(name)) return;
            float tx = gx - ox * 14f, ty = gy - oy * 14f;
            StringFormat f = _center;
            if (gt.Edge == 'W') { tx = x + 15f; ty = gy - 7f; f = _left; }
            else if (gt.Edge == 'E') { tx = x + w - 15f; ty = gy - 7f; f = _right; }
            else if (gt.Edge == 'N') { ty = y + 14f; tx = Math.Max(x + 34f, Math.Min(x + w - 34f, gx)); }
            else { ty = y + h - 28f; tx = Math.Max(x + 34f, Math.Min(x + w - 34f, gx)); }
            _res.OutlinedTextDirect(g, name, _res.Small, Color.FromArgb(235, lit), tx, ty, f);
        }
    }
}
