//***************************************************************************
// PandaMesh.cs : 로딩/로그인 배경에 나오는 판다 모델(Assets\pandas\*.pmesh + 같은 이름의 .jpg)을 읽는다.
//   .pmesh 는 Tools\panda_convert\convert_panda.py 가 Sketchfab glTF 에서 만든 단순한 이진 파일이다.
//     "PNDA" u32 버전(1) u32 정점수 u32 인덱스수 / f32 목 y, 목 z, 앞쪽 끝 z / 정점[ 위치3 법선3 uv2 머리가중치1 ] / u32 인덱스[]
//   좌표: 발바닥 y=0, 몸 높이 1.0, xz 는 몸 중심이 원점, 앞쪽이 +z. 머리가중치는 0(몸) .. 1(머리): 목 둘레에서 부드럽게 넘어간다.
//   머리를 몸과 따로 돌리는 것(고개 끄덕임 등)은 정점 셰이더가 하고, 땅 접지 계산에 쓰는 "받침점"(모든 방향의 가장 바깥 정점)도 여기서 만든다.
//   이 파일은 GL/GDI+ 와 무관하다(텍스처 디코딩은 PandaMeshTexture.cs 가 TexDecoder 로 끼운다; 테스트 프로젝트는 그 파일을 뺀다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.IO;

namespace GameViewer.App.Forest
{
    public sealed partial class PandaMesh
    {
        /// <summary>정점 하나의 float 수: 위치3 법선3 uv2 머리가중치1.</summary>
        public const int Stride = 9;

        public float[] V; public uint[] I;
        public int VertexCount, IndexCount;
        public float NeckY, NeckZ, FrontZ;
        /// <summary>몸을 굴릴 때의 회전 중심(모델 좌표)과, 중심에서 받침점까지의 평균 거리(굴러갈 때 한 바퀴에 가는 거리 = 2 pi R).</summary>
        public float PivotX, PivotY, PivotZ, RollRadius;
        /// <summary>어느 방향에서 봐도 가장 낮은 점이 될 수 있는 정점들(xyz 반복). 땅에 닿는 높이를 정점 수만 개 대신 수천 개로 구한다.
        /// 몸쪽(머리가중치 0.5 미만)과 머리쪽(0.5 이상)을 따로 모아, 머리를 숙이거나 돌릴 때도 머리가 땅을 뚫지 않게 한다. Support 는 둘을 합친 것.</summary>
        public float[] Support, SupportBody, SupportHead;
        public static Func<byte[], TexImage> TexDecoder;   // 앱에서만 채워진다(PandaMeshTexture.cs)
        public TexImage Tex;                       // 없으면 null(테스트)

        // ---- 팔다리(펫이 네 발로 걸을 때): .limbs 파일을 붙이면 채워진다(AttachLimbs). 없으면 HasLimbs 는 false 이고 모델은 통짜로만 움직인다.
        /// <summary>정점별 팔다리 번호(0 = 몸/머리, 1..4 = 앞발 x<0, 앞발 x>0, 뒷발 x<0, 뒷발 x>0)와 가중치(0..255 = 0..1).</summary>
        public byte[] LimbId, LimbW;
        /// <summary>팔다리 4개의 회전 중심(xyz x 4). 회전축은 x 축.</summary>
        public float[] LimbPivot;
        /// <summary>팔다리 정점들(x, y, z, 번호-1, 가중치 반복): 땅에 닿는 높이를 팔다리를 돌린 뒤의 위치로 재는 데 쓴다.</summary>
        public float[] SupportLimb;
        public bool HasLimbs { get { return LimbId != null; } }

        /// <summary>.pmesh 와 같은 이름의 .jpg/.png 를 읽는다. 텍스처가 없으면 Tex 는 null.</summary>
        public static PandaMesh Load(string pmeshPath)
        {
            PandaMesh m = Parse(File.ReadAllBytes(pmeshPath));
            string stem = Path.Combine(Path.GetDirectoryName(pmeshPath), Path.GetFileNameWithoutExtension(pmeshPath));
            foreach (string ext in new[] { ".jpg", ".png" })
                if (File.Exists(stem + ext)) { m.Tex = TexDecoder == null ? null : TexDecoder(File.ReadAllBytes(stem + ext)); break; }
            return m;
        }

        public static PandaMesh Parse(byte[] d)
        {
            if (d.Length < 28 || d[0] != (byte)'P' || d[1] != (byte)'N' || d[2] != (byte)'D' || d[3] != (byte)'A') throw new InvalidDataException("판다 메시 형식이 아닙니다.");
            int ver = BitConverter.ToInt32(d, 4), nv = BitConverter.ToInt32(d, 8), ni = BitConverter.ToInt32(d, 12);
            if (ver != 1 || nv <= 0 || ni <= 0 || ni % 3 != 0) throw new InvalidDataException("판다 메시 헤더가 올바르지 않습니다.");
            long need = 28L + (long)nv * Stride * 4 + (long)ni * 4;
            if (d.Length < need) throw new InvalidDataException("판다 메시가 잘렸습니다.");
            PandaMesh m = new PandaMesh();
            m.NeckY = BitConverter.ToSingle(d, 16); m.NeckZ = BitConverter.ToSingle(d, 20); m.FrontZ = BitConverter.ToSingle(d, 24);
            m.VertexCount = nv; m.IndexCount = ni;
            m.V = new float[nv * Stride]; Buffer.BlockCopy(d, 28, m.V, 0, nv * Stride * 4);
            m.I = new uint[ni]; Buffer.BlockCopy(d, 28 + nv * Stride * 4, m.I, 0, ni * 4);
            for (int i = 0; i < ni; ++i) if (m.I[i] >= (uint)nv) throw new InvalidDataException("판다 메시 인덱스가 범위를 벗어났습니다.");
            m.Analyze();
            return m;
        }

        /// <summary>
        /// .limbs("PLMB" u32 버전(1) u32 정점수 / f32 관절 4 x 3 / u8 번호[정점수] / u8 가중치[정점수])를 붙인다. 정점 수가 다르거나 번호가 범위를 벗어나면 InvalidDataException.
        /// 붙이면 몸쪽 받침점(SupportBody)에서 팔다리 정점을 빼고(팔다리는 SupportLimb 로 따로 잰다) 다시 만든다.
        /// </summary>
        public void AttachLimbs(byte[] d)
        {
            int nv = VertexCount;
            if (d.Length < 12 + 48 + 2 * nv || d[0] != (byte)'P' || d[1] != (byte)'L' || d[2] != (byte)'M' || d[3] != (byte)'B' || BitConverter.ToInt32(d, 4) != 1 || BitConverter.ToInt32(d, 8) != nv)
                throw new InvalidDataException("팔다리 파일이 이 메시와 맞지 않습니다.");
            float[] piv = new float[12]; Buffer.BlockCopy(d, 12, piv, 0, 48);
            byte[] id = new byte[nv], w = new byte[nv];
            Buffer.BlockCopy(d, 60, id, 0, nv); Buffer.BlockCopy(d, 60 + nv, w, 0, nv);
            for (int i = 0; i < nv; ++i) if (id[i] > 4) throw new InvalidDataException("팔다리 번호가 범위를 벗어났습니다.");
            LimbPivot = piv; LimbId = id; LimbW = w;
            List<float> sl = new List<float>();
            for (int v = 0; v < nv; ++v) if (id[v] != 0) { sl.Add(V[v * Stride]); sl.Add(V[v * Stride + 1]); sl.Add(V[v * Stride + 2]); sl.Add(id[v] - 1); sl.Add(w[v] / 255f); }
            SupportLimb = sl.ToArray();
            SupportBody = Extremes(false);
            Support = new float[SupportBody.Length + SupportHead.Length];
            Array.Copy(SupportBody, 0, Support, 0, SupportBody.Length); Array.Copy(SupportHead, 0, Support, SupportBody.Length, SupportHead.Length);
        }

        /// <summary>같은 폴더의 같은 이름 .limbs 가 있으면 붙이고 true. 없거나 맞지 않으면 false(모델은 통짜로 그대로 쓴다).</summary>
        public bool TryAttachLimbs(string pmeshPath)
        {
            try
            {
                string p = Path.ChangeExtension(pmeshPath, ".limbs");
                if (!File.Exists(p)) return false;
                AttachLimbs(File.ReadAllBytes(p)); return true;
            }
            catch (InvalidDataException) { return false; }
        }

        /// <summary>정점 v 에 팔다리 회전(ang[0..3] x 축 둘레 rad, ang[4] 앞발 길이 배율, ang[5..8] 발 들기 높이(모델 y 방향), ang[9..12] 발 들기(모델 z 방향))을 적용한 모델 좌표 위치(정점 셰이더와 같은 계산): 관절에서 멀어질수록 가중치만큼 돌아간다.</summary>
        public void LimbPoint(float x, float y, float z, int limb, float w, float[] ang, out float ox, out float oy, out float oz)
        {
            ox = x; oy = y; oz = z;
            if (limb < 0 || w <= 0f) return;
            float a = ang[limb], c = (float)Math.Cos(a), s = (float)Math.Sin(a), lift = ang.Length > 8 ? ang[5 + limb] : 0f, liftZ = ang.Length > 12 ? ang[9 + limb] : 0f;
            float py = LimbPivot[limb * 3 + 1], pz = LimbPivot[limb * 3 + 2], dy = y - py, dz = z - pz;
            if (limb < 2 && ang.Length > 4) dy *= ang[4];                    // 앞발은 어깨에서 아래로 ang[4] 배 늘인다(PetLimbs.ArmStretch)
            oy = y + (py + c * dy - s * dz + lift - y) * w; oz = z + (pz + s * dy + c * dz + liftZ - z) * w;
        }

        void Analyze()
        {
            double sx = 0, sy = 0, sz = 0;
            for (int v = 0; v < VertexCount; ++v) { sx += V[v * Stride]; sy += V[v * Stride + 1]; sz += V[v * Stride + 2]; }
            PivotX = (float)(sx / VertexCount); PivotY = (float)(sy / VertexCount); PivotZ = (float)(sz / VertexCount);
            SupportBody = Extremes(false); SupportHead = Extremes(true);
            Support = new float[SupportBody.Length + SupportHead.Length];
            Array.Copy(SupportBody, 0, Support, 0, SupportBody.Length); Array.Copy(SupportHead, 0, Support, SupportBody.Length, SupportHead.Length);
            double rs = 0; int cnt = Support.Length / 3;
            for (int i = 0; i < Support.Length; i += 3)
            {
                double dx = Support[i] - PivotX, dy = Support[i + 1] - PivotY, dz = Support[i + 2] - PivotZ; rs += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            RollRadius = (float)(rs / cnt);
        }

        /// <summary>head 가 false 면 몸쪽 정점, true 면 머리쪽 정점들 중에서, 구면 위 고르게 퍼진 6000 방향마다 가장 멀리 나간 정점(중복 없이)을 xyz 로 돌려준다.</summary>
        float[] Extremes(bool head)
        {
            const int Dirs = 6000;
            List<int> cand = new List<int>();
            for (int v = 0; v < VertexCount; ++v) if ((V[v * Stride + 8] >= 0.5f) == head && (LimbId == null || LimbId[v] == 0)) cand.Add(v);      // 팔다리 정점은 SupportLimb 로 따로 잰다
            if (cand.Count == 0) return new float[0];
            float[] cx = new float[cand.Count], cy = new float[cand.Count], cz = new float[cand.Count];
            for (int i = 0; i < cand.Count; ++i) { int o = cand[i] * Stride; cx[i] = V[o]; cy[i] = V[o + 1]; cz[i] = V[o + 2]; }
            HashSet<int> pick = new HashSet<int>();
            double ga = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int k = 0; k < Dirs; ++k)
            {
                double y = 1.0 - 2.0 * (k + 0.5) / Dirs, r = Math.Sqrt(1.0 - y * y), a = ga * k;
                float dx = (float)(Math.Cos(a) * r), dy = (float)y, dz = (float)(Math.Sin(a) * r);
                float best = float.MinValue; int bi = 0;
                for (int i = 0; i < cx.Length; ++i) { float s = cx[i] * dx + cy[i] * dy + cz[i] * dz; if (s > best) { best = s; bi = i; } }
                pick.Add(bi);
            }
            float[] res = new float[pick.Count * 3]; int n = 0;
            foreach (int i in pick) { res[n++] = cx[i]; res[n++] = cy[i]; res[n++] = cz[i]; }
            return res;
        }
    }

    /// <summary>판다 종류 둘(대나무 먹는 판다, 노는 판다)의 메시. 없으면(파일이 없거나 읽기 실패) Load 가 null 을 돌려주고 판다는 나오지 않는다.</summary>
    public sealed class PandaAssets
    {
        public PandaMesh Eat, Play;
        public PandaMesh Of(int kind) { return kind == 0 ? Eat : Play; }

        public static PandaAssets Load(string dir, out string error)
        {
            error = null;
            try
            {
                PandaAssets a = new PandaAssets();
                a.Eat = PandaMesh.Load(Path.Combine(dir, "panda_eat.pmesh"));
                a.Play = PandaMesh.Load(Path.Combine(dir, "panda_play.pmesh"));
                if (a.Eat.Tex == null || a.Play.Tex == null) throw new FileNotFoundException("판다 텍스처(.jpg)가 없습니다: " + dir);
                return a;
            }
            catch (Exception e) { error = e.Message; return null; }
        }
    }
}
