//***************************************************************************
// MapScene.cs : 맵 파일(.map.json, 에디터가 만든 것)로 존의 지면과 오브젝트를 그린다.
//   지면  = MapBaker 가 굽는 청크(16x16 칸) 비트맵. 처음 보일 때 구우며(프레임당 한 덩어리) 오래된 것부터 버린다.
//   오브젝트 = 발밑 Y 로 엔티티와 함께 정렬해 그린다(WorldRenderer 가 Drawable 로 끼워 넣는다). 회전/뒤집기, 영웅이 뒤에 서면 반투명.
// 그림은 맵 파일 옆의 Atlas.json + 이미지에서 읽는다. 없으면 타일은 색으로, 오브젝트는 색 사각형으로 그려서 계속 동작한다.
// 충돌은 그리지 않는다 — 서버/뷰어가 쓰는 Block.json 이 정한다(에디터가 같은 맵에서 내보낸 것).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Game.MapCore;
using GameViewer.Core.Maps;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public sealed class MapScene : IDisposable
    {
        private const int KeepChunks = 40;                  // 평소에 들고 있는 청크 비트맵 수(청크 하나 = 512x512 x 4바이트 = 1MB)
        private const int MaxChunks = 120;                  // 보이는 청크가 이보다 많으면(아주 멀리 축소) 청크를 굽지 않고 개요 그림으로만 그린다(메모리 상한)
        private const double VisibleBudgetMs = 10.0;        // 프레임당 보이는 청크를 굽는 데 쓰는 시간(최소 한 덩어리는 굽는다)
        private const double FirstBudgetMs = 60.0;          // 존에 들어선 첫 프레임은 지면이 비지 않게 더 쓴다
        private const float FadeAlpha = 0.45f;              // 영웅이 뒤에 설 때 오브젝트의 불투명도

        private readonly MapFile _map;
        private readonly Resources _res;
        private AtlasFile _atlas;
        private Bitmap _atlasBmp;
        private readonly Dictionary<ushort, int[]> _tilePx = new Dictionary<ushort, int[]>();
        private readonly Dictionary<string, Bitmap> _sprites = new Dictionary<string, Bitmap>();
        private readonly Dictionary<string, Bitmap> _spritesFlip = new Dictionary<string, Bitmap>();      // 뒤집은 그림(이름 문자열을 매번 만들지 않으려고 따로 둔다)
        private readonly PointF[] _corner = new PointF[4], _poly = new PointF[4], _tri = new PointF[3];    // 오브젝트를 그릴 때 쓰는 작업 배열(프레임마다 새로 만들지 않는다)
        private readonly Func<ushort, int[]> _provider;

        private sealed class Baked { public Bitmap Bmp; public long Used; }
        private readonly Dictionary<long, Baked> _chunks = new Dictionary<long, Baked>();
        private long _tick;
        private int _chunksX, _chunksY;

        private readonly float[] _bx0, _by0, _bx1, _by1;       // 오브젝트별 그림 상자(회전 포함)
        private ImageAttributes _wrapAttr, _fadeAttr;

        public MapScene(MapFile map, string dir, Resources res)
        {
            _map = map; _res = res;
            _provider = TilePixels;
            MapBaker.ChunkCount(map, MapBaker.ChunkTiles, out _chunksX, out _chunksY);
            LoadAtlas(dir);
            int n = map.Objects.Count;
            _bx0 = new float[n]; _by0 = new float[n]; _bx1 = new float[n]; _by1 = new float[n];
            for (int i = 0; i < n; ++i)
                if (!ColliderMath.Bounds(map, map.Objects[i], out _bx0[i], out _by0[i], out _bx1[i], out _by1[i])) { _bx0[i] = _by0[i] = _bx1[i] = _by1[i] = float.NaN; }
            _wrapAttr = new ImageAttributes(); _wrapAttr.SetWrapMode(WrapMode.TileFlipXY);
            _fadeAttr = new ImageAttributes();
            GfxAttr.SetColorMatrix(_fadeAttr, new ColorMatrix(new float[][] {
                new float[] { 1, 0, 0, 0, 0 }, new float[] { 0, 1, 0, 0, 0 }, new float[] { 0, 0, 1, 0, 0 }, new float[] { 0, 0, 0, FadeAlpha, 0 }, new float[] { 0, 0, 0, 0, 1 } }));
        }

        public MapFile Map { get { return _map; } }
        public int ChunkCountBaked { get { return _chunks.Count; } }

        /// <summary>그림(Atlas)을 못 읽은 이유. 읽었으면 null. 못 읽으면 타일은 색 칸, 오브젝트는 색 사각형으로 그려진다.</summary>
        public string AtlasProblem { get; private set; }

        private void LoadAtlas(string dir)
        {
            try
            {
                string json = Path.Combine(dir, "Atlas.json");
                if (!File.Exists(json)) { AtlasProblem = "Atlas.json 없음: " + json; return; }
                AtlasFile a = AtlasFile.Load(json, out string err);
                if (a == null) { AtlasProblem = "Atlas.json 을 읽지 못함: " + err; Console.Error.WriteLine("map atlas not used: " + err); return; }
                string img = Path.Combine(dir, a.Image);
                if (!File.Exists(img)) { AtlasProblem = "Atlas 그림 없음: " + img; Console.Error.WriteLine("map atlas image not found: " + img); return; }
                Bitmap b = GfxImages.LoadCopy(img);
                string bad = a.Validate(b.Width, b.Height);
                if (bad != null) { AtlasProblem = "Atlas 와 그림이 안 맞음: " + bad; Console.Error.WriteLine("map atlas not used: " + bad); b.Dispose(); return; }
                _atlas = a; _atlasBmp = b;
            }
            catch (Exception e) { AtlasProblem = "Atlas 를 읽다 실패: " + e.Message; Console.Error.WriteLine("map atlas not used: " + e.Message); }
        }

        // ------------------------------------------------------------------ 지면

        /// <summary>타일 종류의 그림(TilePx x TilePx, ARGB). 스프라이트가 없으면 null(색으로 굽는다).</summary>
        private int[] TilePixels(ushort id)
        {
            int[] px;
            if (_tilePx.TryGetValue(id, out px)) return px;
            px = null;
            TileDef d = _map.FindTileDef(id);
            AtlasRect r;
            if (d != null && _atlas != null && _atlasBmp != null && d.Sprite.Length > 0 && _atlas.Sprites.TryGetValue(d.Sprite, out r))
            {
                const int tp = MapBaker.TilePx;
                using (Bitmap tile = new Bitmap(tp, tp, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(tile))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(_atlasBmp, new Rectangle(0, 0, tp, tp), new Rectangle(r.X, r.Y, r.W, r.H), GraphicsUnit.Pixel);
                    }
                    BitmapData bd = tile.LockBits(new Rectangle(0, 0, tp, tp), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        px = new int[tp * tp];
                        for (int y = 0; y < tp; ++y) Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), px, y * tp, tp);
                    }
                    finally { tile.UnlockBits(bd); }
                    for (int i = 0; i < px.Length; ++i) px[i] |= unchecked((int)0xFF000000);        // 타일은 항상 불투명
                }
            }
            _tilePx[id] = px;
            return px;
        }

        private Bitmap Bake(int cx, int cy)
        {
            int side = MapBaker.ChunkTiles * MapBaker.TilePx;
            int[] px = MapBaker.BakeChunk(_map, cx, cy, _provider);
            Bitmap bmp = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { for (int y = 0; y < side; ++y) Marshal.Copy(px, y * side, IntPtr.Add(bd.Scan0, y * bd.Stride), side); }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        /// <summary>keep 개를 넘으면 오래 안 쓴 청크부터 버린다. 이번 프레임에 그린 청크는 버리지 않는다.</summary>
        private void Trim(int keep)
        {
            while (_chunks.Count > keep)
            {
                long oldKey = -1, oldUsed = long.MaxValue;
                foreach (KeyValuePair<long, Baked> kv in _chunks) if (kv.Value.Used < oldUsed) { oldUsed = kv.Value.Used; oldKey = kv.Key; }
                if (oldKey < 0 || oldUsed >= _tick) return;
                _chunks[oldKey].Bmp.Dispose(); _chunks.Remove(oldKey);
            }
        }

        /// <summary>
        /// 보이는 지면을 그린다. 보이는 청크는 시간 예산(프레임당 약 10ms, 첫 프레임 60ms) 안에서 모두 굽고, 못 구운 곳과 아주 멀리 축소해 청크가 너무 많은 때는
        /// 개요 그림(칸당 1픽셀)을 바탕으로 깔아 빈칸이 보이지 않게 한다. 남는 시간에는 화면 바로 바깥 청크를 하나 미리 굽는다.
        /// </summary>
        public void DrawGround(IGfx g, ViewState v, bool firstFrame)
        {
            float cw = MapBaker.ChunkTiles * _map.TileSize;
            float wx0 = v.ToWorldX(0), wy0 = v.ToWorldY(0), wx1 = v.ToWorldX(v.Width), wy1 = v.ToWorldY(v.Height);
            int x0 = Math.Max(0, (int)Math.Floor(wx0 / cw)), x1 = Math.Min(_chunksX - 1, (int)Math.Floor(wx1 / cw));
            int y0 = Math.Max(0, (int)Math.Floor(wy0 / cw)), y1 = Math.Min(_chunksY - 1, (int)Math.Floor(wy1 / cw));
            ++_tick;
            int visible = Math.Max(0, x1 - x0 + 1) * Math.Max(0, y1 - y0 + 1);
            if (visible == 0) { Trim(KeepChunks); return; }
            if (visible > MaxChunks) { MapOverview.DrawRegion(g, _map, v); Trim(KeepChunks); return; }        // 너무 멀리 축소: 개요 그림만

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double budget = firstFrame ? FirstBudgetMs : VisibleBudgetMs;
            bool bakedAny = false, holes = false;
            for (int cy = y0; cy <= y1; ++cy)
                for (int cx = x0; cx <= x1; ++cx)
                {
                    long key = ((long)cy << 32) | (uint)cx;
                    if (_chunks.ContainsKey(key)) continue;
                    double spent = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (bakedAny && spent >= budget) { holes = true; continue; }
                    _chunks[key] = new Baked { Bmp = Bake(cx, cy) };
                    bakedAny = true;
                }
            if (holes) MapOverview.DrawRegion(g, _map, v);                       // 못 구운 청크가 있으면 바탕 그림 위에 구운 청크를 덮는다

            InterpolationMode oldMode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            int side = MapBaker.ChunkTiles * MapBaker.TilePx;
            for (int cy = y0; cy <= y1; ++cy)
            {
                for (int cx = x0; cx <= x1; ++cx)
                {
                    Baked b;
                    if (!_chunks.TryGetValue(((long)cy << 32) | (uint)cx, out b)) continue;
                    b.Used = _tick;
                    float sx0 = (float)Math.Floor(v.ToScreenX(cx * cw)), sy0 = (float)Math.Floor(v.ToScreenY(cy * cw));
                    float sx1 = (float)Math.Ceiling(v.ToScreenX((cx + 1) * cw)), sy1 = (float)Math.Ceiling(v.ToScreenY((cy + 1) * cw));
                    g.DrawImage(b.Bmp, new RectangleF(sx0, sy0, sx1 - sx0, sy1 - sy0), new RectangleF(0, 0, side, side), GraphicsUnit.Pixel, _wrapAttr);
                }
            }
            g.InterpolationMode = oldMode;

            DrawApron(g, v, cw, wx0, wy0, wx1, wy1);

            // 남는 시간에 화면 바로 바깥 청크를 하나 미리 굽는다(걸어 들어갈 때 갑자기 나타나지 않게)
            int keep = Math.Min(MaxChunks + 32, Math.Max(KeepChunks, visible + 36));
            double used = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (!holes && !bakedAny && used < budget && _chunks.Count < keep)
            {
                bool done = false;
                for (int cy = Math.Max(0, y0 - 1); cy <= Math.Min(_chunksY - 1, y1 + 1) && !done; ++cy)
                    for (int cx = Math.Max(0, x0 - 1); cx <= Math.Min(_chunksX - 1, x1 + 1) && !done; ++cx)
                    {
                        long key = ((long)cy << 32) | (uint)cx;
                        if (_chunks.ContainsKey(key)) continue;
                        _chunks[key] = new Baked { Bmp = Bake(cx, cy), Used = _tick - 1 };
                        done = true;
                    }
            }
            Trim(keep);
        }

        // ------------------------------------------------------------------ 월드 바깥(우주)

        private CosmosBackdrop _cosmos;

        /// <summary>월드 바깥: 지형이 끊기는 가장자리 너머는 우주(<see cref="CosmosBackdrop"/>: 성운, 별, 별똥별)로 채우고, 가장자리에 안쪽 그늘과 바깥으로 번지는 푸른 빛을 얹는다.</summary>
        private void DrawApron(IGfx g, ViewState v, float cw, float wx0, float wy0, float wx1, float wy1)
        {
            float sw = v.Width, sh = v.Height;
            float worldW = _map.WorldWidth, worldH = _map.WorldHeight;          // 청크 격자(cw 의 배수)가 아니라 맵의 실제 끝에서 우주가 시작한다(오른쪽/아래 가장자리에는 청크 덤이 남는다)
            float lx = v.ToScreenX(0f), rx = v.ToScreenX(worldW), ty = v.ToScreenY(0f), by = v.ToScreenY(worldH);
            bool outL = lx > 0f, outR = rx < sw, outT = ty > 0f, outB = by < sh;
            if (!(outL || outR || outT || outB)) return;
            if (_cosmos == null) _cosmos = new CosmosBackdrop(_res);
            long now = Environment.TickCount64;
            float camX = (float)v.CamX * (float)v.Scale, camY = (float)v.CamY * (float)v.Scale;
            float x0 = Math.Max(lx, 0f), x1 = Math.Min(rx, sw);
            if (outL) _cosmos.DrawSpace(g, new RectangleF(0f, 0f, Math.Min(lx, sw), sh), camX, camY, now);
            if (outR) _cosmos.DrawSpace(g, new RectangleF(Math.Max(rx, 0f), 0f, sw - Math.Max(rx, 0f), sh), camX, camY, now);
            if (x1 > x0)
            {
                if (outT) _cosmos.DrawSpace(g, new RectangleF(x0, 0f, x1 - x0, Math.Min(ty, sh)), camX, camY, now);
                if (outB) _cosmos.DrawSpace(g, new RectangleF(x0, Math.Max(by, 0f), x1 - x0, sh - Math.Max(by, 0f)), camX, camY, now);
            }
            float y0 = Math.Max(ty, 0f), y1 = Math.Min(by, sh);
            if (outL && lx < sw) _cosmos.DrawRim(g, lx, -1, false, y0, y1, now);
            if (outR && rx > 0f) _cosmos.DrawRim(g, rx, +1, false, y0, y1, now);
            if (outT && ty < sh) _cosmos.DrawRim(g, ty, -1, true, x0, x1, now);
            if (outB && by > 0f) _cosmos.DrawRim(g, by, +1, true, x0, x1, now);
        }

        // ------------------------------------------------------------------ 오브젝트

        /// <summary>화면에 걸리는 오브젝트의 번호를 모은다. 월드 범위는 호출하는 쪽이 정한다(여유 포함).</summary>
        public void CollectVisible(float wx0, float wy0, float wx1, float wy1, List<int> into)
        {
            for (int i = 0; i < _bx0.Length; ++i)
            {
                if (float.IsNaN(_bx0[i])) continue;
                if (_bx1[i] < wx0 || _bx0[i] > wx1 || _by1[i] < wy0 || _by0[i] > wy1) continue;
                into.Add(i);
            }
        }

        public MapObject ObjectAt(int index) { return _map.Objects[index]; }

        private Bitmap Sprite(string name, bool flip)
        {
            if (_atlas == null || _atlasBmp == null || name.Length == 0) return null;
            Dictionary<string, Bitmap> cache = flip ? _spritesFlip : _sprites;
            Bitmap b;
            if (cache.TryGetValue(name, out b)) return b;
            AtlasRect r;
            if (!_atlas.Sprites.TryGetValue(name, out r)) { cache[name] = null; return null; }
            b = new Bitmap(r.W, r.H, PixelFormat.Format32bppPArgb);
            using (Graphics gg = Graphics.FromImage(b)) gg.DrawImage(_atlasBmp, new Rectangle(0, 0, r.W, r.H), new Rectangle(r.X, r.Y, r.W, r.H), GraphicsUnit.Pixel);
            if (flip) b.RotateFlip(RotateFlipType.RotateNoneFlipX);
            cache[name] = b;
            return b;
        }

        private static Color Hash(string s, int alpha)
        {
            uint h = 2166136261u; foreach (char c in s) h = (h ^ c) * 16777619u;
            return Color.FromArgb(alpha, 90 + (int)(h & 127), 90 + (int)((h >> 8) & 127), 90 + (int)((h >> 16) & 127));
        }

        /// <summary>오브젝트 하나를 그린다. me 가 있으면 영웅이 이 오브젝트 그림 뒤(위쪽)에 서 있을 때 반투명하게 한다(FadeWhenBehind 템플릿만).</summary>
        public void DrawObject(IGfx g, ViewState v, int index, Entity me, long now)
        {
            MapObject o = _map.Objects[index];
            ObjectTemplate t;
            if (!_map.Templates.TryGetValue(o.Template, out t)) return;
            float w = t.Width * o.Scale, h = t.Height * o.Scale, l = -t.PivotX * w, tp = -t.PivotY * h;
            PointF[] p = _corner;                                                                  // 0 왼쪽 위, 1 오른쪽 위, 2 왼쪽 아래, 3 오른쪽 아래
            for (int i = 0; i < 4; ++i)
            {
                float rx, ry; ColliderMath.Rotate(l + ((i & 1) != 0 ? w : 0f), tp + ((i & 2) != 0 ? h : 0f), o.Rotation, out rx, out ry);
                p[i] = new PointF(v.ToScreenX(o.X + rx), v.ToScreenY(o.Y + ry));
            }
            float sx = v.ToScreenX(o.X), sy = v.ToScreenY(o.Y), foot = t.FootRadius * o.Scale * (float)v.Scale;
            if (IsBuilding(t.Sprite))                                                              // 가판/집: 그림 밑변을 따라 넓게 깔리는 그림자(떠 보이지 않게 땅에 붙인다)
            {
                float bw = p[1].X - p[0].X, bh = p[2].Y - p[0].Y;
                ShadowStyle.Base(g, _res, (p[0].X + p[1].X) / 2f, p[2].Y - bh * 0.05f, bw * 0.5f, bh * 0.05f, 96f);          // 그림 맨 아래가 아니라 실제 밑동선(그림 높이의 약 95%)에 맞추고, 몸체가 윗부분을 덮어 앞쪽에 얇은 띠만 보이게 한다
            }
            else if (!NoShadow(t.Sprite))                                                              // 발밑 + 오른쪽 아래로 드리우는 그림자: 영웅/나무와 같은 색, 방향(존 분위기와 시간대를 따른다)
            {
                float half = Math.Max(foot * 1.15f, (p[1].X - p[0].X) * 0.2f);
                float shy = sy;
                if (!t.FadeWhenBehind) shy = Math.Min(sy, Math.Max(p[2].Y, p[3].Y) - 0.46f * half);                   // 바위/덤불/소품: 그림자의 아랫단이 그림 밑동보다 조금만 나오게 올린다(밑동 아래로 크게 삐져나오면 물체가 떠 보인다)
                ShadowStyle.Object(g, _res, sx, shy, half, Math.Min((p[2].Y - p[0].Y) * 0.28f, half * 2.4f), 46f);
            }

            Bitmap sp = Sprite(t.Sprite, o.Flip);
            if (sp != null)
            {
                bool fade = t.FadeWhenBehind && me != null && me.Y < o.Y && me.Y > _by0[index] && me.X >= _bx0[index] && me.X <= _bx1[index];
                float sway = (o.Rotation == 0f || o.Rotation == 360f) && !fade ? Sway(t.Sprite, o, p[2].Y - p[0].Y, now) : 0f;
                if (sway != 0f)
                {
                    _tri[0] = new PointF(p[0].X + sway, p[0].Y); _tri[1] = new PointF(p[1].X + sway, p[1].Y); _tri[2] = p[2];          // 윗변만 밀어 뿌리는 두고 윗부분이 흔들린다
                    g.DrawImage(sp, _tri);
                }
                else if (o.Rotation == 0f || o.Rotation == 360f)
                {
                    RectangleF dest = new RectangleF(p[0].X, p[0].Y, p[1].X - p[0].X, p[2].Y - p[0].Y);
                    g.DrawImage(sp, dest, new RectangleF(0, 0, sp.Width, sp.Height), GraphicsUnit.Pixel, fade ? _fadeAttr : null);
                }
                else { _tri[0] = p[0]; _tri[1] = p[1]; _tri[2] = p[2]; g.DrawImage(sp, _tri); }          // 회전은 평행사변형으로(반투명은 생략)
                return;
            }
            // 그림이 없으면 색 사각형(에디터와 같은 색)
            _poly[0] = p[0]; _poly[1] = p[1]; _poly[2] = p[3]; _poly[3] = p[2];
            g.FillPolygon(_res.Brush(Hash(o.Template, 190)), _poly);
            g.DrawPolygon(_res.Pen(Color.FromArgb(150, 0, 0, 0), 1f), _poly);
        }

        /// <summary>바닥에 붙은 작은 장식은 그림자를 그리지 않는다.</summary>
        private static bool IsBuilding(string sprite) { return sprite.StartsWith("shop_") || sprite.StartsWith("house_"); }

        private static bool NoShadow(string sprite) { return sprite == "tuft" || sprite == "mushrooms" || sprite.StartsWith("flowers_") || sprite == "campfire"; }

        /// <summary>바람에 흔들리는 식물의 윗변 가로 이동량(화면 픽셀). 나무/덤불/풀/꽃만, 높이에 비례하고 오브젝트마다 위상이 다르다. 0 이면 흔들리지 않는다.</summary>
        private static float Sway(string sprite, MapObject o, float heightPx, long now)
        {
            float amp;
            if (sprite.StartsWith("tree_")) amp = 0.012f; else if (sprite.StartsWith("pine_")) amp = 0.008f; else if (sprite.StartsWith("bamboo_")) amp = 0.02f;
            else if (sprite == "tuft" || sprite.StartsWith("flowers_")) amp = 0.07f; else if (sprite.StartsWith("bush_")) amp = 0.02f;
            else return 0f;
            double ph = o.X * 0.37 + o.Y * 0.21;
            float gust = (float)(Math.Sin(now / 1100.0 + ph) * 0.7 + Math.Sin(now / 430.0 + ph * 2.1) * 0.3);
            return gust * amp * heightPx;
        }

        /// <summary>광원 오브젝트(가로등/모닥불) 목록. 보이는 영역과 겹치는 것만.</summary>
        public void CollectLights(float wx0, float wy0, float wx1, float wy1, List<int> into)
        {
            if (_lightObjs == null)
            {
                _lightObjs = new List<int>();
                for (int i = 0; i < _map.Objects.Count; ++i) { string n = _map.Objects[i].Template; if (n == "campfire" || n == "lamp") _lightObjs.Add(i); }
            }
            for (int k = 0; k < _lightObjs.Count; ++k)
            {
                MapObject o = _map.Objects[_lightObjs[k]];
                if (o.X >= wx0 && o.X <= wx1 && o.Y >= wy0 && o.Y <= wy1) into.Add(_lightObjs[k]);
            }
        }
        private List<int> _lightObjs;

        public void Dispose()
        {
            foreach (Baked b in _chunks.Values) b.Bmp.Dispose();
            _chunks.Clear();
            if (_cosmos != null) { _cosmos.Dispose(); _cosmos = null; }
            foreach (Bitmap b in _sprites.Values) if (b != null) b.Dispose();
            foreach (Bitmap b in _spritesFlip.Values) if (b != null) b.Dispose();
            _sprites.Clear(); _spritesFlip.Clear();
            if (_atlasBmp != null) { _atlasBmp.Dispose(); _atlasBmp = null; }
            if (_wrapAttr != null) _wrapAttr.Dispose();
            if (_fadeAttr != null) _fadeAttr.Dispose();
        }
    }
}
