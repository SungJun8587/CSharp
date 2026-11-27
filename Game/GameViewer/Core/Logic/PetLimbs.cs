//***************************************************************************
// PetLimbs.cs : 판다 펫이 영웅을 따라 걸을 때 팔다리(앞발 둘, 뒷발 둘)를 얼마나 돌릴지 정한다.
//   네 발로 걷는다: 몸을 앞으로 숙여(PetFollow.QuadPitch) 등이 땅과 나란해지고, 앞발은 몸을 숙인 만큼 되돌려 아래로 내려 짚고, 머리는 든 채 앞을 본다.
//   걸음은 대각선 쌍(앞발 한쪽 + 반대쪽 뒷발)이 함께 움직이는 네 발 걸음이다(TZ_Panda, niktonigde, CC-BY-4.0 를 본떴다): 앞발 +-0.5rad, 뒷발 +-0.4rad.
//   각도는 모델 좌표에서 x 축을 도는 회전(+ = 앞쪽 끝이 아래로)이고, 앉은 자세(quad = 0)에서는 모두 0 이라 모델은 원래 모습 그대로다.
//   번호는 PandaMesh 의 팔다리 번호와 같다: 0 = 앞발 x<0, 1 = 앞발 x>0, 2 = 뒷발 x<0, 3 = 뒷발 x>0.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public static class PetLimbs
    {
        public const float ArmLean = 0.40f;             // 네 발 자세에서 앞발이 아래에서 앞쪽으로 기운 각도(몸을 pitch 만큼 숙이면 앞발은 ArmLean - pitch 만큼 되돌려 땅을 짚는다)
        public const float ArmSwing = 0.50f, LegSwing = 0.40f;
        public const float LegTuck = 0.30f;             // 뒷발을 뒤로 접어 넣는 각도: 네 발이 같은 높이로 땅에 닿게 하는 값(몸 높이 1.0 기준 발끝 높이를 맞춰 정했다)
        public const float ArmLift = 0.05f, LegLift = 0.04f;      // 앞으로 나아가는 발을 땅에서 드는 높이(모델 좌표, 몸 높이 1.0)
        public const float ArmStretch = 1.60f;          // 네 발 자세에서 앞발을 이만큼 길게 늘여(어깨에서 발끝까지) 땅에 닿게 한다. 짧은 앞발로는 몸을 숙여도 땅을 못 짚는다
        public const float StrideLen = 4.5f, WaddleStrideLen = 3.0f;            // 한 걸음 주기(오른발 -> 오른발)에 나아가는 월드 거리

        // 엉덩이로 걷기(앉은 채 아장아장): 앞발은 크게 흔들고 뒷발은 번갈아 들썩인다. 몸은 거의 세워 둔 채다.
        public const float WaddleArmSwing = 0.80f, WaddleLegSwing = 0.60f, WaddleLegRest = 0.25f, WaddleLift = 0.04f;

        static float Ease(float x) { return x <= 0f ? 0f : x >= 1f ? 1f : x * x * (3f - 2f * x); }

        /// <summary>
        /// 몸 숙임 pitch, 네 발 정도 quad(0..1), 엉덩이로 걷는 정도 waddle(0..1), 걸음 위상 gait(rad)에서 팔다리 각도 4개를 ang[0..3] 에 쓴다.
        /// ang 이 5개 이상이면 ang[4] = 앞발 길이 배율, 9개 이상이면 ang[5..8] = 발 들기 높이도 쓴다.
        /// 대각선 쌍: (0, 3) 이 같은 위상, (1, 2) 가 반대 위상. 두 걸음은 서로 바뀌는 도중에만 겹친다(합이 1 을 넘지 않게 한다).
        /// </summary>
        public static void Angles(float pitch, float quad, float waddle, float gait, float[] ang)
        {
            float eq = Ease(quad), ew = Ease(waddle), sn = (float)Math.Sin(gait), cs = (float)Math.Cos(gait);
            if (ang.Length > 4) ang[4] = 1f + (ArmStretch - 1f) * eq;                       // 앞발 길이 배율(네 발 자세에서만 늘인다)
            if (ang.Length > 8)                                                              // 나아가는 쪽 발만 든다
            {
                ang[5] = ArmLift * eq * Math.Max(0f, -cs);
                ang[6] = ArmLift * eq * Math.Max(0f, cs);
                ang[7] = LegLift * eq * Math.Max(0f, cs) + WaddleLift * ew * Math.Max(0f, cs);
                ang[8] = LegLift * eq * Math.Max(0f, -cs) + WaddleLift * ew * Math.Max(0f, -cs);
            }
            float armStance = (ArmLean - pitch) * eq, legStance = -LegTuck * eq - WaddleLegRest * ew;
            float aSw = ArmSwing * eq + WaddleArmSwing * ew, lSw = LegSwing * eq + WaddleLegSwing * ew;
            ang[0] = armStance + aSw * sn; ang[1] = armStance - aSw * sn;
            ang[2] = legStance - lSw * sn; ang[3] = legStance + lSw * sn;
        }
    }
}
