using System;
using GameViewer.Core.Logic;

namespace GameViewer.Tests
{
    public static class PotionFxTests
    {
        public static void Rules()
        {
            T.Check(PotionFx.IsPotion(1001) && PotionFx.IsPotion(1005) && !PotionFx.IsPotion(1004), "potion ids");
            T.Check(PotionFx.IsHp(1003) && !PotionFx.IsHp(1002) && PotionFx.IsGrand(1005) && !PotionFx.IsGrand(1001), "hp/grand classification");
            T.Check(PotionFx.HotMs(1001) == 5000 && PotionFx.HotMs(1003) == 8000 && PotionFx.HotMs(1002) == 0, "hot lengths match the status data");
            T.Check(PotionFx.EffectMs(1003) == 8600 && PotionFx.EffectMs(1002) == 1300, "effect length follows the heal-over-time length");

            float r, tl, a;
            PotionFx.Bottle(-1, out r, out tl, out a); T.Check(a == 0f, "no bottle before use");
            PotionFx.Bottle(150, out r, out tl, out a); T.Check(r > 0.5f && tl == 0f && a > 0.9f, "the bottle rises first");
            PotionFx.Bottle(400, out r, out tl, out a); T.Check(tl < -40f && a == 1f, "then tilts toward the mouth");
            PotionFx.Bottle(700, out r, out tl, out a); T.Check(a == 0f, "and is gone after 620ms");

            T.Check(PotionFx.Aura(0, 1300, 1002) > 0.95f && PotionFx.Aura(1200, 1300, 1002) == 0f, "an instant potion bursts and ends");
            T.Check(Math.Abs(PotionFx.Aura(3000, 5600, 1001) - 0.4f) < 0.001f, "a hot potion keeps a faint aura");
            T.Check(PotionFx.Aura(5500, 5600, 1001) < 0.1f && PotionFx.Aura(5600, 5600, 1001) == 0f, "the aura fades near the end");
            T.Check(PotionFx.EndFlash(1000, 1001) == 0f && PotionFx.EndFlash(4985, 1001) > 0.95f && PotionFx.EndFlash(1000, 1002) == 0f && PotionFx.EndFlash(5700, 1001) == 0f, "the end flash happens only once at the end of a hot");

            T.Check(PotionFx.Ready(-5) == -1f && PotionFx.Ready(0) == 0f && PotionFx.Ready(500) == -1f && Math.Abs(PotionFx.Ready(240) - 0.5f) < 0.001f, "ready glint window");
            T.Check(PotionFx.Surge(0) == 1f && PotionFx.Surge(450) < 0.3f && PotionFx.Surge(900) == 0f, "orb surge decays");
            T.Check(PotionFx.IsRescue(0.6f, 0f) && PotionFx.IsRescue(0.5f, 0.2f) && !PotionFx.IsRescue(0.1f, 0f) && !PotionFx.IsRescue(0.6f, 0.5f), "rescue needs a high tension that drops a lot");
            T.Check(PotionFx.RescueFade(0) == 1f && PotionFx.RescueFade(350) > 0.4f && PotionFx.RescueFade(700) == 0f, "rescue fade");
            T.Check(PotionFx.AutoTag(0) == 1f && PotionFx.AutoTag(800) < 1f && PotionFx.AutoTag(1000) == 0f, "auto tag shows then fades");
        }
    }
}
