using System;
using GameViewer.App.Forest;
using Core.Gfx;

namespace GameViewer.Tests
{
    /// <summary>존 원근 카메라: CPU 투영/역투영/국소 근사와 GL 행렬이 같은 식인지, 목표점에서 기존 2D 와 같은 배율인지.</summary>
    public static class ZoneCameraTests
    {
        static ZoneCamera Make(float tx, float ty, float scale, int w, int h)
        {
            ZoneCamera c = new ZoneCamera(); c.TargetX = tx; c.TargetY = ty; c.Scale = scale; c.Width = w; c.Height = h; c.Update(); return c;
        }

        public static void Basics()
        {
            ZoneCamera c = Make(500f, 400f, 20f, 1280, 800);
            float sx, sy, k;
            T.Check(c.Project(500f, 400f, 0f, out sx, out sy, out k), "target projects");
            T.Near(640, sx, 0.01, "target at screen center x"); T.Near(400, sy, 0.01, "target at screen center y"); T.Near(20, k, 0.01, "scale at target equals Scale");
            c.Project(510f, 400f, 0f, out sx, out sy, out k);
            T.Near(640 + 200, sx, 0.5, "10 units right = 200 px at target depth");
            float sx2, sy2, k2; c.Project(500f, 410f, 0f, out sx2, out sy2, out k2);
            T.Check(sy2 > 400f, "south (+y) is lower on screen");
            T.Check(k2 > k - 1e-4f, "nearer ground (south) is larger"); 
            c.Project(500f, 390f, 0f, out sx2, out sy2, out k2); T.Check(sy2 < 400f && k2 < 20f, "north ground is higher and smaller");
            c.Project(500f, 400f, 2f, out sx2, out sy2, out k2); T.Check(sy2 < 400f, "height lifts the point up on screen");
        }

        public static void RoundTrip()
        {
            ZoneCamera c = Make(1234f, 777f, 17f, 1600, 900);
            Random r = new Random(5); float worst = 0f;
            for (int i = 0; i < 2000; ++i)
            {
                float wx = 1234f + (float)(r.NextDouble() * 80 - 40), wy = 777f + (float)(r.NextDouble() * 50 - 25);
                float sx, sy, k, bx, by;
                if (!c.Project(wx, wy, 0f, out sx, out sy, out k)) continue;
                T.Check(c.Unproject(sx, sy, out bx, out by), "unproject hits ground");
                worst = Math.Max(worst, Math.Max(Math.Abs(bx - wx), Math.Abs(by - wy)));
            }
            T.Check(worst < 0.02f, "project/unproject round trip error " + worst);
            // 높이가 있는 점도 같은 높이 평면으로 되돌아온다
            float px, py, pk, ux, uy; c.Project(1240f, 780f, 1.7f, out px, out py, out pk);
            c.UnprojectAt(px, py, 1.7f, out ux, out uy); T.Near(1240, ux, 0.02, "height plane round trip x"); T.Near(780, uy, 0.02, "height plane round trip y");
            T.Check(!c.Unproject(800f, -9000f, out ux, out uy), "a ray above the horizon does not hit the ground");
        }

        public static void MatrixMatchesProject()
        {
            ZoneCamera c = Make(300f, 200f, 25f, 1280, 720);
            float[] m = c.ViewProj(); float worst = 0f;
            Random r = new Random(9);
            for (int i = 0; i < 1000; ++i)
            {
                float wx = 300f + (float)(r.NextDouble() * 60 - 30), wy = 200f + (float)(r.NextDouble() * 40 - 25), wz = (float)(r.NextDouble() * 4);
                float sx, sy, k; if (!c.Project(wx, wy, wz, out sx, out sy, out k)) continue;
                float w; V3 p = Mat4.Transform(m, new V3(wx, wy, wz), out w);
                float nx = p.X / w, ny = p.Y / w, nz = p.Z / w;
                float gx = (nx * 0.5f + 0.5f) * 1280f, gy = (1f - (ny * 0.5f + 0.5f)) * 720f;
                worst = Math.Max(worst, Math.Max(Math.Abs(gx - sx), Math.Abs(gy - sy)));
                T.Check(nz > -1f && nz < 1f, "depth inside clip range");
            }
            T.Check(worst < 0.05f, "GL matrix agrees with CPU projection, worst px " + worst);
        }

        public static void LocalApproximation()
        {
            ZoneCamera c = Make(0f, 0f, 20f, 1280, 800);
            float sx, sy, k, ky; T.Check(c.Local(0f, 0f, out sx, out sy, out k, out ky), "local at target");
            T.Near(20, k, 0.01, "local k at target"); T.Near(c.GroundKy, ky, 0.02, "ky near target is sin(elevation)");
            // 국소 직교(가운데 + k + ky)로 가까운 점을 투영한 값이 실제 투영과 거의 같다.
            // 세로(y) 방향으로 떨어진 점은 화면 가장자리에서 가로로 약간 밀린다(수렴, 좌우 20unit 에서 unit 당 약 4px) - 이 근사는 그 밀림을 무시한다.
            float worstY = 0f, worstX = 0f, worstShear = 0f;
            for (float wy = -15f; wy <= 15f; wy += 5f)
                for (float wx = -20f; wx <= 20f; wx += 10f)
                {
                    float lx, ly, lk, lky; if (!c.Local(wx, wy, out lx, out ly, out lk, out lky)) continue;
                    foreach (float[] d in new float[][] { new float[] { 0.8f, 0f }, new float[] { 0f, 0.8f }, new float[] { -0.6f, 0.6f } })
                    {
                        float ax = lx + d[0] * lk, ay = ly + d[1] * lk * lky;
                        float rx, ry, rk; c.Project(wx + d[0], wy + d[1], 0f, out rx, out ry, out rk);
                        worstY = Math.Max(worstY, Math.Abs(ay - ry));
                        if (d[1] == 0f) worstX = Math.Max(worstX, Math.Abs(ax - rx)); else worstShear = Math.Max(worstShear, Math.Abs(ax - rx));
                    }
                }
            T.Check(worstY < 1.5f, "local approximation: vertical error under 1.5 px for 1-unit objects, worst " + worstY);
            T.Check(worstX < 0.5f, "local approximation: lateral error under 0.5 px, worst " + worstX);
            T.Check(worstShear < 6f, "local approximation: convergence shear bounded, worst " + worstShear);
        }

        public static void LocalViewIsExactAtItsPoint()
        {
            ZoneCamera c = Make(50f, 60f, 22f, 1280, 800);
            Random r = new Random(3);
            for (int i = 0; i < 500; ++i)
            {
                float wx = 50f + (float)(r.NextDouble() * 70 - 35), wy = 60f + (float)(r.NextDouble() * 50 - 28);
                float cx, cy, sc, ky; if (!c.LocalView(wx, wy, out cx, out cy, out sc, out ky)) continue;
                float sx = (wx - cx) * sc + c.Width * 0.5f, sy = (wy - cy) * sc * ky + c.Height * 0.5f;      // ViewState.ToScreenX/Y 와 같은 식
                float px, py, pk; c.Project(wx, wy, 0f, out px, out py, out pk);
                T.Near(px, sx, 0.01, "local view x equals projection"); T.Near(py, sy, 0.01, "local view y equals projection");
                T.Near(pk, sc, 1e-3, "local scale equals projection scale");
                float bx = (px - c.Width * 0.5f) / sc + cx, by = (py - c.Height * 0.5f) / (sc * ky) + cy;       // ViewState.ToWorldX/Y 와 같은 식
                T.Near(wx, bx, 0.01, "local view inverse x"); T.Near(wy, by, 0.01, "local view inverse y");
            }
        }

        public static void GroundBoundsCoverScreen()
        {
            ZoneCamera c = Make(100f, 100f, 20f, 1280, 800);
            float x0, y0, x1, y1; c.GroundBounds(300f, out x0, out y0, out x1, out y1);
            T.Check(x0 < 100f - 20f && x1 > 100f + 20f && y0 < 100f - 10f && y1 > 100f + 10f, "bounds surround the target: " + x0 + "," + y0 + " .. " + x1 + "," + y1);
            T.Check(x1 - x0 < 400f && y1 - y0 < 400f, "bounds are of walkable size");
            // 화면 모서리 네 곳이 모두 경계 안에 떨어진다
            float[] xs = { 0f, 1280f, 0f, 1280f }, ys = { 0f, 0f, 800f, 800f };
            for (int i = 0; i < 4; ++i) { float wx, wy; if (c.Unproject(xs[i], ys[i], out wx, out wy)) T.Check(wx >= x0 - 0.01f && wx <= x1 + 0.01f && wy >= y0 - 0.01f && wy <= y1 + 0.01f, "corner " + i + " inside bounds"); }
        }
    }
}
