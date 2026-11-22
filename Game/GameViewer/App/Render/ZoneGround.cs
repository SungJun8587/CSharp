//***************************************************************************
// ZoneGround.cs : 3D 존 화면의 지면 질감. 기존 2D 바닥(GroundRenderer: 바탕 + 장식)을 "위에서 본 월드 고정 그림"으로 한 장 굽는다.
//   GL 은 이 그림을 원근 카메라가 보는 지면 사각형에 입힌다(밉맵 + 비등방 필터로 멀리/비스듬히 보여도 매끄럽다).
//   카메라가 여유분 밖으로 나가거나 확대/존이 바뀔 때만 다시 굽고, 평소에는 다음 그림을 프레임마다 한 조각씩 미리 만든다(걸을 때 끊기지 않게).
//   Version 이 바뀌었을 때만 GPU 로 다시 올리면 된다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Imaging;
using GameViewer.App.Forest;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public sealed class ZoneGroundTex : IDisposable
    {
        public const float MinTexScale = 8f, MaxTexScale = 18f;
        public const float MaxDist = ZoneCamera.GroundRange;     // 카메라 목표에서 이보다 먼 지면은 질감을 만들지 않는다
        private const float Margin = 10f;                      // 화면이 덮는 범위 둘레 여유(unit)
        private const int Bands = 16, MaxDim = 4096;

        public Bitmap Bmp { get; private set; }                // 마지막으로 완성된 그림(GDI+ Format32bppArgb, 불투명)
        public float OriginX, OriginY, TexScale;                // Bmp 왼쪽 위 월드 좌표 / 월드 1unit 당 픽셀
        public float WorldW { get { return Bmp == null ? 0f : Bmp.Width / TexScale; } }
        public float WorldH { get { return Bmp == null ? 0f : Bmp.Height / TexScale; } }
        public int Version;                                     // 그림이 바뀔 때마다 늘어난다
        public int Rebuilds;

        private Bitmap _next; private float _nextX, _nextY, _nextScale; private int _band = -1;
        private MapKind _kind; private uint _zone;

        public void Dispose() { if (Bmp != null) Bmp.Dispose(); if (_next != null) _next.Dispose(); Bmp = null; _next = null; }

        private static float ChooseScale(float viewScale, float w, float h)
        {
            float s = Math.Max(MinTexScale, Math.Min(MaxTexScale, viewScale));
            float big = Math.Max(w, h) + Margin * 2f;
            if (big * s > MaxDim) s = MaxDim / big;
            return s;
        }

        /// <summary>카메라 목표/각도는 그대로 두고 배율만 바꾼 복사본이 지면에서 덮는 사각형.</summary>
        private static void BoundsAt(ZoneCamera cam, float scaleFactor, out float x0, out float y0, out float x1, out float y1)
        {
            ZoneCamera c = new ZoneCamera();
            c.TargetX = cam.TargetX; c.TargetY = cam.TargetY; c.Width = cam.Width; c.Height = cam.Height;
            c.ElevationRad = cam.ElevationRad; c.FovYRad = cam.FovYRad; c.Scale = cam.Scale * scaleFactor; c.Update();
            c.GroundBounds(MaxDist, out x0, out y0, out x1, out y1);
        }

        /// <summary>v 의 3D 카메라가 보는 지면을 덮는 그림을 유지한다. ZoneTheme/ZoneGates 가 이미 이번 존으로 설정된 뒤에 부른다.</summary>
        public void Update(GroundRenderer gr, ViewState v, float minX, float minY, float maxX, float maxY)
        {
            float rx0, ry0, rx1, ry1; v.Cam3D.GroundBounds(MaxDist, out rx0, out ry0, out rx1, out ry1);        // 지금 화면이 덮는 범위
            float want = Math.Max(MinTexScale, Math.Min(MaxTexScale, (float)v.Scale));                           // 화면 배율과 비슷한 해상도면 충분
            bool sameWorld = _kind == ZoneTheme.Current && _zone == ZoneTheme.CurrentZoneId;
            bool covers = Bmp != null && sameWorld && TexScale >= want * 0.8f
                && rx0 >= OriginX + 1f && ry0 >= OriginY + 1f && rx1 <= OriginX + WorldW - 1f && ry1 <= OriginY + WorldH - 1f;
            // 새로 구울 그림은 한 단계 더 멀리 본 범위(1/0.8 배)까지 덮어서, 확대/축소하는 동안 매 프레임 다시 굽지 않게 한다
            float bx0, by0, bx1, by1; BoundsAt(v.Cam3D, 0.8f, out bx0, out by0, out bx1, out by1);
            float scale = ChooseScale(want * 1.1f, bx1 - bx0, by1 - by0);
            int bw = (int)Math.Ceiling((bx1 - bx0 + Margin * 2f) * scale), bh = (int)Math.Ceiling((by1 - by0 + Margin * 2f) * scale);
            if (!covers)
            {
                // 지금 그림으로는 모자란다: 한 번에 새로 굽는다(처음, 크게 확대/축소, 순간이동, 존 이동)
                _kind = ZoneTheme.Current; _zone = ZoneTheme.CurrentZoneId;
                if (_next != null) { _next.Dispose(); _next = null; }
                _band = -1;
                Bitmap b = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
                float ox = (bx0 + bx1) * 0.5f - bw / scale * 0.5f, oy = (by0 + by1) * 0.5f - bh / scale * 0.5f;
                gr.BuildTextureBand(b, scale, ox, oy, 0, bh, minX, minY, maxX, maxY);
                if (Bmp != null) Bmp.Dispose();
                Bmp = b; OriginX = ox; OriginY = oy; TexScale = scale; ++Version; ++Rebuilds;
                return;
            }
            // 가장자리에 가까워지면 다음 그림을 미리(프레임마다 한 조각씩) 만든다
            if (_band < 0 && (rx0 - OriginX < Margin * 0.5f || ry0 - OriginY < Margin * 0.5f || OriginX + WorldW - rx1 < Margin * 0.5f || OriginY + WorldH - ry1 < Margin * 0.5f))
            {
                if (_next == null || _next.Width != bw || _next.Height != bh) { if (_next != null) _next.Dispose(); _next = new Bitmap(bw, bh, PixelFormat.Format32bppArgb); }
                _nextScale = scale; _nextX = (bx0 + bx1) * 0.5f - bw / scale * 0.5f; _nextY = (by0 + by1) * 0.5f - bh / scale * 0.5f; _band = 0;
            }
            if (_band >= 0)
            {
                int y0 = _next.Height * _band / Bands, y1 = _next.Height * (_band + 1) / Bands;
                gr.BuildTextureBand(_next, _nextScale, _nextX, _nextY, y0, y1, minX, minY, maxX, maxY);
                if (++_band >= Bands)
                {
                    Bitmap t = Bmp; Bmp = _next; _next = t;
                    OriginX = _nextX; OriginY = _nextY; TexScale = _nextScale; _band = -1; ++Version; ++Rebuilds;
                }
            }
        }

        /// <summary>월드 한 점의 지면 색(가장 가까운 칸). 그림 밖이면 false. 검증/미리보기용.</summary>
        public bool Sample(float wx, float wy, out Color c)
        {
            c = Color.Black;
            if (Bmp == null) return false;
            int px = (int)((wx - OriginX) * TexScale), py = (int)((wy - OriginY) * TexScale);
            if (px < 0 || py < 0 || px >= Bmp.Width || py >= Bmp.Height) return false;
            c = Bmp.GetPixel(px, py); return true;
        }
    }
}
