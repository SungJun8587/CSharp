using System;
using GameViewer.Core.Logic;

namespace GameViewer.Tests
{
    public static class BossAttackTests
    {
        public static void Rules()
        {
            T.Check(BossFx.ChargeLevel(-1f) == 0f && BossFx.ChargeLevel(0f) == 0f && BossFx.ChargeLevel(1f) == 1f && BossFx.ChargeLevel(2f) == 1f, "charge level is clamped to 0..1");
            float prev = 0f; bool mono = true;
            for (int i = 1; i <= 20; ++i) { float c = BossFx.ChargeLevel(i / 20f); if (c < prev) mono = false; prev = c; }
            T.Check(mono, "charge level only rises while casting");
            T.Check(BossFx.ChargeLevel(0.3f) < 0.15f && BossFx.ChargeLevel(0.9f) > 0.6f, "charge builds slowly then quickly");
            T.Check(BossFx.ChargeFlash(0.5f) == 0f && BossFx.ChargeFlash(0.85f) == 0f && Math.Abs(BossFx.ChargeFlash(1f) - 1f) < 0.0001f && Math.Abs(BossFx.ChargeFlash(0.925f) - 0.5f) < 0.001f, "the flash is the last 15% of the cast");
            T.Check(BossFx.InZone(1, 1, 0, 0, 2) && !BossFx.InZone(3, 0, 0, 0, 2) && BossFx.InZone(2, 0, 0, 0, 2), "zone test is inclusive of the edge");
            T.Check(BossFx.ImpactShake(5f, true) > BossFx.ImpactShake(5f, false) && BossFx.ImpactShake(20f, false) <= 8f, "standing in the blast shakes harder, and the shake is capped");
            T.Check(BossFx.ImpactHitStop(true) > 0 && BossFx.ImpactHitStop(false) == 0, "only a direct blast freezes the frame");
            T.Check(BossFx.ImpactPower(true) > BossFx.ImpactPower(false) && BossFx.ImpactPower(true) <= 1f, "impact flash is stronger inside");
            T.Check(BossFx.HitShake(0f) >= 3f && BossFx.HitShake(1f) > BossFx.HitShake(0.05f) && BossFx.HitShake(5f) == BossFx.HitShake(1f), "a bigger hit shakes harder up to a cap");
        }
    }
}
