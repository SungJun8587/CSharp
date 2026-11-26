//***************************************************************************
// RankIcons.cs : Assets/rankicons/rank_<번호>.png(64px), rank_<번호>_s.png(32px)를 읽어 두는 캐시. 없으면 null (RankIcon 이 코드로 그린 휘장으로 대신 그린다).
// 번호는 계급 번호와 같다(RankShape): 0 훈련병, 1~4 병, 5~8 부사관, 9 준위, 10~12 위관, 13~15 영관, 16~19 장성.
// 그림은 Tools/render_rank_icons.py 가 만든다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public static class RankIcons
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<int, Bitmap> Cache = new Dictionary<int, Bitmap>();

        /// <summary>small 이면 32px 판(닉네임 앞 작은 크기용), 아니면 64px 판. 파일이 없으면 null.</summary>
        public static Bitmap Get(int kind, int count, bool small)
        {
            int n = RankShape.AssetNumber(kind, count), key = n * 2 + (small ? 1 : 0);
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out b)) return b;
                try
                {
                    string path = Path.Combine(Path.Combine(Dir, "rankicons"), "rank_" + n + (small ? "_s" : "") + ".png");
                    b = GfxImages.LoadCopy(path);
                }
                catch (Exception) { b = null; }
                Cache[key] = b;
                return b;
            }
        }
    }
}
