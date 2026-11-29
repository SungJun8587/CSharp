//***************************************************************************
// UiWindowSize.cs : 창 크기 등급과 공통 여백. 창은 숫자를 직접 쓰지 않고 이 등급 중 하나를 고른다.
//   Tall   세로형  목록/격자/카드를 세로로 쌓는 창 (가방, 영웅 정보)
//   Wide   가로형  왼쪽 목록 + 오른쪽 상세를 나란히 놓는 창 (우편함, 상점)
//   Dialog 대화상자형  설정처럼 항목이 줄지어 있는 창 (환경설정)
// 같은 등급의 창은 폭, 높이, 안쪽 여백이 같아 나란히 열어도 가지런하다.
//***************************************************************************
namespace GameViewer.Core.Ui
{
    public static class UiWindowSize
    {
        public const float TallW = 420, TallH = 540;
        public const float WideW = 720, WideH = 500;
        /// <summary>창 안 탭 줄 높이(탭 줄 + 간격). 탭이 있는 창은 내용이 TabH 만큼 아래에서 시작하므로 그만큼 키운다.</summary>
        public const float TabH = 34;
        /// <summary>영웅 창(일반/장비/전투력 탭): Tall 보다 탭 줄만큼 높다.</summary>
        public const float HeroExtra = 66;         // 영웅 창 일반 탭의 계급 칸 높이(+ 간격)
        public const float HeroH = TallH + TabH + HeroExtra;
        public const float DialogW = 440, DialogH = 430;
        /// <summary>가로형 창의 오른쪽 상세 칸 x 와 폭, 단추 줄 y, 목록/상세 높이(제목줄 아래 42 에서 시작). 우편함/퀘스트가 같이 쓴다.</summary>
        public const float SideX = 264, SideW = WideW - SideX - Pad, ListH = 404, RowY = WideH - Pad - 26;

        /// <summary>창 좌우/아래 안쪽 여백.</summary>
        public const float Pad = 16;
        /// <summary>제목줄 아래에서 내용이 시작하는 y.</summary>
        public const float Top = 38;
        /// <summary>맨 아래 줄(단추 줄)의 윗면 y 를 창 높이에서 구하는 도우미: 높이 - 아래 여백 - 줄 높이.</summary>
        public static float BottomRow(float winH, float rowH) { return winH - Pad - rowH + 2; }
    }
}
