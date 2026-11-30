//***************************************************************************
// PetLimbs.cs : 판다 펫이 영웅을 따라 걸을 때 팔다리(앞발 둘, 뒷발 둘)를 얼마나 돌릴지 정한다.
//   네 발로 걷는다: 몸을 앞으로 숙여(PetFollow.QuadPitch) 등이 땅과 나란해지고, 앞발은 몸을 숙인 만큼 되돌려 아래로 내려 짚고, 머리는 든 채 앞을 본다.
//   걸음은 대각선 쌍(앞발 한쪽 + 반대쪽 뒷발)이 함께 움직이는 네 발 걸음이다(TZ_Panda, niktonigde, CC-BY-4.0 를 본떴다). 뒷발은 짝 앞발보다 조금 늦게 내려선다.
//   발 하나의 한 걸음 주기는 땅을 짚는 구간(Duty)과 내딛는 구간으로 나뉜다. 짚는 동안에는 발이 일정한 빠르기로 몸 뒤쪽으로 밀려 가고(몸이 앞으로 나아가는 만큼이라
//   땅에서는 제자리에 있는 것처럼 보인다), 내딛는 동안에는 땅 위로 들려 앞으로 휙 나아간 뒤, 짚는 구간의 빠르기에 맞춰 내려선다(Hermite 곡선). 발을 드는 높이는 몸을
//   숙인 각도에 맞춰 월드 위쪽 방향으로 낸다(PetLimbs.Lift).
//   각도는 모델 좌표에서 x 축을 도는 회전(+ = 앞쪽 끝이 아래로)이고, 앉은 자세(quad = 0)에서는 모두 0 이라 모델은 원래 모습 그대로다.
//   번호는 PandaMesh 의 팔다리 번호와 같다: 0 = 앞발 x<0, 1 = 앞발 x>0, 2 = 뒷발 x<0, 3 = 뒷발 x>0.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public static class PetLimbs
    {
        public const float ArmLean = 0.40f;             // 네 발 자세에서 앞발이 아래에서 앞쪽으로 기운 각도(몸을 pitch 만큼 숙이면 앞발은 ArmLean - pitch 만큼 되돌려 땅을 짚는다)
        public const float LegTuck = 0.30f;             // 뒷발을 뒤로 접어 넣는 각도: 네 발이 같은 높이로 땅에 닿게 하는 값(몸 높이 1.0 기준 발끝 높이를 맞춰 정했다)
        public const float ArmStretch = 1.60f;          // 네 발 자세에서 앞발을 이만큼 길게 늘여(어깨에서 발끝까지) 땅에 닿게 한다. 짧은 앞발로는 몸을 숙여도 땅을 못 짚는다

        // 네 발 걸음. 각도는 위의 기준 자세(ArmLean - pitch / -LegTuck)에서 더하는 값이다. 발이 가장 낮은 곳(앞발 0.1 둘레, 뒷발 0.3 이상)을 가운데로 앞뒤로 흔든다.
        public const float Duty = 0.58f;                // 한 주기에서 발이 땅을 짚고 있는 비율(0.5 보다 커서 두 발 이상이 늘 땅에 있다)
        public const float ArmCenter = 0.10f, ArmAmp = 0.55f;       // 앞발: 짚는 구간의 가운데 각도와 앞뒤 폭(rad)
        public const float LegCenter = 0.35f, LegAmp = 0.55f;       // 뒷발: 같은 뜻. 폭의 0.36 배(모델 길이)만큼 발이 앞뒤로 움직인다: 앞발과 뒷발이 같은 걸음 폭을 내게 맞췄다
        public const float TrotLag = 0.06f;             // 뒷발이 짝 앞발보다 늦게 내려서는 정도(한 주기에 대한 비율)
        public const float ArmLiftH = 0.07f, LegLiftH = 0.06f;      // 내딛는 발을 들어 올리는 최대 높이(월드 위쪽, 몸 높이 1.0 기준)

        /// <summary>한 걸음 주기(같은 발 -> 같은 발)에 나아가는 월드 거리. 빨리 달릴수록 보폭을 늘려 발이 너무 바빠 보이지 않게 한다. 발이 짚는 동안 밀려 가는 거리(약 0.9)보다
        /// 길어서 발이 조금 미끄러지지만, 이 길이면 걸음 속도가 초당 2~3.5 걸음이다.</summary>
        public static float StrideLen(float speed) { float s = 1.8f + 0.18f * speed; return s < 2.4f ? 2.4f : s > 4.6f ? 4.6f : s; }
        public const float WaddleStrideLen = 3.0f;      // 엉덩이로 걸을 때 한 걸음 주기에 나아가는 월드 거리

        // 엉덩이로 걷기(앉은 채 아장아장): 앞발은 크게 흔들고 뒷발은 번갈아 들썩인다. 몸은 거의 세워 둔 채다.
        public const float WaddleArmSwing = 0.80f, WaddleLegSwing = 0.60f, WaddleLegRest = 0.25f, WaddleLift = 0.04f;

        static float Ease(float x) { return x <= 0f ? 0f : x >= 1f ? 1f : x * x * (3f - 2f * x); }

        /// <summary>
        /// 발 하나의 걸음 모양. s = 주기 안의 위치(0..1). x: -1(발이 몸 앞쪽 끝) .. +1(몸 뒤쪽 끝), lift: 0(땅) .. 1(가장 높이 든 순간).
        /// 짚는 구간(0..Duty)은 x 가 일정하게 늘어나고(발이 땅에서 밀려 간다), 내딛는 구간은 짚는 빠르기에서 이어 받아 앞으로 나아간 뒤 같은 빠르기로 내려선다.
        /// </summary>
        public static void Foot(float s, out float x, out float lift)
        {
            s -= (float)Math.Floor(s);
            if (s < Duty) { x = -1f + 2f * (s / Duty); lift = 0f; return; }
            float u = (s - Duty) / (1f - Duty), u2 = u * u, u3 = u2 * u;
            float m = 2f * (1f - Duty) / Duty;                           // 짚는 구간의 빠르기를 내딛는 구간의 시간 단위로 바꾼 값
            x = (2f * u3 - 3f * u2 + 1f) * 1f + (u3 - 2f * u2 + u) * m + (-2f * u3 + 3f * u2) * -1f + (u3 - u2) * m;
            float sn = (float)Math.Sin(Math.PI * u); lift = sn * sn;      // 땅에서 부드럽게 떠올라 가운데에서 가장 높고 부드럽게 내려선다
        }

        /// <summary>
        /// 몸 숙임 pitch, 네 발 정도 quad(0..1), 엉덩이로 걷는 정도 waddle(0..1), 걸음 위상 gait(rad)에서 팔다리 각도 4개를 ang[0..3] 에 쓴다.
        /// ang 이 5개 이상이면 ang[4] = 앞발 길이 배율, 9개 이상이면 ang[5..8] = 발 들기(모델 y 방향), 13개 이상이면 ang[9..12] = 발 들기(모델 z 방향)도 쓴다.
        /// 발을 들 때는 월드 위쪽으로 든다: 몸을 pitch 만큼 숙이면 월드 위쪽은 모델 좌표의 (cos pitch, -sin pitch) 방향(yz)이다.
        /// 대각선 쌍: (0, 3) 이 같은 위상, (1, 2) 가 반대 위상.
        /// </summary>
        public static void Angles(float pitch, float quad, float waddle, float gait, float[] ang)
        {
            float eq = Ease(quad), ew = Ease(waddle), sn = (float)Math.Sin(gait), cs = (float)Math.Cos(gait);
            float g = gait / 6.2831853f;
            float x0, l0, x1, l1, x2, l2, x3, l3;
            Foot(g, out x0, out l0); Foot(g + 0.5f, out x1, out l1); Foot(g + 0.5f - TrotLag, out x2, out l2); Foot(g - TrotLag, out x3, out l3);
            if (ang.Length > 4) ang[4] = 1f + (ArmStretch - 1f) * eq;                       // 앞발 길이 배율(네 발 자세에서만 늘인다)
            if (ang.Length > 8)                                                              // 내딛는 발을 월드 위쪽으로 든다
            {
                float up = (float)Math.Cos(pitch), fwd = -(float)Math.Sin(pitch);
                float h0 = ArmLiftH * eq * l0, h1 = ArmLiftH * eq * l1, h2 = LegLiftH * eq * l2, h3 = LegLiftH * eq * l3;
                float w2 = WaddleLift * ew * Math.Max(0f, cs), w3 = WaddleLift * ew * Math.Max(0f, -cs);
                ang[5] = h0 * up; ang[6] = h1 * up; ang[7] = h2 * up + w2; ang[8] = h3 * up + w3;
                if (ang.Length > 12) { ang[9] = h0 * fwd; ang[10] = h1 * fwd; ang[11] = h2 * fwd; ang[12] = h3 * fwd; }
            }
            float armStance = (ArmLean - pitch) * eq, legStance = -LegTuck * eq - WaddleLegRest * ew;
            float aSw = WaddleArmSwing * ew, lSw = WaddleLegSwing * ew;
            ang[0] = armStance + eq * (ArmCenter + ArmAmp * x0) + aSw * sn; ang[1] = armStance + eq * (ArmCenter + ArmAmp * x1) - aSw * sn;
            ang[2] = legStance + eq * (LegCenter + LegAmp * x2) - lSw * sn; ang[3] = legStance + eq * (LegCenter + LegAmp * x3) + lSw * sn;
        }
    }
}
