//***************************************************************************
// ZoneCamera.cs : 존(필드) 화면용 원근 카메라. 순수 계산이라 GL/GDI 없이 테스트할 수 있다.
//   월드 좌표계: x = 오른쪽, y = 화면 아래쪽(남쪽), z = 위(높이). 지면은 z = 0.
//   카메라는 목표점(CamX, CamY)의 남쪽 위에서 북쪽 아래를 내려다본다(고도각 Elevation). 좌우 회전은 없다.
//   목표점에서의 화면 배율(px / 월드 unit)은 Scale 과 같도록 거리를 잡는다 -> 기존 2D 와 같은 크기감.
//   GL 행렬(ViewProj)과 CPU 투영(Project/Unproject)이 같은 식이라 지면 위 그림과 HUD/스프라이트가 어긋나지 않는다.
//***************************************************************************
using System;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    public sealed class ZoneCamera
    {
        public const float DefaultElevationDeg = 56f;     // 지면과 시선이 이루는 각(90 = 정수리 시점)
        public const float DefaultFovDeg = 30f;           // 세로 시야각
        public const float Near = 1f, Far = 4000f;
        public const float GroundRange = 150f;            // 목표점에서 이보다 먼 지면은 그리지도(질감) 고르지도(컬링) 않는다

        public float TargetX, TargetY;                    // 화면 가운데에 놓이는 지면 점
        public float Scale = 20f;                         // 목표점에서의 px / unit
        public int Width = 1280, Height = 800;
        public float ElevationRad = DefaultElevationDeg * (float)Math.PI / 180f;
        public float FovYRad = DefaultFovDeg * (float)Math.PI / 180f;

        // Update() 가 채우는 파생 값
        public float FocalPx, Distance;
        public V3 Eye;
        private float _cosE, _sinE;

        public ZoneCamera() { Update(); }

        /// <summary>입력(목표/배율/크기/각도)을 바꾼 뒤 한 번 부른다.</summary>
        public void Update()
        {
            _cosE = (float)Math.Cos(ElevationRad); _sinE = (float)Math.Sin(ElevationRad);
            FocalPx = (Height * 0.5f) / (float)Math.Tan(FovYRad * 0.5f);
            Distance = FocalPx / Math.Max(0.01f, Scale);
            Eye = new V3(TargetX, TargetY + Distance * _cosE, Distance * _sinE);
        }

        /// <summary>목표점에서 지면 y 방향이 화면에서 줄어드는 비율(= sin 고도각).</summary>
        public float GroundKy { get { return _sinE; } }

        /// <summary>월드 점을 화면 px 로. k = 그 깊이에서의 px / unit(서 있는 물체의 크기 배율). 카메라 뒤쪽이면 false.</summary>
        public bool Project(float wx, float wy, float wz, out float sx, out float sy, out float k)
        {
            float dx = wx - Eye.X, dy = wy - Eye.Y, dz = wz - Eye.Z;
            float depth = -_cosE * dy - _sinE * dz;
            float up = -_sinE * dy + _cosE * dz;
            if (depth < Near) { sx = sy = k = 0f; return false; }
            k = FocalPx / depth;
            sx = Width * 0.5f + dx * k;
            sy = Height * 0.5f - up * k;
            return true;
        }

        /// <summary>화면 점이 가리키는 지면(z = 0)의 월드 좌표. 시선이 지면과 만나지 않으면(하늘) false.</summary>
        public bool Unproject(float sx, float sy, out float wx, out float wy) { return UnprojectAt(sx, sy, 0f, out wx, out wy); }

        /// <summary>화면 점이 가리키는, 높이 z 인 수평면 위의 월드 좌표.</summary>
        public bool UnprojectAt(float sx, float sy, float z, out float wx, out float wy)
        {
            float a = (sx - Width * 0.5f) / FocalPx;            // 오른쪽 성분
            float b = -(sy - Height * 0.5f) / FocalPx;          // 위쪽 성분
            // 카메라 기저: 앞 f = (0, -cosE, -sinE), 위 u = (0, -sinE, cosE), 오른쪽 = (1, 0, 0)
            float dirX = a, dirY = -_cosE - b * _sinE, dirZ = -_sinE + b * _cosE;
            if (dirZ > -1e-5f) { wx = wy = 0f; return false; }
            float t = (z - Eye.Z) / dirZ;
            if (t <= 0f) { wx = wy = 0f; return false; }
            wx = Eye.X + dirX * t; wy = Eye.Y + dirY * t;
            return true;
        }

        /// <summary>
        /// 지면의 한 점 둘레를 "국소 직교"로 근사한 값: 가로 배율 k(px/unit)와 세로 압축 ky(지면 y 한 unit 이 화면에서 차지하는 비율, k 에 곱한다).
        /// 기존 2D 그리기 코드는 (배율, 세로 압축, 가운데 위치)만 알면 그 점 둘레를 거의 정확히 그린다.
        /// </summary>
        public bool Local(float wx, float wy, out float sx, out float sy, out float k, out float ky)
        {
            sx = sy = k = 0f; ky = 1f;
            float sx2, sy2, k2;
            if (!Project(wx, wy, 0f, out sx, out sy, out k)) return false;
            if (!Project(wx, wy + 1f, 0f, out sx2, out sy2, out k2)) return false;
            ky = (sy2 - sy) / k;
            if (ky < 0.05f) ky = 0.05f;
            return true;
        }

        /// <summary>
        /// 기존 2D 좌표 변환식 sx = (wx - camX) * scale + W/2, sy = (wy - camY) * scale * ky + H/2 의 매개변수를,
        /// 월드 점 (wx, wy) 가 원근 투영과 정확히 같은 화면 위치에 오도록 구한다(ViewState.BeginLocal 이 쓴다).
        /// </summary>
        public bool LocalView(float wx, float wy, out float camX, out float camY, out float scale, out float ky)
        {
            float sx, sy;
            camX = camY = 0f;
            if (!Local(wx, wy, out sx, out sy, out scale, out ky)) return false;
            camX = wx - (sx - Width * 0.5f) / scale;
            camY = wy - (sy - Height * 0.5f) / (scale * ky);
            return true;
        }

        /// <summary>GL 용 ViewProj(열 우선). 월드 (x, y, z, 1) -> 클립. Project 와 같은 식이다.</summary>
        public float[] ViewProj()
        {
            float fx = 2f * FocalPx / Width, fy = 2f * FocalPx / Height;
            float A = (Far + Near) / (Far - Near), B = -2f * Far * Near / (Far - Near);
            // 행: clipX = fx*(x-ex); clipY = fy*(-sinE*(y-ey) + cosE*(z-ez)); clipW = -cosE*(y-ey) - sinE*(z-ez); clipZ = A*clipW + B
            // (clipZ/clipW = A + B/depth: 가까울수록 -1 쪽, OpenGL 규격 깊이)
            float ex = Eye.X, ey = Eye.Y, ez = Eye.Z;
            float[] m = new float[16];
            // 열 우선: m[col*4 + row]
            m[0 * 4 + 0] = fx;
            m[1 * 4 + 1] = fy * -_sinE;
            m[2 * 4 + 1] = fy * _cosE;
            m[1 * 4 + 3] = -_cosE;
            m[2 * 4 + 3] = -_sinE;
            m[1 * 4 + 2] = A * -_cosE;
            m[2 * 4 + 2] = A * -_sinE;
            m[3 * 4 + 0] = -fx * ex;
            m[3 * 4 + 1] = fy * (_sinE * ey - _cosE * ez);
            m[3 * 4 + 3] = _cosE * ey + _sinE * ez;
            m[3 * 4 + 2] = A * (_cosE * ey + _sinE * ez) + B;
            return m;
        }

        /// <summary>화면 네 모서리가 지면에서 덮는 월드 사각형(경계 상자). 하늘에 닿는 모서리는 maxDist 에서 자른다. 지면 질감을 얼마나 준비할지 정하는 데 쓴다.</summary>
        public void GroundBounds(float maxDist, out float minX, out float minY, out float maxX, out float maxY)
        {
            float[] xs = { 0f, Width, 0f, Width }, ys = { 0f, 0f, Height, Height };
            minX = minY = float.MaxValue; maxX = maxY = float.MinValue;
            for (int i = 0; i < 4; ++i)
            {
                float wx, wy;
                if (!Unproject(xs[i], ys[i], out wx, out wy))
                {
                    // 하늘: 시선 방향으로 maxDist 만큼 간 지면 점으로 대신한다
                    float a = (xs[i] - Width * 0.5f) / FocalPx, b = -(ys[i] - Height * 0.5f) / FocalPx;
                    float dx = a, dy = -_cosE - b * _sinE; float l = (float)Math.Sqrt(dx * dx + dy * dy); if (l < 1e-6f) l = 1f;
                    wx = TargetX + dx / l * maxDist; wy = TargetY + dy / l * maxDist;
                }
                else
                {
                    float ddx = wx - TargetX, ddy = wy - TargetY, d = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (d > maxDist) { wx = TargetX + ddx / d * maxDist; wy = TargetY + ddy / d * maxDist; }
                }
                if (wx < minX) minX = wx; if (wx > maxX) maxX = wx; if (wy < minY) minY = wy; if (wy > maxY) maxY = wy;
            }
        }
    }
}
