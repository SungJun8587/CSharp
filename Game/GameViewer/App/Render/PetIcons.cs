//***************************************************************************
// PetIcons.cs : Assets/petticons/pet_<단계>.png(160px)를 읽어 두는 캐시. 없으면 null (GdiUiCanvas 가 코드로 그린 판다 얼굴로 대신 그린다).
// 단계는 PetTier.json 의 Tier(1~5). 그림은 그려 온 단계 카드 5장(별 1~5개)에서 Tools/make_pet_icons_from_art.py 가 만든다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace GameViewer.App.Render
{
    public static class PetIcons
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<uint, Bitmap> Cache = new Dictionary<uint, Bitmap>();

        public static Bitmap Get(uint tier)
        {
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(tier, out b)) return b;
                try
                {
                    string path = Path.Combine(Path.Combine(Dir, "petticons"), "pet_" + tier + ".png");
                    b = GfxImages.LoadCopy(path);
                }
                catch (Exception) { b = null; }
                Cache[tier] = b;
                return b;
            }
        }
    }
}
