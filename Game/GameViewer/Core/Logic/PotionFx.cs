//***************************************************************************
// PotionFx.cs : 물약을 쓸 때의 연출 규칙(순수 계산). 그리기는 App/Render/PotionEffects.cs, HudRenderer, TensionHud 가 한다.
//  - 어떤 아이템이 물약인지/체력인지/고급인지, 지속 회복이 얼마나 가는지(서버 Status 18/19 와 같은 길이)
//  - 마시는 병 동작, 오라 세기, 끝 번쩍임, 칸의 "다시 쓸 수 있음" 반짝임, 구슬 출렁임, 저체력 구원 연출의 시간 곡선
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public static class PotionFx
    {
        public const uint HotStatusNormal = 18, HotStatusGrand = 19;      // Status 표의 물약 지속 회복

        public static bool IsPotion(uint id) { return id == 1001 || id == 1002 || id == 1003 || id == 1005; }
        public static bool IsHp(uint id) { return id == 1001 || id == 1003; }
        public static bool IsGrand(uint id) { return id == 1003 || id == 1005; }

        /// <summary>지속 회복 시간(ms). 지속 회복이 없는 물약은 0. Consumable/Status 데이터와 같아야 한다(체력 5초, 고급 8초).</summary>
        public static int HotMs(uint id) { return id == 1001 ? 5000 : (id == 1003 ? 8000 : 0); }

        /// <summary>연출이 화면에 남는 길이(ms). 지속 회복이 있으면 그 시간 + 끝 번쩍임.</summary>
        public static int EffectMs(uint id) { int h = HotMs(id); return h > 0 ? h + 600 : 1300; }

        /// <summary>마시는 병 동작. t 는 사용 후 ms. rise 0..1(올라간 정도), tilt 도(음수 = 입 쪽으로 기울임), alpha 0..1.</summary>
        public static void Bottle(long t, out float rise, out float tilt, out float alpha)
        {
            rise = 0f; tilt = 0f; alpha = 0f;
            if (t < 0 || t > 620) return;
            float up = Math.Min(1f, t / 220f);
            rise = 1f - (1f - up) * (1f - up);
            if (t > 220) { float k = Math.Min(1f, (t - 220) / 180f); tilt = -70f * k * k * (3f - 2f * k); }
            if (t > 430) { float k = Math.Min(1f, (t - 430) / 160f); tilt *= 1f - k; }
            alpha = t < 80 ? t / 80f : (t > 500 ? Math.Max(0f, 1f - (t - 500) / 120f) : 1f);
        }

        /// <summary>오라 세기 0..1. 처음 0.9초는 터지듯 강하고, 지속 회복이 있으면 이어서 옅게 유지하다가 끝에서 사라진다.</summary>
        public static float Aura(long t, int durMs, uint id)
        {
            if (t < 0 || t >= durMs) return 0f;
            if (t < 900) return 0.4f + 0.6f * (1f - t / 900f);
            int hot = HotMs(id);
            if (hot <= 0) return 0f;
            float sustain = 0.4f;
            long fadeAt = hot - 200;
            return t < fadeAt ? sustain : Math.Max(0f, sustain * (1f - (t - fadeAt) / 800f));
        }

        /// <summary>지속 회복이 끝날 때의 한 번 번쩍임 0..1 (지속 회복이 없으면 0).</summary>
        public static float EndFlash(long t, uint id)
        {
            int hot = HotMs(id);
            if (hot <= 0) return 0f;
            float d = (t - (hot - 150)) / 450f;
            if (d <= 0f || d >= 1f) return 0f;
            return d < 0.3f ? d / 0.3f : 1f - (d - 0.3f) / 0.7f;
        }

        /// <summary>재사용 대기가 끝난 칸의 반짝임 진행도 0..1 (해당 없으면 -1).</summary>
        public static float Ready(long sinceMs) { return sinceMs < 0 || sinceMs >= 480 ? -1f : sinceMs / 480f; }

        /// <summary>구슬 출렁임 세기 0..1 (사용 직후 1 에서 서서히 0).</summary>
        public static float Surge(long sinceMs)
        {
            if (sinceMs < 0 || sinceMs >= 900) return 0f;
            float k = 1f - sinceMs / 900f;
            return k * k;
        }

        /// <summary>저체력 구원: 긴장도가 before 에서 after 로 크게 내려갔는가(물약/회복으로 위기를 벗어남).</summary>
        public static bool IsRescue(float before, float after) { return before >= 0.25f && after <= before - 0.25f; }

        /// <summary>구원 연출의 남은 정도 1..0 (700ms).</summary>
        public static float RescueFade(long sinceMs) { return sinceMs < 0 || sinceMs >= 700 ? 0f : 1f - sinceMs / 700f; }

        /// <summary>자동 사용 표식이 보이는 정도 0..1 (1초, 처음엔 또렷하고 끝에서 사라진다).</summary>
        public static float AutoTag(long sinceMs) { return sinceMs < 0 || sinceMs >= 1000 ? 0f : (sinceMs < 600 ? 1f : 1f - (sinceMs - 600) / 400f); }
    }
}
