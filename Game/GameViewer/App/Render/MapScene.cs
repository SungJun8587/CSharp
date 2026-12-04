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
using GameViewer.Core.Logic;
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
        private readonly PointF[] _foundation = new PointF[4];
        private readonly PointF[] _foundationLayer = new PointF[4];

        private sealed class Baked { public Bitmap Bmp; public long Used; }
        private readonly List<KeyValuePair<long, Baked>> _trimCandidates = new List<KeyValuePair<long, Baked>>();
        private readonly Dictionary<long, Baked> _chunks = new Dictionary<long, Baked>();
        private long _tick;
        private int _chunksX, _chunksY;

        private readonly float[] _fadeX0, _fadeY0, _fadeX1;
        private readonly float[] _bx0, _by0, _bx1, _by1;       // 오브젝트별 그림 상자(회전 포함)
        private ImageAttributes _wrapAttr, _fadeAttr;
        private const float ObjectCellSize = 32f;
        private readonly Dictionary<long, List<int>> _objectCells = new Dictionary<long, List<int>>();
        private readonly List<int> _largeObjects = new List<int>();
        private readonly int[] _seen;
        private readonly byte[] _contactKinds; // 0 ordinary, 1 building, 2 natural
        private int _queryStamp;
        private int _particleBudget;
        private WeatherState _environmentWeather;
        public int LastCandidateCount { get; private set; }
        public int LastVisibleCount { get; private set; }
        public double LastCollectMs { get; private set; }
        private static int Cell(float x) => (int)Math.Floor(x / ObjectCellSize);
        private static long CellKey(int x, int y) => ((long)y << 32) | (uint)x;
        private void BuildObjectIndex()
        {
            for (int i = 0; i < _bx0.Length; i++)
            {
                if (float.IsNaN(_bx0[i])) continue;
                int x0 = Cell(_bx0[i]), x1 = Cell(_bx1[i]), y0 = Cell(_by0[i]), y1 = Cell(_by1[i]);
                if ((long)x1-x0 > 15 || (long)y1-y0 > 15) { _largeObjects.Add(i); continue; }
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    long key = CellKey(x,y);
                    if (!_objectCells.TryGetValue(key, out var list)) _objectCells[key] = list = new List<int>();
                    list.Add(i);
                }
            }
        }
        private void TestCandidate(int i, float x0, float y0, float x1, float y1, List<int> into)
        {
            if (_seen[i] == _queryStamp) return;
            _seen[i] = _queryStamp;
            LastCandidateCount++;
            if (float.IsNaN(_bx0[i]) || _bx1[i] < x0 || _bx0[i] > x1 || _by1[i] < y0 || _by0[i] > y1) return;
            into.Add(i);
        }

        public MapScene(MapFile map, string dir, Resources res)
        {
            _map = map; _res = res;
            _provider = TilePixels;
            MapBaker.ChunkCount(map, MapBaker.ChunkTiles, out _chunksX, out _chunksY);
            LoadAtlas(dir);
            int n = map.Objects.Count;
            _contactKinds = new byte[n];
            for (int i = 0; i < n; i++)
                if (map.Templates.TryGetValue(map.Objects[i].Template, out var profile))
                    _contactKinds[i] = HasFoundation(profile.Sprite) ? (byte)1 : HasNaturalContact(profile.Sprite) ? (byte)2 : (byte)0;
            _bx0 = new float[n]; _by0 = new float[n]; _bx1 = new float[n]; _by1 = new float[n];
            for (int i = 0; i < n; ++i)
                if (!ColliderMath.Bounds(map, map.Objects[i], out _bx0[i], out _by0[i], out _bx1[i], out _by1[i])) { _bx0[i] = _by0[i] = _bx1[i] = _by1[i] = float.NaN; }
            _fadeX0 = (float[])_bx0.Clone(); _fadeY0 = (float[])_by0.Clone(); _fadeX1 = (float[])_bx1.Clone();
            // Ground art and soft shadow extend beyond the original sprite bounds.
            for (int i = 0; i < n; i++)
            {
                if (_contactKinds[i] == 0 || float.IsNaN(_bx0[i])) continue;
                MapObject o = map.Objects[i];
                var t = map.Templates[o.Template];
                float pad = (_contactKinds[i] == 1 ? 0.35f : 0.55f) * Math.Max(t.Width, t.Height) * Math.Abs(o.Scale);
                _bx0[i] -= pad; _by0[i] -= pad; _bx1[i] += pad; _by1[i] += pad;
            }
            _seen = new int[n];
            BuildObjectIndex();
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
            if (_chunks.Count <= keep) return;
            _trimCandidates.Clear();
            foreach (var kv in _chunks) if (kv.Value.Used < _tick) _trimCandidates.Add(kv);
            _trimCandidates.Sort((a, b) => a.Value.Used.CompareTo(b.Value.Used));
            foreach (var kv in _trimCandidates)
            {
                if (_chunks.Count <= keep) break;
                kv.Value.Bmp.Dispose(); _chunks.Remove(kv.Key);
            }
            _trimCandidates.Clear();
        }

        /// <summary>
        /// 보이는 지면을 그린다. 보이는 청크는 시간 예산(프레임당 약 10ms, 첫 프레임 60ms) 안에서 모두 굽고, 못 구운 곳과 아주 멀리 축소해 청크가 너무 많은 때는
        /// 개요 그림(칸당 1픽셀)을 바탕으로 깔아 빈칸이 보이지 않게 한다. 남는 시간에는 화면 바로 바깥 청크를 하나 미리 굽는다.
        /// </summary>
        public void DrawEnvironmentGround(IGfx g, ViewState v, long now, WeatherState weather)
        {
            _environmentWeather = weather;
            _particleBudget = v.Settings.Quality == GfxQuality.High ? 384 : v.Settings.Quality == GfxQuality.Medium ? 128 : 0;
            MapEnvironment.Water(g, v, _map, _res, now);
        }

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
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            int offset = into.Count;
            LastCandidateCount = 0;
            if (_queryStamp == int.MaxValue) { Array.Clear(_seen, 0, _seen.Length); _queryStamp = 0; }
            ++_queryStamp;
            int x0 = Cell(wx0), x1 = Cell(wx1), y0 = Cell(wy0), y1 = Cell(wy1);
            // Wide views use the original linear path to avoid excessive empty-cell traversal.
            if ((long)x1-x0 > 64 || (long)y1-y0 > 64 || ((long)x1-x0+1)*((long)y1-y0+1) > _objectCells.Count)
            {
                for (int i = 0; i < _bx0.Length; i++) TestCandidate(i, wx0, wy0, wx1, wy1, into);
            }
            else
            {
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (_objectCells.TryGetValue(CellKey(x,y), out var list))
                        foreach (int i in list) TestCandidate(i, wx0, wy0, wx1, wy1, into);
                foreach (int i in _largeObjects) TestCandidate(i, wx0, wy0, wx1, wy1, into);
                // Preserve original index order, including equal-Y draw ties.
                into.Sort(offset, into.Count-offset, Comparer<int>.Default);
            }
            LastVisibleCount = into.Count-offset;
            LastCollectMs = (System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        }

        public MapObject ObjectAt(int index) { return _map.Objects[index]; }

        private static readonly bool DirectAtlas = Environment.GetEnvironmentVariable("GAMEVIEWER_DIRECT_ATLAS") == "1";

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
            if (_contactKinds[index] == 0)
                DrawMapShadow(g, v, t.Sprite, sx, sy, Math.Abs(w * (float)v.Scale), Math.Abs(h * (float)v.Scale), foot, p);

            // Optional atlas-aware backend; keep painter order, shadows and particles unchanged.
            if (DirectAtlas && g is IMapAtlasGfx atlasGfx && _atlas != null && _atlasBmp != null &&
                !string.IsNullOrEmpty(t.Sprite) && _atlas.Sprites.TryGetValue(t.Sprite, out AtlasRect ar))
            {
                bool fade = t.FadeWhenBehind && me != null && me.Y < o.Y && me.Y > _fadeY0[index] && me.X >= _fadeX0[index] && me.X <= _fadeX1[index];
                bool upright = o.Rotation == 0f || o.Rotation == 360f;
                float sway = upright && !fade && v.Settings.Quality != GfxQuality.Low ? Sway(t.Sprite, o, p[2].Y - p[0].Y, now, v.Settings.Quality) : 0f;
                _tri[0] = new PointF(p[0].X + sway, p[0].Y);
                _tri[1] = new PointF(p[1].X + sway, p[1].Y);
                _tri[2] = p[2];
                if (atlasGfx.TryDrawAtlas(_atlasBmp, new Rectangle(ar.X, ar.Y, ar.W, ar.H), _tri, o.Flip, upright && fade ? _fadeAttr : null))
                {
                    if (!fade && _particleBudget > 0) MapEnvironment.Object(g, v, _res, t.Sprite, o, sx, sy, h * (float)v.Scale, now, _environmentWeather, ref _particleBudget);
                    return;
                }
            }

            Bitmap sp = Sprite(t.Sprite, o.Flip);
            if (sp != null)
            {
                bool fade = t.FadeWhenBehind && me != null && me.Y < o.Y && me.Y > _fadeY0[index] && me.X >= _fadeX0[index] && me.X <= _fadeX1[index];
                float sway = (o.Rotation == 0f || o.Rotation == 360f) && !fade && v.Settings.Quality != GfxQuality.Low ? Sway(t.Sprite, o, p[2].Y - p[0].Y, now, v.Settings.Quality) : 0f;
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
                if (!fade && _particleBudget > 0) MapEnvironment.Object(g, v, _res, t.Sprite, o, sx, sy, h * (float)v.Scale, now, _environmentWeather, ref _particleBudget);
                return;
            }
            // 그림이 없으면 색 사각형(에디터와 같은 색)
            _poly[0] = p[0]; _poly[1] = p[1]; _poly[2] = p[3]; _poly[3] = p[2];
            g.FillPolygon(_res.Brush(Hash(o.Template, 190)), _poly);
            g.DrawPolygon(_res.Pen(Color.FromArgb(150, 0, 0, 0), 1f), _poly);
        }

        // Foundation profiles are normalized atlas coordinates, not collision geometry.
        private static bool HasFoundation(string sprite) => !string.IsNullOrEmpty(sprite) &&
            (sprite.StartsWith("house_", StringComparison.Ordinal) || sprite.StartsWith("shop_", StringComparison.Ordinal));

        public void DrawFoundationShadow(IGfx g, ViewState v, int index)
        {
            MapObject o = _map.Objects[index];
            if (!_map.Templates.TryGetValue(o.Template, out var t) || !HasFoundation(t.Sprite)) return;
            float w = t.Width * o.Scale, h = t.Height * o.Scale;
            if (w <= 0f || h <= 0f || w * v.Scale < 3 || h * v.Scale < 3) return;
            // Front corner and side wall differ between the cottage, long houses and stalls.
            float left = 0.08f, right = 0.94f, back = 0.68f, front = 0.96f, corner = 0.57f;
            if (t.Sprite == "house_k1") { left = 0.09f; right = 0.94f; back = 0.73f; corner = 0.53f; }
            else if (t.Sprite.StartsWith("house_", StringComparison.Ordinal)) { left = 0.04f; right = 0.96f; back = 0.76f; corner = 0.77f; }
            else if (t.Sprite == "shop_cloth" || t.Sprite == "shop_tavern") { back = 0.64f; corner = 0.62f; }
            FoundationPoint(v, o, t, w, h, 0, left, (back + front) * 0.5f);
            FoundationPoint(v, o, t, w, h, 1, 0.46f, back);
            FoundationPoint(v, o, t, w, h, 2, right, (back + front) * 0.5f);
            FoundationPoint(v, o, t, w, h, 3, corner, front);
            float cx = 0f, cy = 0f;
            for (int i = 0; i < 4; i++) { cx += _foundation[i].X * 0.25f; cy += _foundation[i].Y * 0.25f; }
            // Ground art is drawn before the contact shadow, in the same local coordinate space.
            DrawFoundationArt(g, v, o, t, w, h, "ground_foundation_dirt", -0.10f, back - 0.05f, 1.20f, front - back + 0.18f);
            // Entrance/service frontage is measured in unflipped atlas coordinates.
            // Keep the art non-blocking; the existing server collider remains authoritative.
            if (TryEntrance(t.Sprite, out float entrance, out float threshold, out float span))
                DrawFoundationArt(g, v, o, t, w, h, "ground_foundation_steps", entrance - span * 0.5f, threshold, span, 0.16f);
            ShadowStyle.Lit(out int r, out int gg, out int b, out float mul, out float len);
            bool detail = w * v.Scale >= 18;
            if (detail) FoundationLayer(g, cx, cy, 1.24f, 1.42f, 25f * mul, r, gg, b, 0f, 0f);
            FoundationLayer(g, cx, cy, 1.12f, 1.20f, 52f * mul, r, gg, b, 0f, 0f);
            FoundationLayer(g, cx, cy, 1.02f, 1.08f, 105f * mul, r, gg, b, 0f, 0f);
        }

        private static bool TryEntrance(string sprite, out float u, out float q, out float span)
        {
            q = 0.94f; span = 0.30f;
            switch (sprite)
            {
                case "house_k1": u = 0.43f; q = 0.94f; span = 0.28f; return true;
                case "house_k2": u = 0.49f; return true;
                case "house_k3": u = 0.49f; return true;
                case "house_k4": u = 0.49f; return true;
                case "house_k5": u = 0.49f; return true;
                case "shop_alchemy": u = 0.38f; q = 0.93f; span = 0.34f; return true;
                case "shop_armory": u = 0.40f; span = 0.34f; return true;
                case "shop_produce": u = 0.32f; span = 0.38f; return true;
                case "shop_general": u = 0.39f; span = 0.38f; return true;
                default: u = 0f; return false;
            }
        }

        private static bool HasNaturalContact(string sprite) => !string.IsNullOrEmpty(sprite) &&
            (sprite.StartsWith("tree_", StringComparison.Ordinal) || sprite.StartsWith("spring_tree_", StringComparison.Ordinal) ||
             sprite.StartsWith("pine_", StringComparison.Ordinal) || sprite.StartsWith("bamboo_", StringComparison.Ordinal) ||
             sprite.StartsWith("spring_bamboo_", StringComparison.Ordinal) || sprite.StartsWith("rock_", StringComparison.Ordinal) || IsVillageProp(sprite));

        private static bool IsVillageProp(string sprite) => sprite == "fence_h" || sprite == "prop_bench" || sprite == "prop_bench_bush" || sprite == "crate" || sprite == "barrel" || sprite == "lamp" || sprite == "spring_lantern_01" || sprite == "sign";

        public bool HasNaturalContactAt(int index) =>
            _contactKinds[index] == 2;

        public void DrawNaturalContact(IGfx g, ViewState v, int index)
        {
            MapObject o = _map.Objects[index];
            if (!_map.Templates.TryGetValue(o.Template, out var t) || !HasNaturalContact(t.Sprite)) return;
            float w = t.Width * o.Scale, h = t.Height * o.Scale;
            float sw = Math.Abs(w * (float)v.Scale), sh = Math.Abs(h * (float)v.Scale);
            if (sw < 3f || sh < 3f) return;
            bool bamboo = t.Sprite.StartsWith("bamboo_") || t.Sprite.StartsWith("spring_bamboo_");
            bool rock = t.Sprite.StartsWith("rock_");
            if (!IsVillageProp(t.Sprite) && sw >= (bamboo ? 36f : 24f) && v.Scale >= 5)
            {
                float width = bamboo ? 0.58f : rock ? 0.85f : 0.42f;
                float depth = rock ? 0.22f : 0.12f;
                float u = o.Flip ? 1f - t.PivotX : t.PivotX;
                DrawFoundationArt(g, v, o, t, w, h, "ground_foundation_dirt", u - width * 0.5f,
                    t.PivotY - depth * 0.5f, width, depth);
            }
            // Natural types do not use the building corner array.
            DrawMapShadow(g, v, t.Sprite, v.ToScreenX(o.X), v.ToScreenY(o.Y), sw, sh,
                Math.Abs(t.FootRadius * o.Scale * (float)v.Scale), _corner);
        }

        public bool HasFoundationAt(int index)
        {
            return _contactKinds[index] == 1;
        }

        private void DrawFoundationArt(IGfx g, ViewState v, MapObject o, ObjectTemplate t, float w, float h,
            string sprite, float u, float q, float width, float height)
        {
            Bitmap art = Sprite(sprite, o.Flip);
            if (art == null) return;
            if (o.Flip) u = 1f - u - width;
            for (int i = 0; i < 3; i++)
            {
                float px = u + (i == 1 ? width : 0f), py = q + (i == 2 ? height : 0f);
                ColliderMath.Rotate((px - t.PivotX) * w, (py - t.PivotY) * h, o.Rotation, out float rx, out float ry);
                _tri[i] = new PointF(v.ToScreenX(o.X + rx), v.ToScreenY(o.Y + ry));
            }
            g.DrawImage(art, _tri);
        }

        private void FoundationPoint(ViewState v, MapObject o, ObjectTemplate t, float w, float h, int i, float u, float q)
        {
            if (o.Flip) u = 1f - u;
            ColliderMath.Rotate((u - t.PivotX) * w, (q - t.PivotY) * h, o.Rotation, out float rx, out float ry);
            _foundation[i] = new PointF(v.ToScreenX(o.X + rx), v.ToScreenY(o.Y + ry));
        }

        private void FoundationLayer(IGfx g, float cx, float cy, float sx, float sy, float alpha, int r, int gg, int b, float dx, float dy)
        {
            int a = Math.Clamp((int)Math.Round(alpha / 4f) * 4, 0, 255);
            if (a == 0) return;
            for (int i = 0; i < 4; i++)
                _foundationLayer[i] = new PointF(cx + (_foundation[i].X - cx) * sx + dx, cy + (_foundation[i].Y - cy) * sy + dy);
            g.FillPolygon(_res.Brush(a, r, gg, b), _foundationLayer);
        }

        private void DrawMapShadow(IGfx g, ViewState v, string sprite, float x, float y, float w, float h, float foot, PointF[] p)
        {
            if (NoShadow(sprite) || w < 3f || h < 3f) return;
            bool detail = v.Scale >= 5 && w >= 18f;
            bool bamboo = sprite.StartsWith("bamboo_") || sprite.StartsWith("spring_bamboo_");
            bool tree = sprite.StartsWith("tree_") || sprite.StartsWith("spring_tree_") || sprite.StartsWith("pine_");
            if (tree || bamboo)
            {
                float rx = w * (bamboo ? 0.34f : 0.38f);
                if (!bamboo || w >= 18f)
                    ShadowStyle.Canopy(g, _res, x, y, rx, rx * (bamboo ? 0.38f : 0.46f), Math.Min(h * 0.20f, w * 0.48f), 70f, detail);
                float contact = Math.Min(w * 0.30f, Math.Max(foot * 0.85f, w * (bamboo ? 0.19f : 0.10f)));
                ShadowStyle.Contact(g, _res, x, y, contact, contact * (bamboo ? 0.42f : 0.48f), bamboo ? 116f : 108f, detail);
                return;
            }
            if (IsBuilding(sprite))
            {
                // Use the rotated bottom edge, not signed screen width.
                float bx = (p[2].X + p[3].X) * 0.5f;
                float by = (p[2].Y + p[3].Y) * 0.5f;
                float rx = Math.Max(w * 0.20f, Math.Abs(p[3].X - p[2].X) * 0.46f);
                float ry = Math.Max(h * 0.065f, Math.Abs(p[3].Y - p[2].Y) * 0.32f);
                ShadowStyle.Contact(g, _res, bx, by - h * 0.035f, rx, ry, 112f, detail);
                return;
            }
            if (IsVillageProp(sprite))
            {
                bool wide = sprite == "fence_h" || sprite == "prop_bench" || sprite == "prop_bench_bush";
                float rx = w * (wide ? 0.38f : 0.25f);
                ShadowStyle.Contact(g, _res, x, y, rx, rx * (wide ? 0.30f : 0.42f), 98f, detail);
                return;
            }
            bool low = sprite == "summer_moss_pebble" || sprite.StartsWith("rock_") || sprite.StartsWith("bush_") || sprite == "stump" || sprite == "log";
            float radius = Math.Max(w * (low ? 0.33f : 0.20f), Math.Min(foot, w * 0.48f));
            ShadowStyle.Contact(g, _res, x, y - radius * 0.08f, radius, radius * 0.44f, sprite.StartsWith("rock_") ? 104f : low ? 82f : 65f, detail);
        }

        private static bool IsBuilding(string sprite) { return sprite.StartsWith("shop_") || sprite.StartsWith("house_") || sprite == "spring_pavilion_01" || sprite == "spring_fountain_01" || sprite == "training_camp"; }

        private static bool NoShadow(string sprite) { return string.IsNullOrEmpty(sprite) || sprite == "summer_lilypad" || sprite == "summer_wildflower" || sprite == "summer_reed" || sprite == "tuft_summer" || sprite == "mushrooms_summer" || sprite == "tuft" || sprite == "mushrooms" || sprite.StartsWith("flowers_") || sprite.StartsWith("spring_blossom_") || sprite == "spring_flowerbed_01" || sprite == "campfire" || sprite == "training_yard"; }

        /// <summary>바람에 흔들리는 식물의 윗변 가로 이동량(화면 픽셀). 나무/덤불/풀/꽃만, 높이에 비례하고 오브젝트마다 위상이 다르다. 0 이면 흔들리지 않는다.</summary>
        private float Sway(string sprite, MapObject o, float heightPx, long now, GfxQuality quality)
        {
            if (string.IsNullOrEmpty(sprite) || heightPx < 12f || quality == GfxQuality.Low) return 0f;
            float amp, speed;
            if (sprite.StartsWith("bamboo_") || sprite.StartsWith("spring_bamboo_")) { amp = .032f; speed = 1.25f; }
            else if (sprite.StartsWith("tree_") || sprite.StartsWith("spring_tree_")) { amp = .015f; speed = .75f; }
            else if (sprite.StartsWith("pine_")) { amp = .009f; speed = .65f; }
            else if (sprite == "summer_reed") { amp = .055f; speed = 1.3f; }
            else if (sprite == "summer_fern" || sprite == "summer_hydrangea") { amp = .028f; speed = 1f; }
            else if (sprite == "summer_wildflower" || sprite == "tuft_summer" || sprite == "tuft" || sprite.StartsWith("flowers_") || sprite.StartsWith("spring_blossom_") || sprite == "spring_flowerbed_01") { amp = .065f; speed = 1.5f; }
            else if (sprite.StartsWith("bush_")) { amp = .023f; speed = 1f; }
            else return 0f;
            if (quality == GfxQuality.Medium && heightPx < 24f) return 0f;
            double t = now * .001, ph = o.X * .37 + o.Y * .21;
            double wind = MapEnvironment.Wind(o.X, o.Y, now, _environmentWeather);
            double local = Math.Sin(t * speed * 2.1 + ph);
            float lod = Math.Clamp((heightPx - 12f) / 24f, 0f, 1f);
            return Math.Clamp((float)(wind * .75 + local * .25) * amp * heightPx * lod, -12f, 12f);
        }

        /// <summary>광원 오브젝트(가로등/모닥불) 목록. 보이는 영역과 겹치는 것만.</summary>
        public void CollectLights(float wx0, float wy0, float wx1, float wy1, List<int> into)
        {
            if (_lightObjs == null)
            {
                _lightObjs = new List<int>();
                for (int i = 0; i < _map.Objects.Count; ++i) { string n = _map.Objects[i].Template; if (n == "campfire" || n == "lamp" || (_map.Templates.TryGetValue(n, out var t) && (t.Sprite == "spring_lantern_01" || t.Sprite == "lamp" || t.Sprite == "campfire" || (!string.IsNullOrEmpty(t.Sprite) && t.Sprite.StartsWith("house_", StringComparison.Ordinal))))) _lightObjs.Add(i); }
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
