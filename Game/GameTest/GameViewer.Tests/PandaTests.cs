using System;
using System.Collections.Generic;
using System.IO;
using GameViewer.App.Forest;
using Core.Gfx;

namespace GameViewer.Tests
{
    /// <summary>로딩/로그인 배경의 판다 34마리(대나무 먹는 14 + 노는 20, 길 한 바퀴에 걸쳐): 빈터, 모델 파일, 자리와 움직임, 땅 접지, 머리 이음새. (GL 없이 CPU 쪽 계산만 확인한다.)</summary>
    public static class PandaTests
    {
        const float Dt = 1f / 30f;

        /// <summary>Assets\pandas 를 실행 위치에서 위로 올라가며 찾는다(없으면 null: 모델이 필요한 검사는 건너뛴다).</summary>
        static string FindPandaDir()
        {
            string d = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 9 && d != null; ++i, d = Path.GetDirectoryName(d))
            {
                foreach (string rel in new[] { Path.Combine("Assets", "pandas"), Path.Combine("GameViewer", "Assets", "pandas") })
                {
                    string p = Path.Combine(d, rel);
                    if (File.Exists(Path.Combine(p, "panda_eat.pmesh"))) return p;
                }
            }
            return null;
        }

        /// <summary>텍스처 없이 메시만 읽은 판다 둘(그림은 GL 이 있어야 한다).</summary>
        static PandaAssets Meshes()
        {
            string dir = FindPandaDir(); if (dir == null) { Console.WriteLine("  (Assets/pandas 없음: 건너뜀)"); return null; }
            PandaAssets a = new PandaAssets();
            a.Eat = PandaMesh.Parse(File.ReadAllBytes(Path.Combine(dir, "panda_eat.pmesh")));
            a.Play = PandaMesh.Parse(File.ReadAllBytes(Path.Combine(dir, "panda_play.pmesh")));
            return a;
        }

        public static void Clearings()
        {
            foreach (int seed in new[] { 7, 1, 2024 })
            {
                ForestWorld w = new ForestWorld(seed); ForestLayout L = w.Generate();
                T.Eq(PandaTroop.GroupCount, w.Clearings.Count, "one clearing per group (seed " + seed + ")");
                int trees = 0, rocks = 0;
                foreach (PandaTroop.Clearing c in w.Clearings)
                {
                    foreach (List<Inst> l in L.Trees) foreach (Inst i in l) { float dx = i.X - c.X, dz = i.Z - c.Z; if (dx * dx + dz * dz < c.R * c.R) ++trees; }
                    foreach (List<Inst> l in L.Rocks) foreach (Inst i in l) { float dx = i.X - c.X, dz = i.Z - c.Z; if (dx * dx + dz * dz < c.R * c.R) ++rocks; }
                }
                T.Eq(0, trees, "no tree stands in a panda clearing (seed " + seed + ")");
                T.Eq(0, rocks, "no rock stands in a panda clearing (seed " + seed + ")");
                T.Check(L.TreeCount >= 380, "the forest is still dense (" + L.TreeCount + " trees)");
                // 빈터는 길에서 충분히 떨어져(카메라가 지나가며 부딪히지 않게) 있되 너무 멀지 않다
                foreach (PandaTroop.Clearing c in w.Clearings) { float pd = w.PathDistance(c.X, c.Z); T.Check(pd > 2.4f && pd < 3.6f, "clearing sits beside the path (" + pd + " m)"); }
            }
        }

        public static void Mesh()
        {
            string dir = FindPandaDir(); if (dir == null) { Console.WriteLine("  (Assets/pandas 없음: 건너뜀)"); return; }
            foreach (string name in new[] { "panda_eat", "panda_play" })
            {
                PandaMesh m = PandaMesh.Parse(File.ReadAllBytes(Path.Combine(dir, name + ".pmesh")));
                T.Check(m.VertexCount > 5000 && m.IndexCount > 15000 && m.IndexCount % 3 == 0, name + ": a real mesh (" + m.VertexCount + " vertices, " + m.IndexCount / 3 + " triangles)");
                float minY = 1e9f, maxY = -1e9f, minW = 1e9f, maxW = -1e9f, minU = 1e9f, maxU = -1e9f, minV = 1e9f, maxV = -1e9f; int bad = 0, badN = 0;
                for (int v = 0; v < m.VertexCount; ++v)
                {
                    int o = v * PandaMesh.Stride;
                    for (int k = 0; k < PandaMesh.Stride; ++k) if (float.IsNaN(m.V[o + k]) || float.IsInfinity(m.V[o + k])) ++bad;
                    float nl = (float)Math.Sqrt(m.V[o + 3] * m.V[o + 3] + m.V[o + 4] * m.V[o + 4] + m.V[o + 5] * m.V[o + 5]); if (Math.Abs(nl - 1f) > 0.02f) ++badN;
                    minY = Math.Min(minY, m.V[o + 1]); maxY = Math.Max(maxY, m.V[o + 1]);
                    minU = Math.Min(minU, m.V[o + 6]); maxU = Math.Max(maxU, m.V[o + 6]); minV = Math.Min(minV, m.V[o + 7]); maxV = Math.Max(maxV, m.V[o + 7]);
                    minW = Math.Min(minW, m.V[o + 8]); maxW = Math.Max(maxW, m.V[o + 8]);
                }
                T.Eq(0, bad, name + ": every value is finite"); T.Eq(0, badN, name + ": normals are unit length");
                T.Near(0f, minY, 0.02, name + ": feet are at y = 0"); T.Check(maxY > 0.95f && maxY < 1.35f, name + ": about one unit tall (" + maxY + ")");
                T.Check(minU >= -0.001f && maxU <= 1.001f && minV >= -0.001f && maxV <= 1.001f, name + ": uv inside the texture");
                T.Check(minW >= 0f && maxW <= 1f && minW < 0.01f && maxW > 0.99f, name + ": head weights span 0..1 (" + minW + ".." + maxW + ")");
                T.Check(m.NeckY > 0.35f && m.NeckY < 0.65f, name + ": the neck is around the middle (" + m.NeckY + ")");
                T.Check(m.Support.Length / 3 >= 100 && m.Support.Length / 3 <= 6000, name + ": support points (" + m.Support.Length / 3 + ")");
                T.Check(m.RollRadius > 0.2f && m.RollRadius < 0.7f, name + ": roll radius (" + m.RollRadius + ")");
                // 머리 가중치는 위쪽일수록 크다: 발 근처는 0, 머리 꼭대기는 1
                float lowW = 0f, topW = 1f; for (int v = 0; v < m.VertexCount; ++v) { float y = m.V[v * PandaMesh.Stride + 1], w = m.V[v * PandaMesh.Stride + 8]; if (y < 0.2f) lowW = Math.Max(lowW, w); if (y > 0.85f) topW = Math.Min(topW, w); }
                T.Check(lowW < 0.01f, name + ": legs never follow the head (" + lowW + ")"); T.Check(topW > 0.99f, name + ": the top of the head follows the head (" + topW + ")");
                // 텍스처 파일(JPEG 서명)
                byte[] j = File.ReadAllBytes(Path.Combine(dir, name + ".jpg")); T.Check(j.Length > 20000 && j[0] == 0xFF && j[1] == 0xD8, name + ": texture is a JPEG");
            }
            T.Check(File.Exists(Path.Combine(dir, "CREDITS.txt")), "credits file ships with the models");
            // 셰이더의 인스턴스 속성 자리(4..7 몸, 8..11 머리)가 렌더러가 묶는 것과 같다
            T.Check(ForestShaders.PandaVs.Contains("location = 4) in mat4 iBody") && ForestShaders.PandaVs.Contains("location = 8) in mat4 iHead") && ForestShaders.PandaShadowVs.Contains("location = 4) in mat4 iBody"), "panda shaders take the body/head matrices at 4 and 8");
        }

        /// <summary>한 시각의 열 마리를 모은다.</summary>
        static PandaTroop.FrameData Now(PandaTroop troop, float t) { PandaTroop.FrameData f = new PandaTroop.FrameData(); troop.FrameAll(t, f); return f; }

        public static void Troop()
        {
            PandaAssets pa = Meshes(); if (pa == null) return;
            ForestWorld w = new ForestWorld(ForestAssets.DefaultSeed); w.Generate();
            PandaTroop troop = new PandaTroop(w, pa);
            T.Eq(34, troop.Count, "34 baby pandas along the whole path");
            PandaTroop.FrameData f = Now(troop, 3f);
            T.Eq(14, f.Count[PandaTroop.Eat], "14 pandas eat bamboo"); T.Eq(20, f.Count[PandaTroop.Play], "20 pandas play");
            // 첫 몇 초 안에 판다가 보인다(로딩 화면에서 바로 놀고 있어야 한다)
            ForestCamera cam = new ForestCamera(w);
            int seen = 0, frames = 0; PandaTroop.FrameData v = new PandaTroop.FrameData();
            for (float t = 0f; t < 6f; t += 0.5f) { CamPose p = cam.Sample(t); troop.Frame(t, p.Eye, p.Forward, v); ++frames; if (v.Total > 0) ++seen; }
            T.Eq(frames, seen, "pandas are already in range during the first seconds");
            // 길을 한 바퀴 도는 내내 판다가 보이고, 한 번에 너무 많이 그리지도 않는다
            float lap = w.PathLength / ForestCamera.WalkSpeed; int empty = 0, most = 0;
            for (float t = 0f; t < lap; t += 1f) { CamPose p = cam.Sample(t); troop.Frame(t, p.Eye, p.Forward, v); if (v.Total == 0) ++empty; if (v.Total > most) most = v.Total; }
            T.Eq(0, empty, "pandas are in view during the whole lap"); T.Check(most <= 14, "at most a dozen or so pandas in one frame (" + most + ")");
            // 멀리 있는 것은 그리지 않는다
            troop.Frame(0f, new V3(500f, 1.6f, 500f), new V3(1f, 0f, 0f), v);
            T.Eq(0, v.Total, "nothing is drawn when the camera is far away");
            // 같은 시각이면 같은 모습(상태가 없다)
            PandaTroop.FrameData a = Now(troop, 12.34f), b = Now(troop, 12.34f);
            bool same = true; for (int k = 0; k < 2; ++k) for (int i = 0; i < a.Count[k] * PandaTroop.FrameData.Floats; ++i) if (a.Inst[k][i] != b.Inst[k][i]) same = false;
            T.Check(same, "the same time gives the same scene");
            // 판다 없이(모델을 못 읽음) 만들어도 죽지 않고 아무것도 그리지 않는다
            PandaTroop none = new PandaTroop(w, null); none.Frame(1f, new V3(0f, 1.6f, 0f), new V3(1f, 0f, 0f), v); T.Eq(0, v.Total, "no models: no pandas, no crash");
        }

        /// <summary>나무 위에 앉은 판다: 높이/개수, 땅 대신 가지 위 접지, 올려다볼 때 보이는지, 낮은 곳은 올려다보지 않아도 가려지지 않는 범위.</summary>
        public static void TreePandas()
        {
            PandaAssets pa = Meshes(); if (pa == null) return;
            ForestWorld w = new ForestWorld(ForestAssets.DefaultSeed); ForestLayout L = w.Generate();
            List<ForestMeshes.TreePerch>[] perches = new List<ForestMeshes.TreePerch>[ForestLayout.TreeVariants];
            for (int v = 0; v < perches.Length; ++v) { perches[v] = new List<ForestMeshes.TreePerch>(); MeshData tr, lf; ForestMeshes.BuildTree(v, out tr, out lf, perches[v]); T.Check(perches[v].Count >= 6, "tree variant " + v + " has perches (" + perches[v].Count + ")"); }
            PandaTroop troop = new PandaTroop(w, pa, L, perches);
            T.Check(troop.TreeCount >= 3, "pandas sit in trees along the path (" + troop.TreeCount + ")");
            T.Eq(34 + troop.TreeCount, troop.Count, "tree pandas come on top of the 34 on the ground");
            PandaTroop.FrameData f = Now(troop, 5f);
            int bad = 0, sunk = 0; float minG = 1e9f, maxG = -1e9f;
            for (int k = 0; k < 2; ++k)
                for (int i = 0; i < f.Count[k]; ++i)
                {
                    float g = f.Ground[k][i]; PandaMesh m = pa.Of(k); float lo, hi; int nb;
                    Extent(m, f.Inst[k], i * PandaTroop.FrameData.Floats, out lo, out hi, out nb); bad += nb;
                    if (g > PandaTroop.TreeMinY - 0.01f) {   // 땅 판다는 지형 높이, 나무 판다는 가지 높이(4 m 이상)
                         minG = Math.Min(minG, g); maxG = Math.Max(maxG, g); if (Math.Abs(lo - g) > 0.03f) ++sunk; }
                }
            T.Eq(0, bad, "no NaN vertices on tree pandas"); T.Eq(0, sunk, "tree pandas rest on their branch");
            T.Check(minG >= PandaTroop.TreeMinY - 0.01f && maxG <= PandaTroop.TreeMaxY + 0.01f, "tree pandas sit between " + PandaTroop.TreeMinY + " and " + PandaTroop.TreeMaxY + " m (" + minG + ".." + maxG + ")");
            // 나무 위 판다가 시야에 들어온다: 길을 걸을 때(올려다보지 않아도)와 올려다볼 때 모두
            ForestCamera cam = new ForestCamera(w); PandaTroop.FrameData fv = new PandaTroop.FrameData();
            bool Seen(float t, out CamPose cp)
            {
                CamPose c = cam.Sample(t); cp = c;
                troop.Frame(t, c.Eye, c.Forward, fv);
                for (int k = 0; k < 2; ++k)
                    for (int i = 0; i < fv.Count[k]; ++i)
                    {
                        int o = i * PandaTroop.FrameData.Floats; float gy = fv.Ground[k][i]; if (gy < PandaTroop.TreeMinY - 0.01f) continue;
                        float dx = fv.Inst[k][o + 12] - c.Eye.X, dy = fv.Inst[k][o + 13] + 0.3f - c.Eye.Y, dz = fv.Inst[k][o + 14] - c.Eye.Z;
                        V3 right = V3.Cross(c.Forward, c.Up).Normalized();
                        float zf = dx * c.Forward.X + dy * c.Forward.Y + dz * c.Forward.Z; if (zf < 1f) continue;
                        float th = (float)Math.Tan(c.FovY * 0.5f), nx = (dx * right.X + dy * right.Y + dz * right.Z) / zf / (th * 1.6f), ny = (dx * c.Up.X + dy * c.Up.Y + dz * c.Up.Z) / zf / th;   // 가로세로 1.6:1 화면
                        if (Math.Abs(nx) < 0.9f && Math.Abs(ny) < 0.9f) return true;
                    }
                return false;
            }
            int up = 0, upSeen = 0, lvl = 0, lvlSeen = 0; float lap = w.PathLength / ForestCamera.WalkSpeed;
            for (float t = 0f; t < lap * 1.5f; t += 0.5f)
            {
                float lu = ForestCamera.LookUp(t); CamPose c;
                if (lu >= 0.9f) { ++up; if (Seen(t, out c)) ++upSeen; }       // 올려다볼 때는 가지가 시야 아래로 내려가므로 보이는지는 따지지 않는다(걸을 때 보이면 된다)
                else if (lu <= 0.01f && t > 6f) { ++lvl; if (Seen(t, out c)) ++lvlSeen; }
            }
            T.Check(up > 10, "there are look-up moments (" + up + ")");
            T.Check(lvl > 50 && lvlSeen >= lvl * 0.45f, "a tree panda is in view while just walking, no need to look up (" + lvlSeen + "/" + lvl + ")");
        }

        /// <summary>인스턴스 하나의 모든 정점(월드)의 가장 낮은 y 와 가장 높은 y, 그리고 NaN 수.</summary>
        static void Extent(PandaMesh m, float[] inst, int o, out float lo, out float hi, out int bad)
        {
            lo = 1e9f; hi = -1e9f; bad = 0;
            for (int i = 0; i < m.VertexCount; ++i)
            {
                float x, y, z; PandaTroop.Transform(m, inst, o, i, out x, out y, out z);
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) || float.IsInfinity(y)) { ++bad; continue; }
                if (y < lo) lo = y; if (y > hi) hi = y;
            }
        }

        public static void Poses()
        {
            PandaAssets pa = Meshes(); if (pa == null) return;
            ForestWorld w = new ForestWorld(ForestAssets.DefaultSeed); w.Generate();
            PandaTroop troop = new PandaTroop(w, pa);
            float worstLo = 1e9f, worstHi = -1e9f, tallest = 0f; int bad = 0, samples = 0;
            double maxStep = 0; PandaTroop.FrameData prev = null;
            for (float t = 0f; t < 72f; t += Dt)
            {
                PandaTroop.FrameData f = Now(troop, t);
                if ((int)Math.Round(t / Dt) % 5 == 0)
                    for (int k = 0; k < 2; ++k)
                        for (int i = 0; i < f.Count[k]; ++i)
                        {
                            float lo, hi; int bd; Extent(pa.Of(k), f.Inst[k], i * PandaTroop.FrameData.Floats, out lo, out hi, out bd); bad += bd; ++samples;
                            float rel = lo - f.Ground[k][i] - f.Hop[k][i];          // 땅과의 간격(뜀은 뺀다)
                            worstLo = Math.Min(worstLo, rel); worstHi = Math.Max(worstHi, rel); tallest = Math.Max(tallest, hi - f.Ground[k][i]);
                        }
                if (prev != null)       // 한 프레임에 정점이 튀지 않는다(40 번째 정점마다)
                    for (int k = 0; k < 2; ++k)
                        for (int i = 0; i < f.Count[k]; ++i)
                            for (int vtx = 0; vtx < pa.Of(k).VertexCount; vtx += 40)
                            {
                                float x0, y0, z0, x1, y1, z1;
                                PandaTroop.Transform(pa.Of(k), prev.Inst[k], i * PandaTroop.FrameData.Floats, vtx, out x0, out y0, out z0);
                                PandaTroop.Transform(pa.Of(k), f.Inst[k], i * PandaTroop.FrameData.Floats, vtx, out x1, out y1, out z1);
                                double d = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0)); if (d > maxStep) maxStep = d;
                            }
                prev = f;
            }
            T.Check(samples > 1000, "pandas were sampled (" + samples + ")");
            T.Eq(0, bad, "every vertex is finite");
            T.Check(worstLo > -0.012f, "no panda sinks into the ground (lowest " + worstLo + " m)");
            T.Check(worstHi < 0.03f, "no panda floats above the ground except when it hops on purpose (" + worstHi + " m)");
            T.Check(tallest < 1.1f, "no panda is taller than 1.1 m (" + tallest + " m)");
            T.Check(maxStep < 0.12, "poses move smoothly: no popping between frames (largest vertex step " + maxStep + " m per 1/30 s)");
        }

        /// <summary>팔다리(.limbs): 파일이 메시와 맞고, 앉은 자세에서는 그대로이며, 걸을 때 대각선 쌍이 반대로 흔들리고 발이 땅 위에 놓인다.</summary>
        public static void Limbs()
        {
            string dir = FindPandaDir(); if (dir == null) { Console.WriteLine("  (Assets/pandas 없음: 건너뜀)"); return; }
            PandaMesh m = PandaMesh.Parse(File.ReadAllBytes(Path.Combine(dir, "panda_play.pmesh")));
            T.Check(!m.HasLimbs, "no limbs before attaching");
            T.Check(m.TryAttachLimbs(Path.Combine(dir, "panda_play.pmesh")) && m.HasLimbs, "limbs file attaches");
            int[] cnt = new int[5]; for (int i = 0; i < m.VertexCount; ++i) ++cnt[m.LimbId[i]];
            for (int k = 1; k <= 4; ++k) T.Check(cnt[k] > 100 && cnt[k] < m.VertexCount / 4, "limb " + k + " vertex count: " + cnt[k]);
            T.Check(cnt[0] > m.VertexCount / 2, "most vertices stay on the body: " + cnt[0]);
            for (int i = 0; i < m.VertexCount; ++i) if (m.LimbId[i] != 0) T.Check(m.V[i * PandaMesh.Stride + 8] < 0.5f, "limb vertex is not a head vertex");
            T.Check(m.LimbPivot[0] < 0 && m.LimbPivot[3] > 0 && m.LimbPivot[6] < 0 && m.LimbPivot[9] > 0, "limb pivots: arms/legs left and right");
            PandaMesh bad = PandaMesh.Parse(File.ReadAllBytes(Path.Combine(dir, "panda_eat.pmesh")));
            T.Check(!bad.TryAttachLimbs(Path.Combine(dir, "panda_eat.pmesh")) || bad.HasLimbs, "attach is all-or-nothing");
            bool threw = false; try { bad.AttachLimbs(File.ReadAllBytes(Path.Combine(dir, "panda_play.limbs"))); } catch (InvalidDataException) { threw = true; }
            T.Check(threw == (bad.VertexCount != m.VertexCount), "a limbs file for another mesh is rejected");

            float[] ang = new float[13];
            GameViewer.Core.Logic.PetLimbs.Angles(0.05f, 0f, 0f, 1.3f, ang);
            bool still = ang[4] == 1f; for (int i = 0; i < 4; ++i) if (ang[i] != 0) still = false; for (int i = 5; i < 13; ++i) if (ang[i] != 0) still = false;
            T.Check(still, "sitting: limbs untouched");

            // 발 하나의 걸음 모양: 짚는 구간은 일정하게 뒤로 밀려 가고, 내딛는 구간은 이어 받아 앞으로 나가 같은 빠르기로 내려선다. 땅에서는 lift 가 0
            float fx0, fl0, fx1, fl1, fa, fb;
            GameViewer.Core.Logic.PetLimbs.Foot(0f, out fx0, out fl0); GameViewer.Core.Logic.PetLimbs.Foot(1f, out fx1, out fl1);
            T.Check(Math.Abs(fx0 + 1f) < 1e-4f && Math.Abs(fx1 + 1f) < 1e-4f && fl0 == 0f && Math.Abs(fl1) < 1e-4f, "a stride starts and ends at the front of the stance: " + fx0 + ", " + fx1);
            float D = GameViewer.Core.Logic.PetLimbs.Duty, e = 0.001f, xs0, xs1, xl, xw0, xw1, xx;
            GameViewer.Core.Logic.PetLimbs.Foot(D - 2 * e, out xs0, out xl); GameViewer.Core.Logic.PetLimbs.Foot(D - e, out xs1, out xl);
            GameViewer.Core.Logic.PetLimbs.Foot(D + e, out xw0, out xl); GameViewer.Core.Logic.PetLimbs.Foot(D + 2 * e, out xw1, out xl);
            float slopeA = (xs1 - xs0) / e, slopeB = (xw1 - xw0) / e;
            T.Check(Math.Abs(slopeA - 2f / D) < 0.02f && Math.Abs(slopeB - slopeA) < 0.1f * slopeA, "the foot keeps its backward speed when it leaves the ground: " + slopeA + " -> " + slopeB);
            float peak = 0f, prev = -2f; bool mono = true, groundFlat = true, passes = false;
            for (float s = 0f; s < 1f; s += 0.005f)
            {
                GameViewer.Core.Logic.PetLimbs.Foot(s, out xx, out xl);
                if (s < D) { if (xx <= prev) mono = false; prev = xx; if (xl != 0f) groundFlat = false; } else { peak = Math.Max(peak, xl); if (xx < -0.99f) passes = true; }
            }
            T.Check(mono && groundFlat, "stance: the foot moves back steadily and stays on the ground");
            T.Check(peak > 0.95f && peak <= 1.0001f && passes, "swing: the foot is lifted (peak " + peak + ") and goes forward past the front of the stance");

            // 걸음: 대각선 쌍은 거의 같은 때에 내려서고(뒷발이 TrotLag 만큼 늦게), 쌍끼리는 반 주기 어긋난다. 발은 월드 위쪽(몸을 숙인 각도에 맞춘 방향)으로 든다
            float t0, t1, t2, t3, lf0, lf1, lf2, lf3;
            for (float gp = 0.1f; gp < 6.3f; gp += 0.7f)
            {
                GameViewer.Core.Logic.PetLimbs.Angles(1.4f, 1f, 0f, gp, ang);
                float g = gp / 6.2831853f, ex;
                GameViewer.Core.Logic.PetLimbs.Foot(g, out t0, out lf0); GameViewer.Core.Logic.PetLimbs.Foot(g + 0.5f, out t1, out lf1);
                GameViewer.Core.Logic.PetLimbs.Foot(g + 0.5f - GameViewer.Core.Logic.PetLimbs.TrotLag, out t2, out lf2); GameViewer.Core.Logic.PetLimbs.Foot(g - GameViewer.Core.Logic.PetLimbs.TrotLag, out t3, out lf3);
                float armBase = (GameViewer.Core.Logic.PetLimbs.ArmLean - 1.4f) + GameViewer.Core.Logic.PetLimbs.ArmCenter;
                T.Check(Math.Abs(ang[0] - (armBase + GameViewer.Core.Logic.PetLimbs.ArmAmp * t0)) < 1e-4f && Math.Abs(ang[1] - (armBase + GameViewer.Core.Logic.PetLimbs.ArmAmp * t1)) < 1e-4f, "arms follow the foot cycle at gait " + gp);
                T.Check(Math.Abs(ang[3] - (-GameViewer.Core.Logic.PetLimbs.LegTuck + GameViewer.Core.Logic.PetLimbs.LegCenter + GameViewer.Core.Logic.PetLimbs.LegAmp * t3)) < 1e-4f, "the leg of the diagonal pair follows its arm a little later");
                float up = (float)Math.Cos(1.4f), fw = -(float)Math.Sin(1.4f);
                T.Check(ang[5] >= 0f && ang[9] <= 0f && Math.Abs(ang[5] * fw - ang[9] * up) < 1e-5f, "lift points along world up in model space (cos pitch, -sin pitch)");
                T.Check(Math.Abs(ang[5] - GameViewer.Core.Logic.PetLimbs.ArmLiftH * lf0 * up) < 1e-5f && Math.Abs(ang[8] - GameViewer.Core.Logic.PetLimbs.LegLiftH * lf3 * up) < 1e-5f, "lift height follows the swing arc");
                int down = (lf0 == 0f ? 1 : 0) + (lf1 == 0f ? 1 : 0) + (lf2 == 0f ? 1 : 0) + (lf3 == 0f ? 1 : 0);
                T.Check(down >= 2, "at least two feet are on the ground at gait " + gp + " (" + down + ")");
            }

            // 땅 접지: 어느 자세에서도 가장 낮은 정점이 땅(높이 0)에 닿는다
            float[] inst = new float[32];
            for (float gait = 0; gait < 6.3f; gait += 0.9f)
            {
                GameViewer.Core.Logic.PetLimbs.Angles(1.4f, 1f, 0f, gait, ang);
                PandaTroop.Pose q = new PandaTroop.Pose(); q.Pitch = 1.4f; q.Nod = -1.1f; q.Limb = ang;
                PandaTroop.Compose(m, 2.2f, q, 0f, inst, 0);
                float low = float.MaxValue;
                for (int v = 0; v < m.VertexCount; ++v)
                {
                    float x, y, z; int a = v * PandaMesh.Stride;
                    float lx, ly, lz; m.LimbPoint(m.V[a], m.V[a + 1], m.V[a + 2], m.LimbId[v] - 1, m.LimbW[v] / 255f, ang, out lx, out ly, out lz);
                    float hx = inst[16] * lx + inst[20] * ly + inst[24] * lz + inst[28], hy = inst[17] * lx + inst[21] * ly + inst[25] * lz + inst[29], hz = inst[18] * lx + inst[22] * ly + inst[26] * lz + inst[30];
                    float w = m.V[a + 8]; lx += (hx - lx) * w; ly += (hy - ly) * w; lz += (hz - lz) * w;
                    x = inst[0] * lx + inst[4] * ly + inst[8] * lz + inst[12]; y = inst[1] * lx + inst[5] * ly + inst[9] * lz + inst[13]; z = inst[2] * lx + inst[6] * ly + inst[10] * lz + inst[14];
                    if (y < low) low = y;
                }
                T.Check(low > -0.03f && low < 0.12f, "feet rest on the ground at gait " + gait + ": lowest=" + low);
            }
        }

        public static void Rolling()
        {
            PandaAssets pa = Meshes(); if (pa == null) return;
            // 굴리기: 앞으로 한 바퀴, 좌우 기울임, 찌그러짐을 섞어도 모든 정점이 땅 위에 있고 가장 낮은 점이 땅에 닿는다
            float worstLo = 1e9f, worstHi = -1e9f;
            float[] inst = new float[PandaTroop.FrameData.Floats];
            for (int k = 0; k < 2; ++k)
                for (float pitch = 0f; pitch <= 6.29f; pitch += 0.17f)
                    foreach (float roll in new[] { 0f, 0.2f, -0.2f })
                        foreach (float sq in new[] { 0f, 0.14f })
                        {
                            PandaTroop.Pose q = new PandaTroop.Pose(); q.Pitch = pitch; q.Roll = roll; q.Squash = sq; q.Yaw = 0.7f; q.X = 1f; q.Z = -2f;
                            PandaTroop.Compose(pa.Of(k), k == 0 ? PandaTroop.EatHeight : PandaTroop.PlayHeight, q, 0.35f, inst, 0);
                            float lo, hi; int bd; Extent(pa.Of(k), inst, 0, out lo, out hi, out bd);
                            worstLo = Math.Min(worstLo, lo - 0.35f); worstHi = Math.Max(worstHi, lo - 0.35f);
                        }
            T.Check(worstLo > -0.006f, "a tumbling panda is lifted onto the ground, not through it (" + worstLo + ")");
            T.Check(worstHi < 0.012f, "and its lowest point touches the ground (" + worstHi + ")");
            // 굴러가는 거리: 혼자 노는 판다가 구르는 길이는 빈터 안이다
            float D = 6.2831853f * pa.Play.RollRadius * PandaTroop.PlayHeight;
            T.Check(D * 0.5f + 0.4f < PandaTroop.ClearingRadius, "the solo roll stays inside its clearing (" + D + " m)");
            // 머리 이음새: 목을 숙여도 이웃 정점 사이가 크게 늘어나지 않는다(삼각형이 찢어지지 않는다)
            foreach (int k in new[] { 0, 1 })
            {
                PandaMesh m = pa.Of(k);
                PandaTroop.Pose q = new PandaTroop.Pose(); q.Nod = k == 0 ? 0.12f : 0.15f; q.HeadYaw = k == 0 ? 0.33f : 0.40f; q.HeadTilt = k == 0 ? 0.05f : 0f;      // 움직임이 실제로 쓰는 가장 큰 값
                PandaTroop.Compose(m, 1f, q, 0f, inst, 0);
                float[] px = new float[m.VertexCount], py = new float[m.VertexCount], pz = new float[m.VertexCount];
                for (int i = 0; i < m.VertexCount; ++i) PandaTroop.Transform(m, inst, 0, i, out px[i], out py[i], out pz[i]);
                int total = 0, stretched = 0; double worst = 0;
                for (int t = 0; t < m.IndexCount; t += 3)
                    for (int e = 0; e < 3; ++e)
                    {
                        int a = (int)m.I[t + e], b = (int)m.I[t + (e + 1) % 3]; int oa = a * PandaMesh.Stride, ob = b * PandaMesh.Stride;
                        double l0 = Math.Sqrt(Sq(m.V[oa] - m.V[ob]) + Sq(m.V[oa + 1] - m.V[ob + 1]) + Sq(m.V[oa + 2] - m.V[ob + 2]));
                        if (l0 < 0.004) continue;
                        double l1 = Math.Sqrt(Sq(px[a] - px[b]) + Sq(py[a] - py[b]) + Sq(pz[a] - pz[b])); double r = l1 / l0; ++total; if (r > worst) worst = r; if (r > 1.6) ++stretched;
                    }
                T.Check(stretched <= total / 2000 && worst < 2.0, "panda " + k + ": the neck blend does not tear the mesh (" + stretched + " of " + total + " edges stretched over 1.6x, worst " + worst.ToString("0.00") + "x)");
            }
        }

        static double Sq(double x) { return x * x; }

        public static void Pairs()
        {
            PandaAssets pa = Meshes(); if (pa == null) return;
            ForestWorld w = new ForestWorld(ForestAssets.DefaultSeed); w.Generate();
            PandaTroop troop = new PandaTroop(w, pa);
            // 노는 판다 5마리: [0,1] 짝, [2] 혼자, [3,4] 짝. 짝은 부딪히되 겹치지 않고, 한 주기 뒤 제자리로 돌아온다.
            foreach (int a in new[] { 0, 3 })
            {
                double minD = 1e9, maxD = 0;
                for (float t = 0f; t < PandaTroop.PairPeriod; t += Dt)
                {
                    PandaTroop.FrameData f = Now(troop, t); int o0 = a * PandaTroop.FrameData.Floats, o1 = (a + 1) * PandaTroop.FrameData.Floats;
                    float[] s = f.Inst[PandaTroop.Play];
                    // 몸 행렬 이동 성분은 높이 보정이 섞여 있으므로 모델 중심(받침점 평균)의 월드 위치로 잰다
                    float x0, y0, z0, x1, y1, z1; Center(pa.Play, s, o0, out x0, out y0, out z0); Center(pa.Play, s, o1, out x1, out y1, out z1);
                    double d = Math.Sqrt(Sq(x1 - x0) + Sq(z1 - z0)); minD = Math.Min(minD, d); maxD = Math.Max(maxD, d);
                }
                T.Check(minD > 0.30 && minD < 0.55, "pair " + a + ": the two bump but never overlap (closest " + minD.ToString("0.00") + " m)");
                T.Check(maxD < PandaTroop.PairGap + 2f * PandaTroop.TumbleA + 0.1, "pair " + a + ": they stay near each other (farthest " + maxD.ToString("0.00") + " m)");
            }
            // 주기가 정확히 돌아온다: 한 주기 뒤 같은 모습
            PandaTroop.FrameData A = Now(troop, 5.5f), B = Now(troop, 5.5f + 12f * 7f);
            double dev = 0; for (int i = 0; i < 5 * PandaTroop.FrameData.Floats; ++i) { double d = Math.Abs(A.Inst[PandaTroop.Play][i] - B.Inst[PandaTroop.Play][i]); if (d > dev) dev = d; }
            T.Check(dev < 0.02, "play loops every 12 s (deviation " + dev.ToString("0.0000") + ")");
        }

        static void Center(PandaMesh m, float[] inst, int o, out float x, out float y, out float z)
        {
            double sx = 0, sy = 0, sz = 0; int n = 0;
            for (int i = 0; i < m.Support.Length; i += 3)
            {
                float px = m.Support[i], py = m.Support[i + 1], pz = m.Support[i + 2];
                sx += inst[o] * px + inst[o + 4] * py + inst[o + 8] * pz + inst[o + 12]; sy += inst[o + 1] * px + inst[o + 5] * py + inst[o + 9] * pz + inst[o + 13]; sz += inst[o + 2] * px + inst[o + 6] * py + inst[o + 10] * pz + inst[o + 14]; ++n;
            }
            x = (float)(sx / n); y = (float)(sy / n); z = (float)(sz / n);
        }
    }
}
