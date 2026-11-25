// Camera.cs : 2D 카메라. 월드 좌표(Y 가 아래로 늘어남, 맵 파일과 같다)와 화면 픽셀 사이를 바꾼다.
using System;

namespace Game.MapEditor;

public sealed class Camera
{
    public float X, Y;                 // 화면 가운데에 오는 월드 좌표
    public float Zoom = 4f;            // 월드 한 단위가 화면 몇 픽셀인가
    public int Width = 1, Height = 1;
    public const float MinZoom = 0.15f, MaxZoom = 64f;

    public void SetZoom(float z) { Zoom = Math.Clamp(z, MinZoom, MaxZoom); }

    public void ScreenToWorld(float sx, float sy, out float wx, out float wy)
    {
        wx = X + (sx - Width * 0.5f) / Zoom;
        wy = Y + (sy - Height * 0.5f) / Zoom;
    }

    /// <summary>화면의 한 점(sx, sy)이 같은 월드 점 위에 머물도록 배율을 바꾼다(마우스 휠 확대).</summary>
    public void ZoomAt(float sx, float sy, float factor)
    {
        ScreenToWorld(sx, sy, out float bx, out float by);
        SetZoom(Zoom * factor);
        ScreenToWorld(sx, sy, out float ax, out float ay);
        X += bx - ax; Y += by - ay;
    }

    public void Bounds(out float minX, out float minY, out float maxX, out float maxY)
    {
        ScreenToWorld(0, 0, out minX, out minY);
        ScreenToWorld(Width, Height, out maxX, out maxY);
    }
}
