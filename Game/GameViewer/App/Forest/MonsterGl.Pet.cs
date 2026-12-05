//***************************************************************************
// MonsterGl.Pet.cs : 내 판다 펫을 몬스터와 같은 방식으로 정사각형 칸에 그려 비트맵으로 돌려준다(PetLook -> PandaTroop.Pose -> 몸/머리 행렬).
//   판다 모델(Assets/pandas/panda_play.pmesh/.jpg)은 첫 요청 때 백그라운드에서 읽고, 끝나면 UI 스레드에서 GL 로 올린다.
//   읽기/GL 이 실패하거나 GAMEVIEWER_NOPANDA 면 null 을 돌려주고, 호출하는 쪽(WorldRenderer)이 평면 그림으로 대신한다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using GameViewer.Core.Logic;
using GameViewer.Core.Model3D;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    internal static partial class MonsterGl
    {
        private enum PState { Idle, Loading, Parsed, Uploaded, Failed }
        private sealed class PetGpu
        {
            public volatile PState State = PState.Idle;
            public PandaMesh Mesh; public uint Vao, Vbo, Ibo, Tex, LimbVbo; public int IndexCount;
            public uint Prog; public int UBody, UHead, UMvp, URot, UTex, UTint, UFlash;
            public readonly int[] ULimb = new int[4]; public int UArm, ULift, ULiftZ; public bool Limbs;
            public Bitmap Bmp; public long Stamp = long.MinValue; public int Tier; public bool Hurt;
            public readonly float[] Inst = new float[32];
        }
        private static readonly PetGpu Pet = new PetGpu();
        private static readonly float[] _petMvp = new float[16], _petRot = new float[16];

        /// <summary>펫을 그릴 수 있는 상태인가(모델을 읽는 중이거나 GL 을 못 쓰면 false).</summary>
        public static bool PetReady { get { return Enabled && _stage != Stage.Failed && Pet.State == PState.Uploaded; } }

        /// <summary>
        /// 펫의 지금 모습. 비트맵 한 변 = CellWorld(PetView.Height) * ppu 쯤(칸의 월드 크기는 CellWorld). 아직 못 그리면 null.
        /// 같은 모습이면(33ms 안, 자세/색 같음) 지난 그림을 그대로 쓴다. 비트맵은 여기서 쥐고 있다(호출하는 쪽이 놓지 않는다).
        /// </summary>
        public static Bitmap PetFrame(PetLook look, int tier, bool hurt, double ppu, long now)
        {
            if (!Enabled || _stage == Stage.Failed || Pet.State == PState.Failed) return null;
            try
            {
                if (!GameViewer.Core.Config.EngineConfig.Current.Graphics.EnablePanda) { Pet.State = PState.Failed; return null; }
                if (_stage == Stage.Idle) Init();
                if (Pet.State == PState.Idle) { Pet.State = PState.Loading; LoadPetAsync(); return null; }
                if (Pet.State == PState.Parsed) UploadPet();
                if (Pet.State != PState.Uploaded) return null;

                int cell = (int)Math.Ceiling(MonsterCamera.CellWorld(PetView.Height) * ppu);
                cell = Math.Max(MinCell, Math.Min(MaxCell, (cell + 15) & ~15));
                if (Pet.Bmp != null && Pet.Bmp.Width == cell && Pet.Tier == tier && Pet.Hurt == hurt && now >= Pet.Stamp && now - Pet.Stamp < 16 && !look.Moving && !look.Rolling) return Pet.Bmp;
                if (Pet.Bmp != null && Pet.Bmp.Width == cell && now == Pet.Stamp) return Pet.Bmp;      // 같은 프레임에 두 번 불리면 한 번만 그린다

                if (Pet.Bmp == null || Pet.Bmp.Width != cell) { if (Pet.Bmp != null) Release(Pet.Bmp); Pet.Bmp = Take(cell); }
                RenderPet(look, tier, hurt, cell);
                Pet.Stamp = now; Pet.Tier = tier; Pet.Hurt = hurt;
                return Pet.Bmp;
            }
            catch (Exception ex) { Pet.State = PState.Failed; Fail("펫 그리기 실패", ex); return null; }
        }

        private static void LoadPetAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate (object o)
            {
                try
                {
                    string err;
                    PandaAssets a = PandaAssets.Load(Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "pandas"), out err);
                    if (a == null || a.Play == null || a.Play.Tex == null) { Log("펫 판다 모델 없음: " + err); Pet.State = PState.Failed; return; }
                    a.Play.TryAttachLimbs(Path.Combine(Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "pandas"), "panda_play.pmesh"));      // 없으면 통짜로 걷는다(앉은 자세에서 숙이기만)
                    Pet.Mesh = a.Play; Pet.State = PState.Parsed;
                }
                catch (Exception ex) { Log("펫 판다 읽기 실패: " + ex.Message); Pet.State = PState.Failed; }
            });
        }

        private static void UploadPet()
        {
            try
            {
                _ctx.EnsureCurrent();
                PandaMesh m = Pet.Mesh;
                Pet.Prog = Build(MonsterShaders.PetVs, MonsterShaders.PetFs);
                Pet.UBody = Gl.GetUniformLocation(Pet.Prog, "uBody"); Pet.UHead = Gl.GetUniformLocation(Pet.Prog, "uHead");
                Pet.UMvp = Gl.GetUniformLocation(Pet.Prog, "uMvp"); Pet.URot = Gl.GetUniformLocation(Pet.Prog, "uRot");
                Pet.UTex = Gl.GetUniformLocation(Pet.Prog, "uTex"); Pet.UTint = Gl.GetUniformLocation(Pet.Prog, "uTint"); Pet.UFlash = Gl.GetUniformLocation(Pet.Prog, "uFlash");
                for (int i = 0; i < 4; ++i) Pet.ULimb[i] = Gl.GetUniformLocation(Pet.Prog, "uLimb" + i);
                Pet.UArm = Gl.GetUniformLocation(Pet.Prog, "uArm"); Pet.ULift = Gl.GetUniformLocation(Pet.Prog, "uLift"); Pet.ULiftZ = Gl.GetUniformLocation(Pet.Prog, "uLiftZ");
                Pet.Vao = Gl.GenVao(); Pet.Vbo = Gl.GenBuffer(); Pet.Ibo = Gl.GenBuffer();
                Gl.BindVertexArray(Pet.Vao);
                Gl.UploadBuffer(Gl.ARRAY_BUFFER, Pet.Vbo, m.V, m.V.Length * 4);
                int st = PandaMesh.Stride * 4;
                Gl.EnableVertexAttribArray(0); Gl.VertexAttribPointer(0, 3, Gl.FLOAT, 0, st, IntPtr.Zero);
                Gl.EnableVertexAttribArray(1); Gl.VertexAttribPointer(1, 3, Gl.FLOAT, 0, st, (IntPtr)12);
                Gl.EnableVertexAttribArray(2); Gl.VertexAttribPointer(2, 2, Gl.FLOAT, 0, st, (IntPtr)24);
                Gl.EnableVertexAttribArray(3); Gl.VertexAttribPointer(3, 1, Gl.FLOAT, 0, st, (IntPtr)32);
                Pet.Limbs = m.HasLimbs;
                float[] lv = new float[m.VertexCount * 2];                       // 정점별 (팔다리 번호, 가중치). 팔다리가 없으면 모두 0 = 셰이더가 건너뛴다
                if (m.HasLimbs) for (int i = 0; i < m.VertexCount; ++i) { lv[i * 2] = m.LimbId[i]; lv[i * 2 + 1] = m.LimbW[i] / 255f; }
                Pet.LimbVbo = Gl.GenBuffer();
                Gl.UploadBuffer(Gl.ARRAY_BUFFER, Pet.LimbVbo, lv, lv.Length * 4);
                Gl.EnableVertexAttribArray(4); Gl.VertexAttribPointer(4, 2, Gl.FLOAT, 0, 8, IntPtr.Zero);
                Gl.UploadBuffer(Gl.ELEMENT_ARRAY_BUFFER, Pet.Ibo, m.I, m.I.Length * 4);
                Gl.BindVertexArray(0);
                Pet.IndexCount = m.IndexCount;
                TexImage img = m.Tex;
                Pet.Tex = Gl.GenTexture(); Gl.BindTexture(Gl.TEXTURE_2D, Pet.Tex);
                GCHandle h = GCHandle.Alloc(img.Rgba, GCHandleType.Pinned);
                try { Gl.TexImage2D(Gl.TEXTURE_2D, 0, (int)Gl.RGBA8, img.W, img.H, 0, Gl.RGBA, Gl.UNSIGNED_BYTE, h.AddrOfPinnedObject()); } finally { h.Free(); }
                Gl.GenerateMipmap(Gl.TEXTURE_2D);
                Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MIN_FILTER, Gl.LINEAR_MIPMAP_LINEAR); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_MAG_FILTER, Gl.LINEAR);
                Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_S, Gl.CLAMP_TO_EDGE); Gl.TexParameteri(Gl.TEXTURE_2D, Gl.TEXTURE_WRAP_T, Gl.CLAMP_TO_EDGE);
                Pet.State = PState.Uploaded;
            }
            catch (Exception ex) { Log("펫 올리기 실패: " + ex); Pet.State = PState.Failed; }
        }

        private static void RenderPet(PetLook look, int tier, bool hurt, int cell)
        {
            _ctx.EnsureCurrent();
            uint drawFbo = _samples > 1 ? _msFbo : _resFbo;
            Gl.BindFramebuffer(Gl.FRAMEBUFFER, drawFbo);
            Gl.Viewport(0, 0, cell, cell);
            Gl.ClearColor(0f, 0f, 0f, 0f);
            Gl.DepthMask(1);
            Gl.Enable(Gl.DEPTH_TEST); Gl.DepthFunc(Gl.LESS);
            Gl.Disable(Gl.CULL_FACE);                          // 양면(셰이더가 뒷면 법선을 뒤집는다)
            Gl.Disable(Gl.BLEND);
            Gl.Clear(Gl.COLOR_BUFFER_BIT | Gl.DEPTH_BUFFER_BIT);

            // 칸 가운데에 두고(자리 0,0) 월드 방향은 yaw 로 돌린다: 화면 방향은 카메라(yaw 0)가 정하고 판다 자신이 look.Yaw 로 돈다
            PandaTroop.Pose q = new PandaTroop.Pose();
            q.X = 0f; q.Z = 0f; q.Yaw = look.Yaw; q.Pitch = look.Pitch; q.Roll = look.Roll; q.Squash = look.Squash; q.Hop = look.Hop;
            q.Nod = look.Nod; q.HeadYaw = look.HeadYaw; q.HeadTilt = look.HeadTilt;
            float[] ang = new float[13]; PetLimbs.Angles(look.Pitch, look.Quad, look.Waddle, look.Gait, ang); q.Limb = ang;
            PandaTroop.Compose(Pet.Mesh, PetView.Height, q, 0f, Pet.Inst, 0);        // 몸 높이 = PetView.Height(월드 m). 숲 판다 크기(PlayHeight)와 따로 정한다

            MonsterCamera.Build(0f, PetView.Height, _petMvp, _petRot);
            float tr, tg, tb; PetView.TintOf(tier, out tr, out tg, out tb);
            Gl.UseProgram(Pet.Prog);
            Gl.UniformMatrix4fv(Pet.UBody, 1, 0, SubArray(Pet.Inst, 0)); Gl.UniformMatrix4fv(Pet.UHead, 1, 0, SubArray(Pet.Inst, 16));
            Gl.Mat(Pet.UMvp, _petMvp); Gl.Mat(Pet.URot, _petRot);
            Gl.Uniform1f(Pet.UArm, ang[4]); Gl.Uniform4f(Pet.ULift, ang[5], ang[6], ang[7], ang[8]); Gl.Uniform4f(Pet.ULiftZ, ang[9], ang[10], ang[11], ang[12]);
            for (int i = 0; i < 4; ++i)
            {
                float lc = (float)Math.Cos(ang[i]), ls = (float)Math.Sin(ang[i]);
                Gl.Uniform4f(Pet.ULimb[i], Pet.Mesh.HasLimbs ? Pet.Mesh.LimbPivot[i * 3 + 1] : 0f, Pet.Mesh.HasLimbs ? Pet.Mesh.LimbPivot[i * 3 + 2] : 0f, lc, ls);
            }
            Gl.Uniform3f(Pet.UTint, tr, tg, tb); Gl.Uniform1f(Pet.UFlash, hurt ? 1f : 0f);
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.Uniform1i(Pet.UTex, 0); Gl.BindTexture(Gl.TEXTURE_2D, Pet.Tex);
            Gl.BindVertexArray(Pet.Vao);
            Gl.DrawElements(Gl.TRIANGLES, Pet.IndexCount, Gl.UNSIGNED_INT, IntPtr.Zero);
            Gl.BindVertexArray(0);
            Resolve(cell, Pet.Bmp);
        }

        private static readonly float[] _sub = new float[16];
        private static float[] SubArray(float[] a, int o) { Array.Copy(a, o, _sub, 0, 16); return _sub; }

        private static void ReleasePet()
        {
            if (Pet.State == PState.Uploaded) { try { Gl.DeleteVao(Pet.Vao); Gl.DeleteBuf(Pet.Vbo); Gl.DeleteBuf(Pet.LimbVbo); Gl.DeleteBuf(Pet.Ibo); Gl.DeleteTex(Pet.Tex); Gl.DeleteProgram(Pet.Prog); } catch { } }
            Pet.Bmp = null; Pet.State = PState.Idle;
        }
    }
}
