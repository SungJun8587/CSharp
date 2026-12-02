//***************************************************************************
// PetIcons.cs : Assets/petticons 의 판다 그림(160px)을 읽어 두는 캐시. 없으면 null (GdiUiCanvas 가 코드로 그린 판다 얼굴로 대신 그린다).
//   pet_<단계>.png      테두리 있는 단계 카드 (판다 창)           Get
//   portrait_<단계>.png 테두리 없는 얼굴 (화면 위 판다 경험치바 원판) GetPortrait (없으면 Get 으로 대신)
// 단계는 PetTier.json 의 Tier(1~5, 별 개수와 같다). 그림은 Tools/make_pet_icons_from_art.py 가 만든다.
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

        private static readonly Dictionary<uint, Bitmap> PortraitCache = new Dictionary<uint, Bitmap>();

        public static Bitmap Get(uint tier) { return Load(Cache, "pet_", tier); }

        /// <summary>얼굴만 있는 초상. portrait 그림이 없으면 단계 카드로 대신한다.</summary>
        public static Bitmap GetPortrait(uint tier) { return Load(PortraitCache, "portrait_", tier) ?? Get(tier); }

        private static Bitmap Load(Dictionary<uint, Bitmap> cache, string prefix, uint tier)
        {
            Bitmap b;
            lock (cache)
            {
                if (cache.TryGetValue(tier, out b)) return b;
                try
                {
                    string path = Path.Combine(Path.Combine(Dir, "petticons"), prefix + tier + ".png");
                    b = File.Exists(path) ? GfxImages.LoadCopy(path) : null;
                }
                catch (Exception) { b = null; }
                cache[tier] = b;
                return b;
            }
        }
    }
}
