//***************************************************************************
// PandaTroop.cs : 숲길 가에서 지내는 아기 판다 10마리. 어디에 누가 있고 지금 무엇을 하는지(시간 t 의 함수)를 정한다.
//   대나무를 먹는 5마리(모델 panda_eat)와 노는 5마리(모델 panda_play).
//   모델은 뼈대 없는 정적 메시라서 움직임은 "몸 전체 변환 + 머리 변환" 두 행렬로 만든다:
//     몸: 이동, 방향, 앞뒤로 굴림(pitch), 좌우 기울임(roll), 찌그러짐(squash), 뜀(hop)   머리: 끄덕임(nod), 두리번(yaw), 갸웃(tilt) — 목 둘레에서 부드럽게 넘어간다.
//   땅에는 "받침점"(PandaMesh.Support)의 가장 낮은 점이 닿게 높이를 맞춘다. 굴러도 파묻히거나 뜨지 않는다.
//   상태를 저장하지 않고 t 로만 계산하므로 몇 번을 다시 그려도 같은 장면이고, GL 없이 테스트할 수 있다.
//   판다가 서는 자리는 나무를 심지 않고 비워 둔다(ForestWorld.Generate 가 Clearings 를 쓴다).
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    public sealed class PandaTroop
    {
        public const int PandaCount = 10;
        public const int Eat = 0, Play = 1;              // 판다 종류(PandaAssets.Of 의 번호이기도 하다)
        public const float EatHeight = 0.72f;            // 몸 높이(m). 대나무 잎은 이보다 조금 더 솟는다
        public const float PlayHeight = 0.64f;
        public const float ClearingRadius = 1.9f;        // 판다 무리 둘레로 나무를 비우는 반지름(m)
        public const float ViewRange = 20f;              // 카메라에서 이보다 먼 판다는 그리지 않는다

        public struct Clearing { public float X, Z, R; }

        enum Role { Eat, PlayPair, PlaySolo, TreeEat, TreePlay }

        struct Group { public float S, Lat; public Role Role; public int Count; }

        // 길을 따라 늘어선 무리. S = 길 위 위치(m), Lat = 길 한가운데에서 옆으로 떨어진 거리(부호 = 어느 쪽). 카메라는 S=0 부터 걸어서 길을 한 바퀴 돈다.
        // 판다가 길가(나무를 비운 자리)에 있어야 로그인 창 양옆으로 보인다. 길 전체에 GroupGap 간격으로, 양옆을 번갈아 두고,
        // 무리 종류는 (둘이 노는 쌍, 둘이 먹기, 혼자 구르기) 순으로 돌려 어느 쪽에나 여러 종류가 나오게 한다.
        public const float FirstS = 6.5f, GroupGap = 7.2f;
        public const int GroupCount = 20;
        static readonly Group[] Groups = MakeGroups();

        static Group[] MakeGroups()
        {
            Group[] g = new Group[GroupCount];
            for (int k = 0; k < GroupCount; ++k)
            {
                int r = k % 3;
                g[k].S = FirstS + k * GroupGap;
                g[k].Lat = ((k & 1) == 0 ? 1f : -1f) * (2.8f + 0.25f * FNoise.Hash01(k, 11, 5));
                g[k].Role = r == 0 ? Role.PlayPair : r == 1 ? Role.Eat : Role.PlaySolo;
                g[k].Count = r == 2 ? 1 : 2;
            }
            return g;
        }

        /// <summary>길 위 s 지점에서 옆으로 lat 만큼 떨어진 자리와, 길 진행 방향(수평 단위 벡터).</summary>
        public static void PathPoint(ForestWorld w, float s, float lat, out float x, out float z, out float tx, out float tz)
        {
            float ax, az, bx, bz; w.PathAt(s, out ax, out az); w.PathAt(s + 0.6f, out bx, out bz);
            tx = bx - ax; tz = bz - az; float l = (float)Math.Sqrt(tx * tx + tz * tz); if (l < 1e-6f) { tx = 1f; tz = 0f; l = 1f; }
            tx /= l; tz /= l;
            x = ax + (-tz) * lat; z = az + tx * lat;
        }

        /// <summary>판다 무리가 서는 자리들(나무를 비울 곳).</summary>
        public static List<Clearing> Clearings(ForestWorld w)
        {
            List<Clearing> list = new List<Clearing>();
            for (int g = 0; g < Groups.Length; ++g)
            {
                float x, z, tx, tz; PathPoint(w, Groups[g].S, Groups[g].Lat, out x, out z, out tx, out tz);
                Clearing c; c.X = x; c.Z = z; c.R = ClearingRadius; list.Add(c);
            }
            return list;
        }

        // ------------------------------------------------------------------ 한 프레임의 결과

        /// <summary>한 프레임에 그릴 판다들. 종류별로 인스턴스당 32 float: 몸 행렬 16 + 머리 행렬 16(열 우선). GPU 인스턴스 버퍼에 그대로 올린다.</summary>
        public sealed class FrameData
        {
            public const int Floats = 32, MaxPerKind = 64;
            public readonly float[][] Inst = { new float[MaxPerKind * Floats], new float[MaxPerKind * Floats] };
            public readonly float[][] Hop = { new float[MaxPerKind], new float[MaxPerKind] };      // 땅에서 일부러 띄운 높이(m) - 테스트가 접지를 확인할 때 뺀다
            public readonly float[][] Ground = { new float[MaxPerKind], new float[MaxPerKind] };    // 그 자리 땅 높이
            public readonly int[] Count = new int[2];
            public void Clear() { Count[0] = Count[1] = 0; }
            public int Total { get { return Count[0] + Count[1]; } }
        }

        // ------------------------------------------------------------------ 판다 목록
        sealed class Panda
        {
            public int Kind; public Role Role; public int Group; public int Index, Count;     // Index/Count: 무리 안 번호/수
            public float X, Z, Tx, Tz, Nx, Nz, Side;                // 무리 중심, 길 진행 방향(t), 길에 수직(n), 길 어느 쪽인지(+1/-1)
            public float Phase;                                     // 이 판다만의 시간 어긋남(0..1)
            public float GroupPhase;                                // 같은 무리가 함께 쓰는 시간 어긋남(짝이 맞아야 하므로)
            public bool Tree; public float Y, Yaw;                  // 나무 위에 앉은 판다: 앉은 자리의 높이(m)와 바라보는 방향
        }

        private readonly ForestWorld _w;
        private readonly PandaAssets _a;
        private readonly List<Panda> _pandas = new List<Panda>();

        public PandaTroop(ForestWorld w, PandaAssets assets) : this(w, assets, null, null) { }

        /// <summary>layout/perches 가 있으면 길가 나무 위(가지가 갈라지는 자리)에도 판다를 앉힌다. 카메라가 하늘을 올려다볼 때 보인다.</summary>
        public PandaTroop(ForestWorld w, PandaAssets assets, ForestLayout layout, List<ForestMeshes.TreePerch>[] perches)
        {
            _w = w; _a = assets;
            int n = 0;
            for (int g = 0; g < Groups.Length; ++g)
            {
                Group G = Groups[g];
                float x, z, tx, tz; PathPoint(w, G.S, G.Lat, out x, out z, out tx, out tz);
                float side = G.Lat < 0f ? -1f : 1f, nx = -tz, nz = tx, gp = FNoise.Hash01(g, 3, 9);
                for (int i = 0; i < G.Count; ++i)
                {
                    Panda p = new Panda();
                    p.Kind = G.Role == Role.Eat ? Eat : Play; p.Role = G.Role; p.Group = g; p.Index = i; p.Count = G.Count;
                    p.X = x; p.Z = z; p.Tx = tx; p.Tz = tz; p.Nx = nx; p.Nz = nz; p.Side = side;
                    p.Phase = FNoise.Hash01(n, g, 7); p.GroupPhase = gp;
                    _pandas.Add(p); ++n;
                }
            }
            if (layout != null && perches != null) AddTreePandas(w, layout, perches);
        }

        /// <summary>나무 위 판다가 앉는 높이 범위(m): 낮으면 올려다보지 않아도 줄기 위에 걸리고, 너무 높으면 잎에 가린다.</summary>
        public const float TreeMinY = 2.2f, TreeMaxY = 4.0f, TreeStep = 16.0f, TreeSideMin = 2.4f, TreeSideMax = 5.2f;
        /// <summary>나무 위 판다를 땅 판다보다 크게 그리는 배율(멀리서도 알아볼 수 있게).</summary>
        public const float TreeScale = 1.5f;
        /// <summary>판다가 앉는 작은 나무의 크기 배율(큰 나무는 0.85 이상). ForestWorld.Generate 가 이 크기로 길가에 심고, 여기서는 이보다 작은 나무만 고른다.</summary>
        public const float SmallTreeMin = 0.5f, SmallTreeMax = 0.62f, SmallTreeLimit = 0.7f;

        void AddTreePandas(ForestWorld w, ForestLayout layout, List<ForestMeshes.TreePerch>[] perches)
        {
            List<int> used = new List<int>();                                    // 쓴 나무(변종 * 100000 + 번호)
            int n = 0;
            for (float s = FirstS + 3f; s < w.PathLength - 5f; s += TreeStep)
            {
                float px, pz, tx, tz; PathPoint(w, s, 0f, out px, out pz, out tx, out tz);
                float bestScore = float.MaxValue; int bv = -1, bi = -1, bp = -1; float bX = 0, bY = 0, bZ = 0, bYaw = 0;
                for (int v = ForestMeshes.PerchVariant; v <= ForestMeshes.PerchVariant; ++v)         // 판다 전용 나무에만 앉는다
                {
                    List<Inst> list = layout.Trees[v]; List<ForestMeshes.TreePerch> pl = perches[v];
                    for (int i = 0; i < list.Count; ++i)
                    {
                        Inst t = list[i];
                        float dx = t.X - px, dz = t.Z - pz, along = dx * tx + dz * tz, side = Math.Abs(-dx * tz + dz * tx);
                        if (Math.Abs(along) > 3.2f || side < TreeSideMin || side > TreeSideMax) continue;
                        if (t.Scale >= SmallTreeLimit || used.Contains(v * 100000 + i)) continue;       // 작은 나무에만 앉는다
                        float c = (float)Math.Cos(t.Rot), sn = (float)Math.Sin(t.Rot);
                        float tpx = -dx, tpz = -dz, tl = (float)Math.Sqrt(tpx * tpx + tpz * tpz); tpx /= tl; tpz /= tl;      // 나무에서 길 쪽
                        for (int k = 0; k < pl.Count; ++k)
                        {
                            ForestMeshes.TreePerch pc = pl[k];
                            float y = t.Y + pc.Y * t.Scale; if (y < TreeMinY || y > TreeMaxY) continue;
                            float ox = (c * pc.Dx + sn * pc.Dz), oz = (-sn * pc.Dx + c * pc.Dz);                              // 바깥 방향(월드)
                            float face = ox * tpx + oz * tpz; if (face < 0.35f) continue;                                    // 길(카메라) 쪽을 보는 가지만
                            float score = Math.Abs(y - 3.0f) + (1f - face) * 3f + side * 0.15f;
                            if (score < bestScore)
                            {
                                bestScore = score; bv = v; bi = i; bp = k;
                                bX = t.X + (c * pc.X + sn * pc.Z) * t.Scale; bZ = t.Z + (-sn * pc.X + c * pc.Z) * t.Scale; bY = y;
                                float fx = ox + tpx * 0.5f, fz = oz + tpz * 0.5f; bYaw = (float)Math.Atan2(fx, fz);
                            }
                        }
                    }
                }
                if (bv < 0) continue;
                used.Add(bv * 100000 + bi);
                bool eat = (n & 1) == 0;
                Panda p = new Panda();
                p.Kind = eat ? Eat : Play; p.Role = eat ? Role.TreeEat : Role.TreePlay; p.Group = GroupCount + n; p.Index = 0; p.Count = 1;
                p.X = bX; p.Z = bZ; p.Tree = true; p.Y = bY; p.Yaw = bYaw;
                p.Phase = FNoise.Hash01(n, 5, 13); p.GroupPhase = p.Phase;
                _pandas.Add(p); ++n;
            }
            TreeCount = n;
        }

        public int TreeCount;                                        // 나무 위 판다 수(Count 에 들어 있다)

        public int Count { get { return _pandas.Count; } }

        // ------------------------------------------------------------------ 한 프레임
        /// <summary>시각 t(초)의 판다들을 output 에 채운다. eye/fwd = 카메라(멀리 있거나 뒤에 있는 것은 건너뛴다).</summary>
        public void Frame(float t, V3 eye, V3 fwd, FrameData output) { FrameCore(t, eye, fwd, output, true); }

        /// <summary>컬링 없이 열 마리 모두(테스트와 미리보기용). 종류별 순서는 항상 같다.</summary>
        public void FrameAll(float t, FrameData output) { FrameCore(t, default(V3), default(V3), output, false); }

        void FrameCore(float t, V3 eye, V3 fwd, FrameData output, bool cull)
        {
            output.Clear();
            if (_a == null) return;
            for (int i = 0; i < _pandas.Count; ++i)
            {
                Panda p = _pandas[i];
                if (cull && !Visible(p.X, p.Z, eye, fwd)) continue;
                PandaMesh mesh = _a.Of(p.Kind);
                float h = (p.Kind == Eat ? EatHeight : PlayHeight) * (p.Tree ? TreeScale : 1f);
                Pose q;
                switch (p.Role)
                {
                    case Role.Eat: q = EatPose(p, t); break;
                    case Role.PlayPair: q = PairPose(p, t); break;
                    case Role.TreeEat: q = TreeEatPose(p, t); break;
                    case Role.TreePlay: q = TreePlayPose(p, t); break;
                    default: q = SoloPose(p, t, mesh, h); break;
                }
                int k = output.Count[p.Kind]; if (k >= FrameData.MaxPerKind) continue;
                float ground = p.Tree ? p.Y : _w.Height(q.X, q.Z);
                Compose(mesh, h, q, ground, output.Inst[p.Kind], k * FrameData.Floats);
                output.Hop[p.Kind][k] = q.Hop; output.Ground[p.Kind][k] = ground;
                output.Count[p.Kind] = k + 1;
            }
        }

        static bool Visible(float x, float z, V3 eye, V3 fwd)
        {
            float dx = x - eye.X, dz = z - eye.Z, d2 = dx * dx + dz * dz;
            if (d2 > ViewRange * ViewRange) return false;
            float fl = (float)Math.Sqrt(fwd.X * fwd.X + fwd.Z * fwd.Z); if (fl < 1e-4f) return true;
            return (dx * fwd.X + dz * fwd.Z) / fl > -3.5f;       // 카메라 바로 뒤(몇 걸음)까지는 둔다(곁눈질로 보일 수 있다)
        }

        // ------------------------------------------------------------------ 자세 -> 행렬

        public struct Pose
        {
            public float X, Z, Yaw;                          // 자리(월드 xz)와 앞쪽 방향(+z 가 이 방향을 향한다)
            public float Pitch, Roll, Squash, Hop;           // 몸: 앞으로 굴림(rad), 옆 기울임(rad), 납작해짐(0..), 뜀(m)
            public float Nod, HeadYaw, HeadTilt;             // 머리: 끄덕임(+ = 숙임), 두리번, 갸웃(rad)
            public float[] Limb;                             // 팔다리 각도 4개(앞발 x<0, 앞발 x>0, 뒷발 x<0, 뒷발 x>0; PetLimbs.Angles). null 이면 모두 0
        }

        static readonly float[] NoLimb = new float[4];
        static float[] Trans(float x, float y, float z) { float[] m = Mat4.Identity(); m[12] = x; m[13] = y; m[14] = z; return m; }
        static float[] Scl(float x, float y, float z) { float[] m = new float[16]; m[0] = x; m[5] = y; m[10] = z; m[15] = 1f; return m; }
        static float[] RotX(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); float[] m = Mat4.Identity(); m[5] = c; m[6] = s; m[9] = -s; m[10] = c; return m; }
        static float[] RotY(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); float[] m = Mat4.Identity(); m[0] = c; m[2] = -s; m[8] = s; m[10] = c; return m; }
        static float[] RotZ(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); float[] m = Mat4.Identity(); m[0] = c; m[1] = s; m[4] = -s; m[5] = c; return m; }
        static float[] Mul(params float[][] ms) { float[] r = ms[0]; for (int i = 1; i < ms.Length; ++i) r = Mat4.Multiply(r, ms[i]); return r; }

        /// <summary>
        /// 자세 q 의 몸/머리 행렬을 dst[o..o+31] 에 쓴다. 몸 행렬은 땅(ground)에 받침점의 가장 낮은 점이 닿도록 높이를 맞춘다(뜀 q.Hop 만큼 더 띄운다).
        /// 정점의 월드 위치 = Body * lerp(p, Head * p, 머리가중치).
        /// </summary>
        public static void Compose(PandaMesh mesh, float h, Pose q, float ground, float[] dst, int o)
        {
            float k = q.Squash;
            float[] local = Mul(Trans(mesh.PivotX, mesh.PivotY, mesh.PivotZ), RotX(q.Pitch), RotZ(q.Roll), Scl(1f + 0.5f * k, 1f - k, 1f + 0.5f * k), Trans(-mesh.PivotX, -mesh.PivotY, -mesh.PivotZ));
            float[] m0 = Mul(RotY(q.Yaw), Scl(h, h, h), local);                  // 자리(q.X, q.Z)로 옮기기 전: 가장 낮은 점을 구한 뒤 높이를 정한다. 피벗 둘레 회전 때문에 m0 에도 이동 성분이 있다
            float[] head = Mul(Trans(0f, mesh.NeckY, mesh.NeckZ), RotX(q.Nod), RotY(q.HeadYaw), RotZ(q.HeadTilt), Trans(0f, -mesh.NeckY, -mesh.NeckZ));
            float[] mh = Mul(m0, head);                                          // 머리쪽 받침점은 머리 변환까지 받은 뒤의 위치로 잰다
            float low = float.MaxValue; float[] s = mesh.SupportBody;
            for (int i = 0; i < s.Length; i += 3) { float y = m0[1] * s[i] + m0[5] * s[i + 1] + m0[9] * s[i + 2] + m0[13]; if (y < low) low = y; }
            if (mesh.HasLimbs)
            {
                float[] ang = q.Limb ?? NoLimb; s = mesh.SupportLimb;
                for (int i = 0; i < s.Length; i += 5)
                {
                    float lx, ly, lz; mesh.LimbPoint(s[i], s[i + 1], s[i + 2], (int)s[i + 3], s[i + 4], ang, out lx, out ly, out lz);
                    float y = m0[1] * lx + m0[5] * ly + m0[9] * lz + m0[13]; if (y < low) low = y;
                }
            }
            s = mesh.SupportHead;
            for (int i = 0; i < s.Length; i += 3) { float y = mh[1] * s[i] + mh[5] * s[i + 1] + mh[9] * s[i + 2] + mh[13]; if (y < low) low = y; }
            float[] body = Mul(Trans(q.X, ground - low + q.Hop, q.Z), m0);
            Array.Copy(body, 0, dst, o, 16); Array.Copy(head, 0, dst, o + 16, 16);
        }

        /// <summary>정점 v 의 월드 위치(정점 셰이더와 같은 계산). 테스트와 미리보기가 쓴다.</summary>
        public static void Transform(PandaMesh mesh, float[] inst, int o, int v, out float x, out float y, out float z)
        {
            int a = v * PandaMesh.Stride; float px = mesh.V[a], py = mesh.V[a + 1], pz = mesh.V[a + 2], w = mesh.V[a + 8];
            float hx = inst[o + 16] * px + inst[o + 20] * py + inst[o + 24] * pz + inst[o + 28];
            float hy = inst[o + 17] * px + inst[o + 21] * py + inst[o + 25] * pz + inst[o + 29];
            float hz = inst[o + 18] * px + inst[o + 22] * py + inst[o + 26] * pz + inst[o + 30];
            float lx = px + (hx - px) * w, ly = py + (hy - py) * w, lz = pz + (hz - pz) * w;
            x = inst[o] * lx + inst[o + 4] * ly + inst[o + 8] * lz + inst[o + 12];
            y = inst[o + 1] * lx + inst[o + 5] * ly + inst[o + 9] * lz + inst[o + 13];
            z = inst[o + 2] * lx + inst[o + 6] * ly + inst[o + 10] * lz + inst[o + 14];
        }

        // ------------------------------------------------------------------ 움직임
        const float TwoPi = 6.2831853f, Pi = 3.1415927f;
        static float Sm(float x) { x = x < 0f ? 0f : x > 1f ? 1f : x; return x * x * (3f - 2f * x); }
        static float Sin(float x) { return (float)Math.Sin(x); }
        static float Clamp01(float x) { return Mx.Clamp01(x); }
        /// <summary>구간(0..1) 안에서 양 끝이 0 이 되는 부드러운 가중치. 구간 이음매에서 자세가 튀지 않게 한다.</summary>
        static float Env(float f) { return Sm(f / 0.25f) * (1f - Sm((f - 0.75f) / 0.25f)); }

        // 대나무 먹기: 앉아서 오물오물(고개 끄덕임 + 몸 들썩), 가끔 씹기를 멈추고 두리번. 7초 주기.
        Pose EatPose(Panda p, float t)
        {
            Pose q = new Pose();
            float along = p.Count > 1 ? (p.Index == 0 ? -0.70f : 0.70f) : 0f;                 // 둘이 나란히 앉을 때 대나무 잎이 서로 겹치지 않을 만큼 떨어진다
            q.X = p.X + p.Tx * along; q.Z = p.Z + p.Tz * along;
            float fx = -p.Nx * p.Side * 0.85f - p.Tx * 0.5f, fz = -p.Nz * p.Side * 0.85f - p.Tz * 0.5f;          // 길 쪽, 그리고 다가오는 카메라 쪽을 본다
            q.Yaw = (float)Math.Atan2(fx, fz) + (p.Index == 0 ? 0.15f : -0.15f);
            float tt = t + p.Phase * 14f, c = tt % 7f;
            float chew = Sm(c / 0.5f) * (1f - Sm((c - 4.8f) / 0.5f));                    // 0..5 초는 씹고, 그 뒤로 두리번
            float bite = Sin(tt * 13.8f);                                                // 약 2.2Hz
            q.Nod = chew * (0.07f + 0.05f * bite);
            q.Pitch = chew * 0.022f * Sin(tt * 13.8f + 0.7f);
            q.Squash = chew * 0.012f * (0.5f + 0.5f * bite);
            q.Roll = 0.05f * Sin(tt * 0.9f);
            float look = Sin(Pi * Clamp01((c - 5f) / 2f));                               // 5..7 초 사이 한 번 둘러본다
            q.HeadYaw = (p.Index == 0 ? 1f : -1f) * 0.28f * look + 0.05f * chew * Sin(tt * 0.7f);      // 대나무 줄기가 목을 가로질러 있어 크게 돌리면 줄기가 비틀린다
            q.HeadTilt = 0.05f * look;
            return q;
        }

        // 나무 위: 줄기에 등을 기대고 앉아(몸을 살짝 뒤로 젖힌다) 대나무를 씹거나, 두리번거리며 몸을 흔든다.
        public const float TreeLean = -0.22f;

        Pose TreeEatPose(Panda p, float t)
        {
            Pose q = new Pose(); q.X = p.X; q.Z = p.Z; q.Yaw = p.Yaw;
            float tt = t + p.Phase * 14f, c = tt % 7f;
            float chew = Sm(c / 0.5f) * (1f - Sm((c - 4.8f) / 0.5f)), bite = Sin(tt * 13.8f);
            float look = Sin(Pi * Clamp01((c - 5f) / 2f));
            q.Pitch = TreeLean + chew * 0.02f * Sin(tt * 13.8f + 0.7f);
            q.Nod = chew * (0.07f + 0.05f * bite);
            q.Roll = 0.04f * Sin(tt * 0.8f);
            q.HeadYaw = 0.28f * look * (p.Phase < 0.5f ? 1f : -1f) + 0.05f * chew * Sin(tt * 0.7f);
            q.HeadTilt = 0.05f * look;
            return q;
        }

        Pose TreePlayPose(Panda p, float t)
        {
            Pose q = new Pose(); q.X = p.X; q.Z = p.Z; q.Yaw = p.Yaw;
            float tt = t + p.Phase * 12f, c = tt % 6f;
            float e = Env(c / 6f);
            q.Pitch = TreeLean + 0.04f * Sin(tt * 1.3f);
            q.Roll = 0.10f * Sin(tt * 1.1f) + 0.04f * e * Sin(tt * 4.2f);                // 앉아서 좌우로 까딱까딱
            q.HeadYaw = 0.55f * Sin(tt * 0.55f + p.Phase * 6f);                          // 아래를 두리번
            q.Nod = 0.10f + 0.08f * Sin(tt * 0.9f);
            q.HeadTilt = 0.10f * Sin(tt * 0.7f + 1f);
            q.Squash = 0.01f * (1f + Sin(tt * 2.2f));
            return q;
        }

        // 짝 놀이(12초 주기): 앉아서 까딱 -> 서로 향해 공중제비 -> 쿵 부딪혀 튕김 -> 어질어질 -> 뒤뚱뒤뚱 제자리 -> 반대로 공중제비 -> 뒤뚱뒤뚱 돌아와 -> 두리번.
        public const float PairPeriod = 12f, PairGap = 1.2f, TumbleA = 0.36f, BumpA = 0.40f, RecoilA = 0.30f;

        Pose PairPose(Panda p, float t)
        {
            float ux = p.Tx * 0.8f + p.Nx * 0.6f, uz = p.Tz * 0.8f + p.Nz * 0.6f, ul = (float)Math.Sqrt(ux * ux + uz * uz); ux /= ul; uz /= ul;
            float dir = p.Index == 0 ? 1f : -1f;                                         // 첫째는 -u 쪽에서 +u 를 보고, 둘째는 반대
            float fx = ux * dir, fz = uz * dir;
            float hx = p.X - fx * PairGap * 0.5f, hz = p.Z - fz * PairGap * 0.5f;
            Pose q = new Pose(); q.Yaw = (float)Math.Atan2(fx, fz);
            float c = (t + p.GroupPhase * PairPeriod) % PairPeriod, a = 0f;
            if (c < 2.2f)
            {
                float e = Env(c / 2.2f);
                q.Roll = 0.10f * e * Sin(TwoPi * c / 1.6f); q.Nod = 0.10f * e * Sin(TwoPi * c / 1.1f); q.HeadYaw = 0.25f * e * Sin(TwoPi * c / 2.2f);
            }
            else if (c < 3.8f)                                                           // 마주 보고 공중제비
            {
                float f = (c - 2.2f) / 1.6f, e = Sm(f);
                q.Pitch = TwoPi * e; a = TumbleA * e; q.Hop = 0.07f * Sin(Pi * f); q.Nod = -0.15f * Sin(Pi * f);
            }
            else if (c < 4.6f)                                                           // 쿵: 찌그러졌다가 튕겨 나온다
            {
                float f = (c - 3.8f) / 0.8f;
                a = f < 0.3f ? TumbleA + (BumpA - TumbleA) * Sm(f / 0.3f) : BumpA + (RecoilA - BumpA) * Sm((f - 0.3f) / 0.7f);
                q.Squash = 0.14f * Sin(Pi * Math.Min(f / 0.5f, 1f)); q.Pitch = -0.30f * Sin(Pi * Sm(f)); q.Nod = -0.10f * Sin(Pi * f);
            }
            else if (c < 6.0f)                                                           // 어질어질
            {
                float f = (c - 4.6f) / 1.4f, e = Env(f);
                a = RecoilA; q.Roll = 0.14f * e * Sin(TwoPi * (c - 4.6f) / 0.9f); q.HeadYaw = 0.30f * e * Sin(TwoPi * (c - 4.6f) / 1.4f); q.Nod = 0.12f * e * Sin(TwoPi * (c - 4.6f) / 0.7f);
            }
            else if (c < 8.0f)                                                           // 뒤뚱뒤뚱 제자리로
            {
                float f = (c - 6f) / 2f, e = Env(f), wob = Sin(TwoPi * 2.6f * (c - 6f));
                a = RecoilA * (1f - Sm(f)); q.Roll = 0.16f * e * wob; q.Hop = 0.03f * e * Math.Abs(wob); q.HeadYaw = 0.2f * e * Sin(TwoPi * f);
            }
            else if (c < 9.6f)                                                           // 반대로 공중제비
            {
                float f = (c - 8f) / 1.6f, e = Sm(f);
                q.Pitch = -TwoPi * e; a = -TumbleA * e; q.Hop = 0.07f * Sin(Pi * f); q.Nod = -0.15f * Sin(Pi * f);
            }
            else if (c < 11.2f)
            {
                float f = (c - 9.6f) / 1.6f, e = Env(f), wob = Sin(TwoPi * 2.6f * (c - 9.6f));
                a = -TumbleA * (1f - Sm(f)); q.Roll = 0.16f * e * wob; q.Hop = 0.03f * e * Math.Abs(wob);
            }
            else
            {
                float f = (c - 11.2f) / 0.8f, e = Env(f);
                q.HeadYaw = 0.4f * e * Sin(TwoPi * f); q.Nod = 0.08f * e * Sin(TwoPi * 2f * f);
            }
            q.X = hx + fx * a; q.Z = hz + fz * a;
            return q;
        }

        // 혼자 놀기(12초 주기): 두리번 -> 몸을 젖혔다가 -> 한 바퀴 데굴데굴 -> 어질어질 -> 도로 데굴데굴 -> 두리번.
        // 굴러가는 거리는 몸이 한 바퀴 구르는 길이(2 pi R)와 같아서 미끄러지지 않고 진짜로 구르는 것처럼 보인다.
        public const float SoloPeriod = 12f;

        Pose SoloPose(Panda p, float t, PandaMesh mesh, float h)
        {
            float D = TwoPi * mesh.RollRadius * h;
            float fx = -p.Tx, fz = -p.Tz;                                               // 다가오는 카메라 쪽(길 거꾸로)으로 구른다
            float hx = p.X - fx * D * 0.5f, hz = p.Z - fz * D * 0.5f;
            Pose q = new Pose(); q.Yaw = (float)Math.Atan2(fx, fz);
            float c = (t + p.Phase * SoloPeriod) % SoloPeriod, a = 0f;
            if (c < 2.0f) { float f = c / 2f, e = Env(f); q.HeadYaw = 0.4f * e * Sin(TwoPi * f); q.Nod = 0.08f * e * Sin(TwoPi * 2f * f); q.Roll = 0.05f * e * Sin(TwoPi * f); }
            else if (c < 2.6f) { float f = (c - 2f) / 0.6f; q.Pitch = -0.25f * Sin(Pi * f); }
            else if (c < 5.4f) { float f = (c - 2.6f) / 2.8f, e = Sm(f); q.Pitch = TwoPi * e; a = D * e; }
            else if (c < 6.8f)
            {
                float f = (c - 5.4f) / 1.4f, e = Sm(f / 0.1f) * (1f - Sm(f));
                a = D; q.Roll = 0.22f * e * Sin(TwoPi * 1.6f * (c - 5.4f)); q.HeadYaw = 0.4f * e * Sin(TwoPi * 1.2f * (c - 5.4f)); q.Nod = 0.10f * e;
            }
            else if (c < 7.4f) { float f = (c - 6.8f) / 0.6f; a = D; q.Pitch = 0.20f * Sin(Pi * f); }
            else if (c < 10.2f) { float f = (c - 7.4f) / 2.8f, e = Sm(f); q.Pitch = -TwoPi * e; a = D * (1f - e); }
            else { float f = (c - 10.2f) / 1.8f, e = Env(f); q.HeadYaw = -0.4f * e * Sin(TwoPi * f); q.Nod = 0.10f * e * Sin(TwoPi * 1.5f * f); }
            q.X = hx + fx * a; q.Z = hz + fz * a;
            return q;
        }
    }
}
