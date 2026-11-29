//***************************************************************************
// CosmosBackdrop.cs : 월드 가장자리 바깥의 우주. 지형이 끊긴 곳 너머는 검은 허공이 아니라 깊은 남색 하늘에 성운이 번지고 별이 반짝이는 우주로 그린다.
//   - 비스듬한 은하수 띠(따뜻한 중심빛, 보랏빛 가장자리, 먼지 띠, 별가루)는 픽셀 단위로 한 장 구워 성운과 별 사이 깊이에 깐다.
//   - 성운과 흐린 별은 한 장(512 x 512, 이음매 없음)에 한 번 구워 두고 시차(카메라보다 느리게)로 두 겹 깔아 깊이를 준다.
//   - 반짝이는 밝은 별은 칸 격자의 해시로 자리를 정해 매 프레임 그린다(같은 자리는 늘 같은 별). 가끔 별똥별이 지나간다.
//   - 월드 가장자리에는 안쪽 그늘, 바깥으로 번지는 푸른 테두리 빛, 바깥으로 떠가는 빛 알갱이를 얹어 "떠 있는 땅의 끝"처럼 보이게 한다.
//   화면 좌표만 쓰므로 어느 쪽 가장자리든 같은 함수로 그린다. 시간은 호출하는 쪽이 넘긴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GameViewer.App.Render
{
    public sealed class CosmosBackdrop : IDisposable
    {
        private const int Tile = 512;
        private readonly Resources _res;
        private Bitmap _tile, _galaxy, _spiral;
        private Bitmap[] _orbs;

        public CosmosBackdrop(Resources res) { _res = res; }

        public void Dispose() { if (_tile != null) { _tile.Dispose(); _tile = null; } if (_galaxy != null) { _galaxy.Dispose(); _galaxy = null; } if (_spiral != null) { _spiral.Dispose(); _spiral = null; } if (_orbs != null) { for (int i = 0; i < _orbs.Length; ++i) _orbs[i].Dispose(); _orbs = null; } }

        private static uint Hash(int x, int y, uint salt)
        {
            uint h = (uint)(x * 374761393) + (uint)(y * 668265263) + salt * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }

        private static float Mod(float a, float m) { float r = a % m; return r < 0 ? r + m : r; }

        private static int Q(float a) { return Math.Max(0, Math.Min(255, ((int)a) & ~15)); }       // 알파를 16 단계로 묶어 붓/펜 캐시가 불어나지 않게 한다

        /// <summary>성운 + 흐린 별을 이음매 없이 구운 한 장.</summary>
        private void EnsureTile()
        {
            if (_tile != null) return;
            _tile = new Bitmap(Tile, Tile, PixelFormat.Format32bppPArgb);
            using (GdiGfx g = GdiGfx.FromImage(_tile))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color[] pal = { Color.FromArgb(120, 70, 210), Color.FromArgb(50, 100, 230), Color.FromArgb(190, 70, 180), Color.FromArgb(40, 190, 210), Color.FromArgb(150, 70, 190), Color.FromArgb(70, 80, 200) };
                for (int i = 0; i < 16; ++i)
                {
                    uint h = Hash(i, 3, 0x51u);
                    float cx = (h & 1023) / 1023f * Tile, cy = ((h >> 10) & 1023) / 1023f * Tile;
                    float r = 90 + ((h >> 20) & 255) / 255f * 150f;
                    Color c = pal[(h >> 5) % (uint)pal.Length];
                    int a = 44 + (int)((h >> 3) % 46u);
                    for (int ox = -Tile; ox <= Tile; ox += Tile)
                        for (int oy = -Tile; oy <= Tile; oy += Tile)
                            if (cx + ox > -r && cx + ox < Tile + r && cy + oy > -r && cy + oy < Tile + r) P.Glow(g, cx + ox, cy + oy, r, c, a);
                }
                for (int i = 0; i < 280; ++i)                       // 흐린 별(아주 작다)
                {
                    uint h = Hash(i, 9, 0x77u);
                    float x = (h & 511), y = ((h >> 9) & 511), s = 0.7f + ((h >> 18) & 7) / 7f * 1.0f;
                    int a = 70 + (int)((h >> 21) % 130u);
                    Color c = (h & 0x40000000) != 0 ? Color.FromArgb(a, 200, 220, 255) : (h & 0x20000000) != 0 ? Color.FromArgb(a, 255, 236, 200) : Color.FromArgb(a, 255, 255, 255);
                    using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x, y, s, s);
                }
            }
        }

        // ---- 은하수: 한 장(512 x 512)을 픽셀 단위로 구워 비스듬한 띠 하나가 이음매 없이 이어지게 한다.
        // 띠의 중심선은 x + y = 상수(대각선)이고, 폭 방향으로 가우스처럼 옅어진다. 띠 안에 따뜻한 중심빛, 보랏빛 가장자리, 어두운 먼지 띠, 촘촘한 별가루를 얹는다.
        private static float Fade(float t) { return t * t * (3f - 2f * t); }
        private static float Lat(int a, int c, int period) { return (Hash(((a % period) + period) % period, ((c % period) + period) % period, 0x6Du) & 1023) / 1023f; }
        private static float VNoise(float x, float y, int period)        // period 칸마다 반복되는 값 잡음(0..1)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y); float fx = Fade(x - ix), fy = Fade(y - iy);
            float v00 = Lat(ix, iy, period), v10 = Lat(ix + 1, iy, period), v01 = Lat(ix, iy + 1, period), v11 = Lat(ix + 1, iy + 1, period);
            float top = v00 + (v10 - v00) * fx, bot = v01 + (v11 - v01) * fx;
            return top + (bot - top) * fy;
        }

        private void EnsureGalaxy()
        {
            if (_galaxy != null) return;
            _galaxy = new Bitmap(Tile, Tile, PixelFormat.Format32bppPArgb);
            int[] px = new int[Tile * Tile];
            for (int y = 0; y < Tile; ++y)
                for (int x = 0; x < Tile; ++x)
                {
                    float d = (((x + y) % Tile) / (float)Tile - 0.5f) / 0.16f;                 // 중심선까지의 거리(띠 폭 단위)
                    float core = (float)Math.Exp(-d * d);
                    if (core < 0.02f) continue;
                    float n1 = VNoise(x / 64f, y / 64f, 8) * 0.42f + VNoise(x / 32f, y / 32f, 16) * 0.30f + VNoise(x / 16f, y / 16f, 32) * 0.18f + VNoise(x / 8f, y / 8f, 64) * 0.10f;
                    float dens = core * (0.30f + 1.0f * n1);
                    float dust = VNoise(x / 64f + 3.7f, y / 64f + 1.3f, 8) * 0.6f + VNoise(x / 32f + 5.1f, y / 32f, 16) * 0.4f;      // 어두운 먼지 띠
                    if (dust > 0.55f) dens *= 1f - Math.Min(0.75f, (dust - 0.55f) * 3.2f) * (0.4f + 0.6f * core);
                    dens = Math.Max(0f, Math.Min(1f, dens));
                    float mid = Math.Min(1f, dens * 1.5f), hot = (float)Math.Pow(dens, 2.6f);
                    float cr = 96 + (178 - 96) * mid, cg = 84 + (118 - 84) * mid, cb = 224 + (236 - 224) * mid;           // 남보라 → 연보라
                    cr += (255 - cr) * hot; cg += (230 - cg) * hot; cb += (214 - cb) * hot;                              // 가장 짙은 곳만 따뜻한 중심빛
                    float al = Math.Min(0.88f, dens * 0.64f);
                    uint hs = Hash(x, y, 0x9Fu);
                    bool star = (hs & 0xFFFF) < (uint)(dens * dens * 2200f);                  // 띠 안의 별가루
                    if (star) { cr = 255; cg = 250; cb = 240; al = Math.Max(al, 0.55f + ((hs >> 16) & 127) / 255f); }
                    al = Math.Min(1f, al);
                    px[y * Tile + x] = ((int)(al * 255) << 24) | ((int)(cr * al) << 16) | ((int)(cg * al) << 8) | (int)(cb * al);
                }
            BitmapData bd = _galaxy.LockBits(new Rectangle(0, 0, Tile, Tile), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(px, 0, bd.Scan0, px.Length); } finally { _galaxy.UnlockBits(bd); }
        }

        private static readonly Color[] OrbColors = { Color.FromArgb(140, 90, 255), Color.FromArgb(232, 92, 200), Color.FromArgb(70, 200, 240), Color.FromArgb(84, 124, 255), Color.FromArgb(255, 186, 110) };

        /// <summary>색 번짐 구슬(128 x 128 둥근 빛)을 색마다 한 장씩, 나선 은하(256 x 256: 두 팔, 밝은 핵, 푸른 바깥쪽 별)를 한 장 굽는다.</summary>
        private void EnsureSprites()
        {
            if (_orbs != null) return;
            _orbs = new Bitmap[OrbColors.Length];
            for (int i = 0; i < _orbs.Length; ++i)
            {
                _orbs[i] = new Bitmap(128, 128, PixelFormat.Format32bppPArgb);
                using (GdiGfx g = GdiGfx.FromImage(_orbs[i])) { g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent); P.Glow(g, 64, 64, 64, OrbColors[i], 120); }
            }
            _spiral = new Bitmap(256, 256, PixelFormat.Format32bppPArgb);
            using (GdiGfx g = GdiGfx.FromImage(_spiral))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                P.Glow(g, 128, 128, 120, Color.FromArgb(120, 110, 230), 46);                                       // 둥근 푸른 후광
                for (int i = 0; i < 520; ++i)                                                                      // 팔의 성운기(큰 흐린 점)
                {
                    uint h = Hash(i, 4, 0x2Bu);
                    float t = (h & 1023) / 1023f, ar = 8f + t * 112f, th = ((h >> 10) & 1) * (float)Math.PI + t * 5.4f + (((h >> 11) & 255) / 255f - 0.5f) * 0.55f;
                    float x = 128 + (float)Math.Cos(th) * ar, y = 128 + (float)Math.Sin(th) * ar, sz = 5f + ((h >> 19) & 7);
                    Color c = t < 0.35f ? Color.FromArgb(255, 200, 150) : t < 0.7f ? Color.FromArgb(190, 170, 255) : Color.FromArgb(120, 170, 255);
                    P.Glow(g, x, y, sz, c, 26);
                }
                for (int i = 0; i < 1500; ++i)                                                                     // 팔의 별
                {
                    uint h = Hash(i, 6, 0x4Fu);
                    float t = (float)Math.Pow((h & 1023) / 1023f, 0.8f), ar = 5f + t * 117f, th = ((h >> 10) & 1) * (float)Math.PI + t * 5.4f + (((h >> 11) & 255) / 255f - 0.5f) * 0.7f;
                    float x = 128 + (float)Math.Cos(th) * ar, y = 128 + (float)Math.Sin(th) * ar, sz = 0.8f + ((h >> 19) & 3) * 0.55f;
                    int a = (int)(235 * (1f - t * 0.55f));
                    Color c = t < 0.3f ? Color.FromArgb(a, 255, 230, 190) : t < 0.65f ? Color.FromArgb(a, 235, 235, 255) : Color.FromArgb(a, 170, 205, 255);
                    using (SolidBrush br = new SolidBrush(c)) g.FillEllipse(br, x, y, sz, sz);
                }
                P.Glow(g, 128, 128, 40, Color.FromArgb(255, 226, 170), 200);                                      // 밝은 핵
                P.Glow(g, 128, 128, 14, Color.FromArgb(255, 252, 240), 255);
            }
        }

        /// <summary>색 번짐 구슬이 천천히 떠돌며 숨 쉰다(칸마다 하나, 시차 0.22).</summary>
        private void DrawOrbs(IGfx g, RectangleF area, float camX, float camY, long now)
        {
            const float Cell = 620f;
            int cx0 = (int)Math.Floor((area.X + camX - 300f) / Cell), cx1 = (int)Math.Floor((area.Right + camX + 300f) / Cell);
            int cy0 = (int)Math.Floor((area.Y + camY - 300f) / Cell), cy1 = (int)Math.Floor((area.Bottom + camY + 300f) / Cell);
            for (int cy = cy0; cy <= cy1; ++cy)
                for (int cx = cx0; cx <= cx1; ++cx)
                {
                    uint h = Hash(cx, cy, 0xE1u);
                    int n = 1 + (int)((h >> 28) & 1u);
                    for (int k = 0; k < n; ++k)
                    {
                        uint hk = Hash(cx * 7 + k, cy * 13, 0xE7u);
                        float ph = now / (5200f + (hk & 1023) * 4f) + (hk >> 10 & 255);
                        float x = cx * Cell + (hk & 511) * Cell / 512f - camX + (float)Math.Sin(ph) * 34f, y = cy * Cell + ((hk >> 9) & 511) * Cell / 512f - camY + (float)Math.Cos(ph * 0.8f) * 26f;
                        float r = 190f + ((hk >> 18) & 255) / 255f * 220f, br = 1f + 0.10f * (float)Math.Sin(now / 1700.0 + (hk & 255));
                        int ci = (int)((hk >> 26) % (uint)OrbColors.Length);
                        float rr = r * br;
                        if (x + rr < area.X || x - rr > area.Right || y + rr < area.Y || y - rr > area.Bottom) continue;
                        g.DrawImage(_orbs[ci], x - rr, y - rr, rr * 2f, rr * 2f);
                    }
                }
        }

        /// <summary>멀리 천천히 도는 나선 은하(칸마다 가끔 하나, 시차 0.15, 비스듬히 눕혀 그린다).</summary>
        private void DrawSpirals(IGfx g, RectangleF area, float camX, float camY, long now)
        {
            const float Cell = 940f;
            int cx0 = (int)Math.Floor((area.X + camX - 220f) / Cell), cx1 = (int)Math.Floor((area.Right + camX + 220f) / Cell);
            int cy0 = (int)Math.Floor((area.Y + camY - 220f) / Cell), cy1 = (int)Math.Floor((area.Bottom + camY + 220f) / Cell);
            for (int cy = cy0; cy <= cy1; ++cy)
                for (int cx = cx0; cx <= cx1; ++cx)
                {
                    uint h = Hash(cx, cy, 0xB5u);
                    if ((h & 3u) == 0u) continue;                                    // 칸의 3/4 에 은하
                    float x = cx * Cell + 140f + (h >> 4 & 511) / 511f * (Cell - 280f) - camX, y = cy * Cell + 140f + (h >> 13 & 511) / 511f * (Cell - 280f) - camY;
                    float size = 150f + ((h >> 22) & 127) / 127f * 150f;
                    if (x + size < area.X || x - size > area.Right || y + size < area.Y || y - size > area.Bottom) continue;
                    float tilt = 0.38f + ((h >> 8) & 7) / 7f * 0.4f, rot = (h & 255) * 1.4f + now * 0.0016f * (((h >> 2) & 1) == 0 ? 1f : -1f);
                    GfxState st = g.Save();
                    g.TranslateTransform(x, y);
                    g.RotateTransform(((h >> 6) & 63) * 5f - 90f);                    // 팔 방향(고정 기울기)
                    g.ScaleTransform(1f, tilt);                                      // 눕히기
                    g.RotateTransform(rot);                                          // 천천히 돈다
                    g.DrawImage(_spiral, -size, -size, size * 2f, size * 2f);
                    g.Restore(st);
                    float pulse = 0.8f + 0.2f * (float)Math.Sin(now / 900.0 + (h & 255));
                    g.FillEllipse(_res.Brush(Q(90 * pulse), 255, 236, 200), x - size * 0.16f, y - size * 0.16f * tilt, size * 0.32f, size * 0.32f * tilt);        // 핵의 맥동
                }
        }

        /// <summary>눈부신 큰 별: 색 후광 + 길게 뻗는 십자와 대각선 빛살이 숨 쉬듯 늘었다 줄고, 알갱이가 둘레를 돈다.</summary>
        private void DrawGiants(IGfx g, RectangleF area, float camX, float camY, long now)
        {
            const float Cell = 360f;
            int cx0 = (int)Math.Floor((area.X + camX - 120f) / Cell), cx1 = (int)Math.Floor((area.Right + camX + 120f) / Cell);
            int cy0 = (int)Math.Floor((area.Y + camY - 120f) / Cell), cy1 = (int)Math.Floor((area.Bottom + camY + 120f) / Cell);
            for (int cy = cy0; cy <= cy1; ++cy)
                for (int cx = cx0; cx <= cx1; ++cx)
                {
                    uint h = Hash(cx, cy, 0xD9u);
                    if ((h & 3u) != 0u) continue;                                    // 칸의 1/4
                    float x = cx * Cell + 40f + (h >> 3 & 255) / 255f * (Cell - 80f) - camX, y = cy * Cell + 40f + (h >> 11 & 255) / 255f * (Cell - 80f) - camY;
                    float len = 34f + ((h >> 19) & 15) * 4.5f, tw = 0.6f + 0.4f * (float)Math.Sin(now / (600.0 + ((h >> 23) & 7) * 120.0) + (h & 255));
                    if (x + len < area.X || x - len > area.Right || y + len < area.Y || y - len > area.Bottom) continue;
                    int ci = (int)((h >> 26) % (uint)OrbColors.Length);
                    Color tint = OrbColors[ci], tc = Color.FromArgb(Math.Min(255, (tint.R + 255) / 2), Math.Min(255, (tint.G + 255) / 2), Math.Min(255, (tint.B + 255) / 2));
                    float hr = len * 0.9f * (0.85f + 0.15f * tw);
                    g.DrawImage(_orbs[ci], x - hr, y - hr, hr * 2f, hr * 2f);        // 색 후광
                    float l1 = len * (0.7f + 0.5f * tw), l2 = len * 0.45f * (0.6f + 0.6f * tw);
                    Pen p1 = _res.Pen(Q(200 * tw + 30), tc.R, tc.G, tc.B, 1.6f), p2 = _res.Pen(Q(120 * tw), tc.R, tc.G, tc.B, 1f);
                    g.DrawLine(p1, x - l1, y, x + l1, y); g.DrawLine(p1, x, y - l1, x, y + l1);
                    g.DrawLine(p2, x - l2, y - l2, x + l2, y + l2); g.DrawLine(p2, x - l2, y + l2, x + l2, y - l2);
                    g.FillEllipse(_res.Brush(Q(110 + 100 * tw), 255, 255, 255), x - 4.5f, y - 4.5f, 9f, 9f);
                    g.FillEllipse(_res.Brush(255, 255, 255, 255), x - 2.2f, y - 2.2f, 4.4f, 4.4f);
                    for (int o = 0; o < 3; ++o)                                      // 둘레를 도는 알갱이
                    {
                        double a = now / (900.0 + o * 260.0) + o * 2.1 + (h & 255);
                        float ox = x + (float)Math.Cos(a) * (9f + o * 4f), oy = y + (float)Math.Sin(a) * (6f + o * 2.5f);
                        g.FillEllipse(_res.Brush(Q(190), tc.R, tc.G, tc.B), ox - 1.2f, oy - 1.2f, 2.4f, 2.4f);
                    }
                }
        }

        /// <summary>14 초마다 한 번, 2.4 초 동안 긴 꼬리를 끌고 혜성이 지나간다(꼬리는 하늘색에서 보라로 번진다).</summary>
        private void DrawComet(IGfx g, RectangleF area, long now)
        {
            const long Period = 14000, Life = 2400;
            long k = now / Period, t = now % Period;
            if (t > Life) return;
            uint h = Hash((int)k, 8, 0x3Du);
            float f = t / (float)Life, fade = (float)Math.Sin(f * Math.PI);
            bool left = (h & 1u) == 0u;
            float sx = left ? area.X - 60f : area.Right + 60f, sy = area.Y + ((h >> 4) & 255) / 255f * area.Height * 0.6f;
            float dx = (left ? 1f : -1f) * (area.Width + 120f), dy = 0.28f * area.Height * (((h >> 14) & 1) == 0 ? 1f : -0.6f);
            float hx = sx + dx * f, hy = sy + dy * f, tl = 0.34f;
            for (int i = 0; i < 18; ++i)
            {
                float a0 = i / 18f, a1 = (i + 1) / 18f;
                Color c = Color.FromArgb(0, (int)(140 + 80 * a0), (int)(220 - 80 * a0), 255);
                g.DrawLine(_res.Pen(Q(150 * fade * (1f - a0)), c.R, c.G, c.B, 9f * (1f - a0) + 1f), hx - dx * tl * a0, hy - dy * tl * a0, hx - dx * tl * a1, hy - dy * tl * a1);
                g.DrawLine(_res.Pen(Q(230 * fade * (1f - a0)), 235, 245, 255, 3f * (1f - a0) + 0.6f), hx - dx * tl * a0, hy - dy * tl * a0, hx - dx * tl * a1, hy - dy * tl * a1);
            }
            g.DrawImage(_orbs[2], hx - 26f, hy - 26f, 52f, 52f);
            g.FillEllipse(_res.Brush(Q(255 * fade), 255, 255, 255), hx - 3.5f, hy - 3.5f, 7f, 7f);
        }

        private void Tiles(IGfx g, RectangleF area, float offX, float offY, float scale) { Tiles(g, area, offX, offY, scale, _tile); }

        private void Tiles(IGfx g, RectangleF area, float offX, float offY, float scale, Bitmap img)
        {
            float s = Tile * scale;
            float x0 = area.X - Mod(area.X - offX, s), y0 = area.Y - Mod(area.Y - offY, s);
            for (float y = y0; y < area.Bottom; y += s)
                for (float x = x0; x < area.Right; x += s)
                    g.DrawImage(img, x - 0.5f, y - 0.5f, s + 1f, s + 1f);
        }

        /// <summary>area(화면 좌표) 안을 우주로 채운다. camX/camY 는 카메라의 화면 이동량(시차의 기준)이다.</summary>
        public void DrawSpace(IGfx g, RectangleF area, float camX, float camY, long now)
        {
            if (area.Width < 1f || area.Height < 1f) return;
            EnsureTile(); EnsureGalaxy(); EnsureSprites();
            GfxState st = g.Save();
            try
            {
                g.SetClip(area, CombineMode.Intersect);
                using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(0, 0, 8, 1200), Color.FromArgb(255, 6, 9, 30), Color.FromArgb(255, 34, 16, 72), 90f))
                    g.FillRectangle(bg, area.X, area.Y, area.Width, area.Height);
                float drift = now * 0.006f;
                Tiles(g, area, -camX * 0.12f + drift, -camY * 0.12f + drift * 0.4f, 1.9f);         // 먼 성운(크고 느리다)
                DrawOrbs(g, area, camX * 0.22f, camY * 0.22f, now);                                   // 떠도는 색 구름
                Tiles(g, area, -camX * 0.18f + drift * 0.8f, -camY * 0.18f + drift * 0.3f, 1.7f, _galaxy);      // 은하수 띠(성운보다 가깝고 별보다 멀다)
                DrawSpirals(g, area, camX * 0.15f, camY * 0.15f, now);                                // 멀리 도는 나선 은하
                Tiles(g, area, -camX * 0.28f + drift * 1.6f, -camY * 0.28f + drift * 0.7f, 1.0f);  // 가까운 별/성운
                Twinkle(g, area, camX * 0.45f, camY * 0.45f, now);
                DrawGiants(g, area, camX * 0.6f, camY * 0.6f, now);
                Shooting(g, area, now, 8000, 0xC1u); Shooting(g, area, now + 3700, 11300, 0x5Au);
                DrawComet(g, area, now);
            }
            finally { g.Restore(st); }
        }

        /// <summary>반짝이는 밝은 별: 칸마다 해시로 0~1 개. 어떤 별은 십자 빛살이 있다.</summary>
        private void Twinkle(IGfx g, RectangleF area, float camX, float camY, long now)
        {
            const float Cell = 76f;
            int cx0 = (int)Math.Floor((area.X + camX) / Cell), cx1 = (int)Math.Floor((area.Right + camX) / Cell);
            int cy0 = (int)Math.Floor((area.Y + camY) / Cell), cy1 = (int)Math.Floor((area.Bottom + camY) / Cell);
            for (int cy = cy0; cy <= cy1; ++cy)
                for (int cx = cx0; cx <= cx1; ++cx)
                {
                    uint h = Hash(cx, cy, 0xA3u);
                    if ((h & 7u) >= 5u) continue;                                 // 칸의 5/8 에 별
                    float x = cx * Cell + ((h >> 4) & 63) - camX + 6f, y = cy * Cell + ((h >> 10) & 63) - camY + 6f;
                    if (x < area.X - 8 || x > area.Right + 8 || y < area.Y - 8 || y > area.Bottom + 8) continue;
                    float size = 1.2f + ((h >> 16) & 7) / 7f * 1.9f;
                    float tw = 0.55f + 0.45f * (float)Math.Sin(now / (420.0 + ((h >> 19) & 7) * 90.0) + (h & 255));
                    Color tint = (h & 0x100) != 0 ? Color.FromArgb(0, 190, 215, 255) : (h & 0x200) != 0 ? Color.FromArgb(0, 255, 225, 190) : Color.FromArgb(0, 255, 255, 255);
                    int a = Q(210 * tw + 20);
                    g.FillEllipse(_res.Brush(Q(a * 0.22f), tint.R, tint.G, tint.B), x - size * 3f, y - size * 3f, size * 6f, size * 6f);
                    g.FillEllipse(_res.Brush(a, tint.R, tint.G, tint.B), x - size * 0.5f, y - size * 0.5f, size, size);
                    if (((h >> 24) & 7u) == 0u)
                    {
                        float len = size * (3.5f + 3f * tw);
                        Pen pn = _res.Pen(Q(a * 0.7f), tint.R, tint.G, tint.B, 1f);
                        g.DrawLine(pn, x - len, y, x + len, y);
                        g.DrawLine(pn, x, y - len, x, y + len);
                    }
                }
        }

        /// <summary>8 초마다 한 번, 0.9 초 동안 별똥별이 사선으로 지나간다(자리는 주기마다 바뀐다).</summary>
        private void Shooting(IGfx g, RectangleF area, long now, long Period, uint salt)
        {
            const long Life = 900;
            long k = now / Period, t = now % Period;
            if (t > Life) return;
            uint h = Hash((int)k, 5, salt);
            float f = t / (float)Life;
            float sx = area.X + (h & 1023) / 1023f * area.Width, sy = area.Y + ((h >> 10) & 255) / 255f * area.Height * 0.5f;
            float dx = 260f, dy = 120f;
            float hx = sx + dx * f, hy = sy + dy * f;
            float fade = (float)Math.Sin(f * Math.PI);
            for (int i = 0; i < 5; ++i)
            {
                float a0 = i / 5f, a1 = (i + 1) / 5f;
                Pen pn = _res.Pen(Q(220 * fade * (1f - a0)), 220, 235, 255, 2.2f - 1.6f * a0);
                g.DrawLine(pn, hx - dx * 0.35f * a0, hy - dy * 0.35f * a0, hx - dx * 0.35f * a1, hy - dy * 0.35f * a1);
            }
            g.FillEllipse(_res.Brush(Q(255 * fade), 255, 255, 255), hx - 2f, hy - 2f, 4f, 4f);
        }

        /// <summary>월드 가장자리 한 줄(edge 는 화면 좌표, outward 는 바깥 방향 -1/+1, horizontal 이면 가장자리가 가로선)을 꾸민다.</summary>
        public void DrawRim(IGfx g, float edge, int outward, bool horizontal, float span0, float span1, long now)
        {
            if (span1 - span0 < 1f) return;
            const float Glow = 78f, Shade = 26f;
            Color rim = Color.FromArgb(150, 130, 175, 255), none = Color.FromArgb(0, 130, 175, 255);
            Color dark = Color.FromArgb(110, 4, 8, 20), clear = Color.FromArgb(0, 4, 8, 20);
            float pulse = 0.75f + 0.25f * (float)Math.Sin(now / 700.0);
            if (horizontal)
            {
                float yo = outward < 0 ? edge - Glow : edge, yi = outward < 0 ? edge : edge - Shade;
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(span0, yo, span1 - span0, Glow), outward < 0 ? none : rim, outward < 0 ? rim : none, 90f)) g.FillRectangle(b, span0, yo, span1 - span0, Glow);
                float ys = outward < 0 ? edge : edge - Shade;
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(span0, ys, span1 - span0, Shade), outward < 0 ? dark : clear, outward < 0 ? clear : dark, 90f)) g.FillRectangle(b, span0, ys, span1 - span0, Shade);
                g.DrawLine(_res.Pen(Q(190 * pulse), 190, 220, 255, 2f), span0, edge, span1, edge);
            }
            else
            {
                float xo = outward < 0 ? edge - Glow : edge;
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(xo, span0, Glow, span1 - span0), outward < 0 ? none : rim, outward < 0 ? rim : none, 0f)) g.FillRectangle(b, xo, span0, Glow, span1 - span0);
                float xs = outward < 0 ? edge : edge - Shade;
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(xs, span0, Shade, span1 - span0), outward < 0 ? dark : clear, outward < 0 ? clear : dark, 0f)) g.FillRectangle(b, xs, span0, Shade, span1 - span0);
                g.DrawLine(_res.Pen(Q(190 * pulse), 190, 220, 255, 2f), edge, span0, edge, span1);
            }
            // 가장자리에서 바깥으로 떠가는 빛 알갱이
            for (int i = 0; i < 22; ++i)
            {
                uint h = Hash(i, 2, 0x3Bu);
                float along = span0 + (h & 1023) / 1023f * (span1 - span0);
                float speed = 0.018f + ((h >> 10) & 15) / 15f * 0.022f;
                float ph = Mod(now * speed + ((h >> 14) & 255), 150f);
                float dist = ph * outward;
                float al = (float)Math.Sin(ph / 150f * Math.PI);
                float sz = 1.4f + ((h >> 22) & 3) * 0.7f;
                float px = horizontal ? along : edge + dist, py = horizontal ? edge + dist : along;
                g.FillEllipse(_res.Brush(Q(60 * al), 150, 195, 255), px - sz * 2.4f, py - sz * 2.4f, sz * 4.8f, sz * 4.8f);
                g.FillEllipse(_res.Brush(Q(210 * al), 225, 240, 255), px - sz * 0.5f, py - sz * 0.5f, sz, sz);
            }
        }
    }
}
