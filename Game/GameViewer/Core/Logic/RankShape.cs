//***************************************************************************
// RankShape.cs : 계급 번호 -> 휘장 모양(UI 비의존). 대한민국 국군 계급장을 따른다. 그리기(App/Render/RankIcon)와 시험이 같이 쓴다.
//   0 훈련병            계급장 없음(무등병)
//   1~4   병            가로 막대(짝대기) 1~4개: 이병, 일병, 상병, 병장
//   5~8   부사관         무궁화 아래 갈매기표 1~4개: 하사, 중사, 상사, 원사
//   9     준위           금색 마름모 1개(준사관: 위관과 구분되는 신분이라 따로 둔다)
//   10~12 위관           은색 마름모 1~3개: 소위, 중위, 대위
//   13~15 영관           무궁화 1~3송이: 소령, 중령, 대령
//   16~19 장성           별 1~4개: 준장, 소장, 중장, 대장
// 모양은 계급 번호(Rank.json 의 순서)로 정한다. 표가 20단계보다 길면 마지막 모양(별 4개)을 쓴다.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public static class RankShape
    {
        public const int Recruit = 0, Enlisted = 1, Nco = 2, Warrant = 3, Junior = 4, Field = 5, General = 6;

        /// <summary>그림 파일(rank_0 ~ rank_19)의 개수.</summary>
        public const int AssetCount = 20;

        /// <summary>계급 번호의 모양 종류와 개수. kind 는 위 상수, count 는 막대/갈매기/마름모/꽃/별의 수(훈련병과 준위는 0, 1).</summary>
        public static void Of(int rank, out int kind, out int count)
        {
            if (rank <= 0) { kind = Recruit; count = 0; }
            else if (rank <= 4) { kind = Enlisted; count = rank; }
            else if (rank <= 8) { kind = Nco; count = rank - 4; }
            else if (rank == 9) { kind = Warrant; count = 1; }
            else if (rank <= 12) { kind = Junior; count = rank - 9; }
            else if (rank <= 15) { kind = Field; count = rank - 12; }
            else { kind = General; count = Math.Min(4, rank - 15); }
        }

        /// <summary>모양 종류와 개수에 해당하는 그림 파일 번호(0~19). 계급 번호와 같다.</summary>
        public static int AssetNumber(int kind, int count)
        {
            switch (kind)
            {
                case Enlisted: return count;
                case Nco: return 4 + count;
                case Warrant: return 9;
                case Junior: return 9 + count;
                case Field: return 12 + count;
                case General: return 15 + count;
            }
            return 0;
        }
    }
}
