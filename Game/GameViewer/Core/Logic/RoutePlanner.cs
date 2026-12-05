//***************************************************************************
// RoutePlanner.cs : 장애물(나무/바위/물)을 피해 가는 경로 계산 (UI 비의존).
// 서버는 영웅 이동을 직선으로만 검사해서 가는 길에 나무가 있으면 그 앞에서 멈춘다. 그래서 먼 곳으로 달릴 때는
// 이 계획기로 경유점을 먼저 구하고, 경유점마다 직선으로 이동을 요청한다(각 구간은 장애물 + 여유 폭 밖이라 서버가 줄이지 않는다).
// 성긴 격자(Cell)에 장애물을 Pad 만큼 키워 칠한 뒤 8방향 A* 로 찾고, 직선으로 이어지는 구간을 합쳐 경유점 수를 줄인다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;

namespace GameViewer.Core.Logic
{
    public struct RoutePoint
    {
        public float X, Y;
        public RoutePoint(float x, float y) { X = x; Y = y; }
    }

    public sealed class RoutePlanner
    {
        public const float Cell = 2f;           // 계산 격자 한 칸(unit)
        public const float Pad = 1.0f;          // 장애물을 키우는 여유 폭(서버의 몸 크기 여유 0.5 보다 넉넉하게)
        public const float TightPad = 0.45f;    // 빽빽한 숲에서 넉넉한 길이 없을 때만 쓰는 좁은 여유 폭(서버의 몸 크기 여유 0.5 에 거의 붙는다)

        private readonly float _minX, _minY, _maxX, _maxY, _pad;
        private readonly IList<BlockRow> _blocks;
        private RoutePlanner _tight;            // 넉넉한 길을 못 찾았을 때 쓰는 좁은 여유 폭 계획기(처음 필요할 때 만든다)
        private readonly int _w, _h;
        private readonly byte[] _blocked;       // 1 = 지나갈 수 없음
        private float[] _cost; private int[] _from, _stamp; private int _gen;      // 경로 탐색 작업 배열(호출마다 새로 잡지 않고 세대 번호로 비운다. 한 스레드에서만 쓴다)

        public RoutePlanner(IList<BlockRow> blocks, float minX, float minY, float maxX, float maxY) : this(blocks, minX, minY, maxX, maxY, Pad) { }

        private RoutePlanner(IList<BlockRow> blocks, float minX, float minY, float maxX, float maxY, float pad)
        {
            _blocks = blocks; _maxX = maxX; _maxY = maxY; _pad = pad;
            _minX = minX; _minY = minY;
            _w = Math.Max(1, (int)Math.Ceiling((maxX - minX) / Cell) + 1);
            _h = Math.Max(1, (int)Math.Ceiling((maxY - minY) / Cell) + 1);
            _blocked = new byte[_w * _h];
            for (int i = 0; i < blocks.Count; ++i) Paint(blocks[i]);
        }

        public int Width { get { return _w; } }
        public int Height { get { return _h; } }

        private int CellX(float x) { return (int)Math.Floor((x - _minX) / Cell); }
        private int CellY(float y) { return (int)Math.Floor((y - _minY) / Cell); }

        private void Paint(BlockRow b)
        {
            float x0, y0, x1, y1;
            if (b.IsCircle) { x0 = b.X - b.R - _pad; y0 = b.Y - b.R - _pad; x1 = b.X + b.R + _pad; y1 = b.Y + b.R + _pad; }
            else { x0 = b.X - _pad; y0 = b.Y - _pad; x1 = b.X + b.W + _pad; y1 = b.Y + b.H + _pad; }
            int cx0 = Math.Max(0, CellX(x0)), cx1 = Math.Min(_w - 1, CellX(x1)), cy0 = Math.Max(0, CellY(y0)), cy1 = Math.Min(_h - 1, CellY(y1));
            for (int cy = cy0; cy <= cy1; ++cy)
                for (int cx = cx0; cx <= cx1; ++cx)
                {
                    // 칸(사각형)이 키운 장애물과 겹치면 막는다
                    float rx0 = _minX + cx * Cell, ry0 = _minY + cy * Cell, rx1 = rx0 + Cell, ry1 = ry0 + Cell;
                    bool hit;
                    if (b.IsCircle)
                    {
                        float nx = Math.Max(rx0, Math.Min(b.X, rx1)), ny = Math.Max(ry0, Math.Min(b.Y, ry1));
                        float dx = nx - b.X, dy = ny - b.Y, rr = b.R + _pad;
                        hit = dx * dx + dy * dy < rr * rr;
                    }
                    else hit = rx1 > x0 && rx0 < x1 && ry1 > y0 && ry0 < y1;
                    if (hit) _blocked[cy * _w + cx] = 1;
                }
        }

        /// <summary>이 점이 지나갈 수 없는 칸(장애물 + 여유 폭 안, 월드 바깥)인지.</summary>
        public bool IsBlocked(float x, float y)
        {
            int cx = CellX(x), cy = CellY(y);
            if (cx < 0 || cy < 0 || cx >= _w || cy >= _h) return true;
            return _blocked[cy * _w + cx] != 0;
        }

        /// <summary>두 점을 잇는 직선이 막히지 않는지. 출발점에서 skipNear 안쪽은 보지 않는다(장애물 가장자리에 붙어 서 있어도 빠져나갈 수 있게).</summary>
        public bool LineClear(float x0, float y0, float x1, float y1, float skipNear)
        {
            float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(1, (int)Math.Ceiling(len / (Cell * 0.5f)));
            for (int i = 1; i <= n; ++i)
            {
                float t = i / (float)n, px = x0 + dx * t, py = y0 + dy * t;
                if (t * len <= skipNear) continue;
                if (IsBlocked(px, py)) return false;
            }
            return true;
        }

        /// <summary>(sx,sy) 에서 (tx,ty) 까지 경유점 목록(출발점 제외, 도착점 포함). 길이 없으면 null. 목적지가 막힌 칸이면 가장 가까운 빈 칸까지 간다.</summary>
        /// <summary>서버가 계획한 구간을 줄였을 때(위치 보정 Blocked) 다시 짜는 길: 서버 판정과 같은 격자 대신 장애물을 1.0 키운 성긴 격자로 먼저 찾아 모퉁이에서 넉넉히 떨어진 길을 만든다. 못 찾으면 보통 계획으로 돌아간다.</summary>
        public List<RoutePoint> FindSafe(float sx, float sy, float tx, float ty)
        {
            if (_fine == null) BuildFine();
            List<RoutePoint> r = FindCore(sx, sy, tx, ty);
            if (r != null)
            {
                float px = sx, py = sy; bool ok = true;
                for (int i = 0; i < r.Count && ok; ++i) { ok = FineClearR(px, py, r[i].X, r[i].Y); px = r[i].X; py = r[i].Y; }       // 성긴 격자의 첫 구간은 시작 근처를 느슨하게 보므로 서버 격자로 다시 확인한다
                if (ok) return r;
            }
            return Find(sx, sy, tx, ty);
        }

        /// <summary>같은 자리에서 위치 보정이 되풀이될 때 빠져나가는 점: 둘레 여덟 방향 1.5~4.5 떨어진 점 가운데 서버 칸 기준으로 갈 수 있고 목적지에 가장 가까운 점(skipX/skipY 방향은 이미 막힌 쪽이라 뺀다). 없으면 false.</summary>
        public bool Detour(float sx, float sy, float tx, float ty, float skipX, float skipY, out RoutePoint p)
        {
            if (_fine == null) BuildFine();
            p = new RoutePoint(sx, sy); float best = float.MaxValue; bool found = false;
            float sl = (float)Math.Sqrt((skipX - sx) * (skipX - sx) + (skipY - sy) * (skipY - sy));
            for (int k = 0; k < 8; ++k)
            {
                double a = k * Math.PI / 4.0; float ux = (float)Math.Cos(a), uy = (float)Math.Sin(a);
                if (sl > 0.01f && ((skipX - sx) * ux + (skipY - sy) * uy) / sl > 0.7f) continue;
                for (float r = 4.5f; r >= 1.5f; r -= 1.5f)
                {
                    float x = sx + ux * r, y = sy + uy * r;
                    if (!FineFree(FX(x), FY(y)) || !FineClearR(sx, sy, x, y)) continue;
                    float d = (x - tx) * (x - tx) + (y - ty) * (y - ty);
                    if (d < best) { best = d; p = new RoutePoint(x, y); found = true; }
                    break;
                }
            }
            return found;
        }

        public List<RoutePoint> Find(float sx, float sy, float tx, float ty)
        {
            List<RoutePoint> fine = FindFine(sx, sy, tx, ty);          // 서버와 같은 1칸 격자로 먼저 찾는다(서버가 줄이지 않는 길)
            if (fine != null) return fine;
            List<RoutePoint> r = FindCore(sx, sy, tx, ty);
            if (r != null || _pad <= TightPad) return r;
            if (_tight == null) _tight = new RoutePlanner(_blocks, _minX, _minY, _maxX, _maxY, TightPad);
            return _tight.FindCore(sx, sy, tx, ty);          // 넉넉한 길이 없으면(빽빽한 숲) 좁은 길이라도 찾는다. 길이 아주 없을 때만 null
        }

        public bool CanTraverse(float sx, float sy, float tx, float ty)
        {
            if (!float.IsFinite(sx) || !float.IsFinite(sy) || !float.IsFinite(tx) || !float.IsFinite(ty)) return false;
            if (sx < _minX || sy < _minY || sx >= _maxX || sy >= _maxY || tx < _minX || ty < _minY || tx >= _maxX || ty >= _maxY) return false;
            if (_fine == null) BuildFine();
            return FineFree(FX(tx), FY(ty)) && FineClearR(sx, sy, tx, ty);
        }

        public List<RoutePoint> FindVerified(float sx, float sy, float tx, float ty)
        {
            var path = FindSafe(sx, sy, tx, ty);
            if (path == null) return null;
            foreach (var pt in path)
            {
                if (!CanTraverse(sx, sy, pt.X, pt.Y)) return null;
                sx = pt.X; sy = pt.Y;
            }
            return path;
        }

        private List<RoutePoint> FindCore(float sx, float sy, float tx, float ty)
        {
            List<RoutePoint> res = new List<RoutePoint>();
            if (LineClear(sx, sy, tx, ty, 3f)) { res.Add(new RoutePoint(tx, ty)); return res; }

            int s = NearestFree(CellX(sx), CellY(sy), 4), g = NearestFree(CellX(tx), CellY(ty), 8);
            if (s < 0 || g < 0) return null;
            if (_cost == null) { _cost = new float[_w * _h]; _from = new int[_w * _h]; _stamp = new int[_w * _h]; }
            if (++_gen == int.MaxValue) { Array.Clear(_stamp, 0, _stamp.Length); _gen = 1; }
            float[] cost = _cost; int[] from = _from, stamp = _stamp; int gen = _gen;          // stamp[i] == gen 인 칸만 이번 탐색에서 값이 있다
            PriorityQueue<int, float> open = new PriorityQueue<int, float>();
            stamp[s] = gen; cost[s] = 0f; from[s] = -1; open.Enqueue(s, Heur(s, g));
            bool found = false;
            int gx = g % _w, gy = g / _w;
            while (open.TryDequeue(out int cur, out float pr))
            {
                if (cur == g) { found = true; break; }
                int cx = cur % _w, cy = cur / _w;
                if (pr - Heur(cur, g) > cost[cur] + 0.001f) continue;        // 낡은 항목
                for (int dy = -1; dy <= 1; ++dy)
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= _w || ny >= _h) continue;
                        int ni = ny * _w + nx;
                        if (_blocked[ni] != 0) continue;
                        if (dx != 0 && dy != 0 && (_blocked[cy * _w + nx] != 0 || _blocked[ny * _w + cx] != 0)) continue;     // 모서리를 베고 지나가지 않는다
                        float nc = cost[cur] + (dx != 0 && dy != 0 ? 1.4142f : 1f);
                        if (stamp[ni] != gen || nc < cost[ni]) { stamp[ni] = gen; cost[ni] = nc; from[ni] = cur; open.Enqueue(ni, nc + Heur(ni, g)); }
                    }
            }
            if (!found) return null;

            List<RoutePoint> cells = new List<RoutePoint>();
            for (int c = g; c >= 0; c = from[c]) cells.Add(new RoutePoint(_minX + (c % _w + 0.5f) * Cell, _minY + (c / _w + 0.5f) * Cell));
            cells.Reverse();
            cells[0] = new RoutePoint(sx, sy);
            bool targetFree = g == CellY(ty) * _w + CellX(tx);
            if (targetFree) cells[cells.Count - 1] = new RoutePoint(tx, ty);

            // 직선으로 갈 수 있는 가장 먼 점으로 건너뛰어 경유점을 줄인다
            int i0 = 0;
            while (i0 < cells.Count - 1)
            {
                int j = cells.Count - 1;
                while (j > i0 + 1 && !LineClear(cells[i0].X, cells[i0].Y, cells[j].X, cells[j].Y, i0 == 0 ? 3f : 0f)) --j;
                res.Add(cells[j]); i0 = j;
            }
            return res;
        }

        // ----------------------------------------------------------------------------------------
        // 서버 차단 맵과 같은 1칸 격자(서버: 원은 반경+0.5 와 조금이라도 겹치는 칸, 사각형은 사방 0.5 확장)
        // 성긴 격자(Cell=2) 계획은 서버 판정보다 느슨한 곳이 있어, 서버가 한 걸음도 못 가게 거부하고(Blocked) 영웅이 나무 둘레를 맴돌았다.
        // 여기서는 서버가 쓰는 칸을 그대로 칠하고 서버와 같은 격자 순회로 구간을 검사하므로 계획한 구간은 서버가 그대로 받아 준다.
        // ----------------------------------------------------------------------------------------
        public const float ServerMargin = 0.5f;     // 서버 BlockMap.DefaultMargin 과 같은 값
        private const int FineMaxNodes = 250000;

        private byte[] _fine; private int _fw, _fh;
        private float[] _fcost; private int[] _ffrom, _fstamp; private int _fgen;

        private void BuildFine()
        {
            _fw = Math.Max(1, (int)Math.Ceiling(_maxX - _minX)); _fh = Math.Max(1, (int)Math.Ceiling(_maxY - _minY));
            _fine = new byte[_fw * _fh];
            for (int i = 0; i < _blocks.Count; ++i)
            {
                BlockRow b = _blocks[i];
                if (b.IsCircle)
                {
                    double r = b.R + ServerMargin;
                    if (!(r > 0)) continue;
                    int x0 = FX(b.X - r), x1 = FX(b.X + r), y0 = FY(b.Y - r), y1 = FY(b.Y + r);
                    for (int iy = y0; iy <= y1; ++iy)
                    {
                        double cy0 = _minY + iy, ny = Math.Min(Math.Max(b.Y, cy0), cy0 + 1);
                        for (int ix = x0; ix <= x1; ++ix)
                        {
                            double cx0 = _minX + ix, nx = Math.Min(Math.Max(b.X, cx0), cx0 + 1);
                            double dx = nx - b.X, dy = ny - b.Y;
                            if (dx * dx + dy * dy < r * r) _fine[iy * _fw + ix] = 1;
                        }
                    }
                }
                else
                {
                    double rx = b.X - ServerMargin, ry = b.Y - ServerMargin, rw = b.W + 2.0 * ServerMargin, rh = b.H + 2.0 * ServerMargin;
                    if (!(rw > 0) || !(rh > 0)) continue;
                    double ex = rx + rw, ey = ry + rh;
                    if (ex <= _minX || ey <= _minY || rx >= _maxX || ry >= _maxY) continue;
                    double eps = 1e-6;
                    int x0 = FX(rx), y0 = FY(ry), x1 = Math.Max(x0, FX(ex - eps)), y1 = Math.Max(y0, FY(ey - eps));
                    for (int iy = y0; iy <= y1; ++iy)
                        for (int ix = x0; ix <= x1; ++ix) _fine[iy * _fw + ix] = 1;
                }
            }
        }

        private int FX(double x) { double v = Math.Floor(x - _minX); return (int)Math.Min(Math.Max(v, 0.0), _fw - 1); }
        private int FY(double y) { double v = Math.Floor(y - _minY); return (int)Math.Min(Math.Max(v, 0.0), _fh - 1); }

        /// <summary>서버 BlockMap.FindHit 과 같은 격자 순회. 시작 칸은 보지 않고, 칸이 막혀 있으면 그 직전에서 막힌 것이다.</summary>
        /// <summary>FineClear 에 더해, 선을 양옆으로 아주 조금(0.04) 옮긴 두 선도 막히지 않아야 한다. 구간이 칸의 모서리를 정확히 스치면, 구간의 중간에서 다시 시작한 서버 판정과 부동소수 오차로 갈릴 수 있어서다.</summary>
        private bool FineClearR(float x0, float y0, float x1, float y1)
        {
            if (!FineClear(x0, y0, x1, y1)) return false;
            float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.0001f) return true;
            float ox = -dy / len * 0.04f, oy = dx / len * 0.04f;
            return FineClear(x0 + ox, y0 + oy, x1 + ox, y1 + oy) && FineClear(x0 - ox, y0 - oy, x1 - ox, y1 - oy);
        }

        private bool FineClear(float x0, float y0, float x1, float y1)
        {
            double dx = (double)x1 - x0, dy = (double)y1 - y0;
            if (dx == 0.0 && dy == 0.0) return true;
            int cx = FX(x0), cy = FY(y0), endX = FX(x1), endY = FY(y1);
            if (cx == endX && cy == endY) return true;
            const double kInf = double.PositiveInfinity;
            int stepX = dx > 0.0 ? 1 : -1, stepY = dy > 0.0 ? 1 : -1;
            double deltaX = dx != 0.0 ? 1.0 / Math.Abs(dx) : kInf, deltaY = dy != 0.0 ? 1.0 / Math.Abs(dy) : kInf;
            double maxX = kInf, maxY = kInf;
            if (dx != 0.0) maxX = (_minX + (stepX > 0 ? cx + 1 : cx) - x0) / dx;
            if (dy != 0.0) maxY = (_minY + (stepY > 0 ? cy + 1 : cy) - y0) / dy;
            int limit = Math.Abs(endX - cx) + Math.Abs(endY - cy);
            for (int i = 0; i < limit; ++i)
            {
                double t;
                if (maxX < maxY) { t = maxX; maxX += deltaX; cx += stepX; }
                else { t = maxY; maxY += deltaY; cy += stepY; }
                if (t > 1.0 || cx < 0 || cy < 0 || cx >= _fw || cy >= _fh) return true;
                if (_fine[cy * _fw + cx] != 0) return false;
            }
            return true;
        }

        private bool FineFree(int cx, int cy) { return cx >= 0 && cy >= 0 && cx < _fw && cy < _fh && _fine[cy * _fw + cx] == 0; }

        /// <summary>서버 칸 기준 경로. 시작 칸이 막혀 있어도(장애물 가장자리에 끼어 있어도) 이웃 빈 칸으로 빠져나가고, 길이 없거나 탐색이 너무 크면 null.</summary>
        private List<RoutePoint> FindFine(float sx, float sy, float tx, float ty)
        {
            if (_fine == null) BuildFine();
            List<RoutePoint> res = new List<RoutePoint>();
            if (FineClearR(sx, sy, tx, ty)) { res.Add(new RoutePoint(tx, ty)); return res; }

            int scx = FX(sx), scy = FY(sy);
            int gcx = FX(tx), gcy = FY(ty);
            if (!FineFree(gcx, gcy))
            {
                // 목적지가 막힌 칸이면 가장 가까운 빈 칸으로(몬스터가 나무 속에 있을 때)
                int bx = -1, by = -1; float bd = float.MaxValue;
                for (int r = 1; r <= 8 && bx < 0; ++r)
                    for (int dy = -r; dy <= r; ++dy)
                        for (int dx = -r; dx <= r; ++dx)
                        {
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || !FineFree(gcx + dx, gcy + dy)) continue;
                            float d = dx * dx + dy * dy; if (d < bd) { bd = d; bx = gcx + dx; by = gcy + dy; }
                        }
                if (bx < 0) return null;
                gcx = bx; gcy = by;
            }
            int s = scy * _fw + scx, g = gcy * _fw + gcx;
            if (_fcost == null) { _fcost = new float[_fw * _fh]; _ffrom = new int[_fw * _fh]; _fstamp = new int[_fw * _fh]; }
            if (++_fgen == int.MaxValue) { Array.Clear(_fstamp, 0, _fstamp.Length); _fgen = 1; }
            float[] cost = _fcost; int[] from = _ffrom, stamp = _fstamp; int gen = _fgen;
            PriorityQueue<int, float> open = new PriorityQueue<int, float>();
            stamp[s] = gen; cost[s] = 0f; from[s] = -1; open.Enqueue(s, FineHeur(scx, scy, gcx, gcy));
            bool found = false; int expanded = 0;
            while (open.TryDequeue(out int cur, out float pr))
            {
                if (cur == g) { found = true; break; }
                if (++expanded > FineMaxNodes) return null;
                int cx = cur % _fw, cy = cur / _fw;
                if (pr - FineHeur(cx, cy, gcx, gcy) > cost[cur] + 0.001f) continue;
                for (int dy = -1; dy <= 1; ++dy)
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (!FineFree(nx, ny)) continue;
                        if (dx != 0 && dy != 0 && (!FineFree(nx, cy) || !FineFree(cx, ny))) continue;     // 모서리를 베고 지나가지 않는다
                        int ni = ny * _fw + nx;
                        float nc = cost[cur] + (dx != 0 && dy != 0 ? 1.4142f : 1f);
                        if (stamp[ni] != gen || nc < cost[ni]) { stamp[ni] = gen; cost[ni] = nc; from[ni] = cur; open.Enqueue(ni, nc + FineHeur(nx, ny, gcx, gcy)); }
                    }
            }
            if (!found) return null;

            List<RoutePoint> cells = new List<RoutePoint>();
            for (int c = g; c >= 0; c = from[c]) cells.Add(new RoutePoint(_minX + c % _fw + 0.5f, _minY + c / _fw + 0.5f));
            cells.Reverse();                                   // cells[0] = 시작 칸 중심(같은 칸 안이라 항상 갈 수 있다)
            bool exactGoal = g == FY(ty) * _fw + FX(tx);
            if (exactGoal) cells[cells.Count - 1] = new RoutePoint(tx, ty);

            float px = sx, py = sy; int i0 = -1;               // 직선으로 갈 수 있는 가장 먼 점으로 건너뛴다
            while (i0 < cells.Count - 1)
            {
                int j = cells.Count - 1;
                while (j > i0 + 1 && !FineClearR(px, py, cells[j].X, cells[j].Y)) --j;
                res.Add(cells[j]); px = cells[j].X; py = cells[j].Y; i0 = j;
            }
            return res;
        }

        // ----------------------------------------------------------------------------------------
        // 트인 길 고르기: 같은 목적지라도 나무가 빽빽한 곳을 돌아가고, 흙/돌/다리 같은 길 타일이 있으면 그 위로 간다.
        // 성긴 격자(Cell)마다 비용 = 1 + DensityCost x (둘레에서 막힌 칸의 비율), 길 타일이면 RoadCost 배(싼 길)로 A* 를 돌린 뒤,
        // 그 길을 따라 서버가 받아 주는(FineClear) 가장 먼 점을 다음 경유점으로 돌려준다. 격자 경로 자체는 서버 판정이 아니라 안내선일 뿐이라
        // 실제로 걸을 구간은 항상 FineClear 로 다시 확인한다.
        // ----------------------------------------------------------------------------------------
        public const float DensityCost = 3.0f;      // 막힌 칸이 가득한 곳은 4 배 비싸다
        public const float RoadCost = 0.6f;         // 길 타일은 40% 싸다(길로 조금 돌아가도 이득)
        public const float DensityRadius = 2.5f;    // 밀도를 보는 반경(unit)
        private const int ScenicMaxNodes = 120000;

        private Func<float, float, bool> _isRoad;
        private int[] _sat;                         // 서버 칸 격자의 누적합(막힌 칸 수). 밀도를 O(1)로 구한다

        /// <summary>길 타일 판별을 정한다(월드 좌표 -> 길인가).</summary>
        public void SetRoad(Func<float, float, bool> isRoad) { _isRoad = isRoad; }

        public bool IsRoad(float x, float y) { return _isRoad != null && _isRoad(x, y); }

        private void EnsureSat()
        {
            if (_sat != null) return;
            if (_fine == null) BuildFine();
            int w = _fw + 1;
            _sat = new int[w * (_fh + 1)];
            for (int y = 0; y < _fh; ++y)
            {
                int row = 0;
                for (int x = 0; x < _fw; ++x)
                {
                    row += _fine[y * _fw + x];
                    _sat[(y + 1) * w + x + 1] = _sat[y * w + x + 1] + row;
                }
            }
        }

        /// <summary>점 둘레(한 변 2r 의 정사각형)에서 막힌 칸의 비율(0 = 탁 트임, 1 = 꽉 참).</summary>
        public float Density(float x, float y, float r)
        {
            EnsureSat();
            int x0 = FX(x - r), x1 = FX(x + r), y0 = FY(y - r), y1 = FY(y + r), w = _fw + 1;
            int area = (x1 - x0 + 1) * (y1 - y0 + 1);
            int sum = _sat[(y1 + 1) * w + x1 + 1] - _sat[y0 * w + x1 + 1] - _sat[(y1 + 1) * w + x0] + _sat[y0 * w + x0];
            return area > 0 ? sum / (float)area : 1f;
        }

        /// <summary>이 점을 지나는 데 드는 비용 배율(트인 평지 1, 빽빽한 숲 4, 길 RoadCost).</summary>
        public float StepCost(float x, float y)
        {
            if (IsRoad(x, y)) return RoadCost;
            return 1f + DensityCost * Density(x, y, DensityRadius);
        }

        private bool CoarseFree(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= _w || cy >= _h) return false;
            int fx = cx * (int)Cell, fy = cy * (int)Cell;
            for (int dy = 0; dy < (int)Cell; ++dy)
                for (int dx = 0; dx < (int)Cell; ++dx)
                    if (!FineFree(fx + dx, fy + dy)) return false;
            return true;
        }

        /// <summary>
        /// 목적지까지 트인 길(밀도/길 타일 비용)을 따라 갈 때의 다음 경유점. 서버가 그대로 받아 주는 직선 구간(maxLeg 이내)만 돌려준다.
        /// 길을 못 찾거나 첫 걸음도 직선으로 갈 수 없으면 false(호출자가 평소 계획기를 쓴다).
        /// </summary>
        public bool ScenicStep(float sx, float sy, float tx, float ty, float maxLeg, out float wx, out float wy)
        {
            wx = tx; wy = ty;
            if (_fine == null) BuildFine();
            EnsureSat();
            int scx = Math.Max(0, Math.Min(_w - 1, CellX(sx))), scy = Math.Max(0, Math.Min(_h - 1, CellY(sy)));
            int gcx = Math.Max(0, Math.Min(_w - 1, CellX(tx))), gcy = Math.Max(0, Math.Min(_h - 1, CellY(ty)));
            if (!CoarseFree(gcx, gcy))
            {
                int bx = -1, by = -1; float bd = float.MaxValue;
                for (int r = 1; r <= 4 && bx < 0; ++r)
                    for (int dy = -r; dy <= r; ++dy)
                        for (int dx = -r; dx <= r; ++dx)
                        {
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || !CoarseFree(gcx + dx, gcy + dy)) continue;
                            float d = dx * dx + dy * dy; if (d < bd) { bd = d; bx = gcx + dx; by = gcy + dy; }
                        }
                if (bx < 0) return false;
                gcx = bx; gcy = by;
            }
            int s = scy * _w + scx, g = gcy * _w + gcx;
            if (_cost == null) { _cost = new float[_w * _h]; _from = new int[_w * _h]; _stamp = new int[_w * _h]; }
            if (++_gen == int.MaxValue) { Array.Clear(_stamp, 0, _stamp.Length); _gen = 1; }
            float[] cost = _cost; int[] from = _from, stamp = _stamp; int gen = _gen;
            PriorityQueue<int, float> open = new PriorityQueue<int, float>();
            float minStep = Math.Min(1f, RoadCost);                 // 한 걸음 비용의 하한(휴리스틱이 넘지 않게)
            stamp[s] = gen; cost[s] = 0f; from[s] = -1; open.Enqueue(s, Heur(s, g) * minStep);
            bool found = false; int expanded = 0;
            while (open.TryDequeue(out int cur, out float pr))
            {
                if (cur == g) { found = true; break; }
                if (++expanded > ScenicMaxNodes) return false;
                int cx = cur % _w, cy = cur / _w;
                if (pr - Heur(cur, g) * minStep > cost[cur] + 0.001f) continue;
                for (int dy = -1; dy <= 1; ++dy)
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (!CoarseFree(nx, ny)) continue;
                        if (dx != 0 && dy != 0 && (!CoarseFree(nx, cy) || !CoarseFree(cx, ny))) continue;
                        int ni = ny * _w + nx;
                        float step = (dx != 0 && dy != 0 ? 1.4142f : 1f) * StepCost(_minX + (nx + 0.5f) * Cell, _minY + (ny + 0.5f) * Cell);
                        float nc = cost[cur] + step;
                        if (stamp[ni] != gen || nc < cost[ni]) { stamp[ni] = gen; cost[ni] = nc; from[ni] = cur; open.Enqueue(ni, nc + Heur(ni, g) * minStep); }
                    }
            }
            if (!found) return false;

            List<RoutePoint> cells = new List<RoutePoint>(); List<float> costs = new List<float>();
            for (int c = g; c >= 0; c = from[c]) { cells.Add(new RoutePoint(_minX + (c % _w + 0.5f) * Cell, _minY + (c / _w + 0.5f) * Cell)); costs.Add(cost[c]); }
            cells.Reverse(); costs.Reverse();                   // cells[0] = 시작 칸, costs = 시작에서 그 칸까지 비용(칸 단위)
            bool exactGoal = g == CellY(ty) * _w + CellX(tx);
            if (exactGoal) cells[cells.Count - 1] = new RoutePoint(tx, ty);
            // 안내선을 곧게 편다: 서버가 받아 주는 직선이면서, 그 직선의 비용이 안내선을 따라 간 비용보다 크게 나쁘지 않은 가장 먼 점.
            // (그냥 가장 먼 직선을 고르면 길/트인 곳을 버리고 숲을 가로지른다. 탁 트인 곳이면 목적지로 곧장 가는 한 구간이 된다)
            int best = -1;
            for (int j = cells.Count - 1; j >= 1 && best < 0; --j)
            {
                float ddx = cells[j].X - sx, ddy = cells[j].Y - sy;
                if (ddx * ddx + ddy * ddy > maxLeg * maxLeg) continue;
                if (!FineClear(sx, sy, cells[j].X, cells[j].Y)) continue;
                if (LineCost(sx, sy, cells[j].X, cells[j].Y) <= costs[j] * 1.12f + 0.5f) best = j;
            }
            if (best < 0)
                for (int j = 1; j < cells.Count && best < 0; ++j)          // 먼 점이 다 안 되면 가장 가까운 갈 수 있는 점이라도(첫 걸음)
                    if (FineClear(sx, sy, cells[j].X, cells[j].Y)) best = j;
            if (best < 0) return false;
            wx = cells[best].X; wy = cells[best].Y;
            return true;
        }

        /// <summary>두 점을 직선으로 갈 때의 비용(칸 단위, 격자 경로 비용과 같은 단위): 1.5 unit 마다 StepCost 를 더한다.</summary>
        private float LineCost(float x0, float y0, float x1, float y1)
        {
            float dx = x1 - x0, dy = y1 - y0, len = (float)Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(1, (int)Math.Ceiling(len / 1.5f));
            float sum = 0f;
            for (int i = 0; i < n; ++i) { float t = (i + 0.5f) / n; sum += StepCost(x0 + dx * t, y0 + dy * t); }
            return sum / n * (len / Cell);
        }

        /// <summary>
        /// (cx,cy) 둘레 radius 안에서 가장 트인 서 있을 만한 점(막히지 않은 칸 중 밀도가 낮고, 길 타일이면 더 좋다. 중심에서 멀수록 조금 불리).
        /// 어디에도 없으면 false.
        /// </summary>
        public bool OpenPointNear(float cx, float cy, float radius, out float px, out float py)
        {
            px = cx; py = cy;
            if (_fine == null) BuildFine();
            EnsureSat();
            float bestScore = float.MaxValue; bool any = false;
            const float step = 3f;
            for (float oy = -radius; oy <= radius; oy += step)
                for (float ox = -radius; ox <= radius; ox += step)
                {
                    float x = cx + ox, y = cy + oy;
                    if (ox * ox + oy * oy > radius * radius || x < _minX || y < _minY || x >= _maxX || y >= _maxY) continue;
                    if (!FineFree(FX(x), FY(y))) continue;
                    float score = Density(x, y, DensityRadius + 1.5f) + (IsRoad(x, y) ? -0.15f : 0f) + 0.3f * (float)Math.Sqrt(ox * ox + oy * oy) / Math.Max(1f, radius);
                    if (score < bestScore) { bestScore = score; px = x; py = y; any = true; }
                }
            return any;
        }

        private static float FineHeur(int ax, int ay, int bx, int by)
        {
            float dx = Math.Abs(ax - bx), dy = Math.Abs(ay - by);
            return Math.Max(dx, dy) + 0.4142f * Math.Min(dx, dy);
        }

        private float Heur(int a, int b)
        {
            float dx = Math.Abs(a % _w - b % _w), dy = Math.Abs(a / _w - b / _w);
            return (Math.Max(dx, dy) + 0.4142f * Math.Min(dx, dy));
        }

        private int NearestFree(int cx, int cy, int maxRing)
        {
            cx = Math.Max(0, Math.Min(_w - 1, cx)); cy = Math.Max(0, Math.Min(_h - 1, cy));
            if (_blocked[cy * _w + cx] == 0) return cy * _w + cx;
            for (int r = 1; r <= maxRing; ++r)
            {
                int best = -1; float bd = float.MaxValue;
                for (int dy = -r; dy <= r; ++dy)
                    for (int dx = -r; dx <= r; ++dx)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || ny < 0 || nx >= _w || ny >= _h || _blocked[ny * _w + nx] != 0) continue;
                        float d = dx * dx + dy * dy;
                        if (d < bd) { bd = d; best = ny * _w + nx; }
                    }
                if (best >= 0) return best;
            }
            return -1;
        }
    }
}
