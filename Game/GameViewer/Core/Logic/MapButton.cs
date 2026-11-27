//***************************************************************************
// MapButton.cs : 전투 화면의 "월드맵" 단추(UI 비의존). 미니맵 왼쪽 위 모서리 안쪽에 붙는 작은 정사각형이다.
// 위치와 누름 판정만 정한다(그리기는 App/Render/HudRenderer.DrawMapButton). 월드맵은 이 단추로만 연다.
//***************************************************************************
namespace GameViewer.Core.Logic
{
    public static class MapButton
    {
        public const float Size = 26f;
        public const float Inset = 4f;          // 미니맵 모서리에서 안쪽으로

        /// <summary>단추의 왼쪽 위 좌표(미니맵 영역의 왼쪽 위에서 계산).</summary>
        public static void Origin(float mmX, float mmY, out float x, out float y) { x = mmX + Inset; y = mmY + Inset; }

        public static bool Hit(float mmX, float mmY, float px, float py)
        {
            float x, y; Origin(mmX, mmY, out x, out y);
            return px >= x && px < x + Size && py >= y && py < y + Size;
        }
    }
}
