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
        public List<RoutePoint> Find(float sx, float sy, float tx, float ty)
        {
            List<RoutePoint> r = FindCore(sx, sy, tx, ty);
            if (r != null || _pad <= TightPad) return r;
            if (_tight == null) _tight = new RoutePlanner(_blocks, _minX, _minY, _maxX, _maxY, TightPad);
            return _tight.FindCore(sx, sy, tx, ty);          // 넉넉한 길이 없으면(빽빽한 숲) 좁은 길이라도 찾는다. 길이 아주 없을 때만 null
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
