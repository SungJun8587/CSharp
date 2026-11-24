//***************************************************************************
// LevelUpTimeline.cs : 레벨 업 연출의 시간 곡선. 그리는 쪽(App/Render/LevelUpFx.cs)은 진행도 p(0~1)를 이 함수들에 넣어 세기를 얻는다.
//   그리기와 분리해 두어 GL/GDI 없이 곡선의 범위와 마무리(끝에서 0)를 시험할 수 있다.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public static class LevelUpTimeline
    {
        public static float Clamp01(float u) { return u < 0f ? 0f : (u > 1f ? 1f : u); }
        public static float EaseOut(float u) { u = Clamp01(u); return 1f - (1f - u) * (1f - u) * (1f - u); }
        public static float SmoothStep(float a, float b, float x) { float u = Clamp01((x - a) / (b - a)); return u * u * (3f - 2f * u); }

        /// <summary>시작 순간의 하얀 섬광(0~1). 0.12 안에 사라진다.</summary>
        public static float Flash(float p) { if (p >= 0.12f) return 0f; float u = 1f - p / 0.12f; return u * u; }

        /// <summary>화면 가장자리의 금빛 번짐. 빠르게 차올라 천천히 빠진다.</summary>
        public static float Vignette(float p) { return p < 0.1f ? p / 0.1f : Clamp01(1f - (p - 0.1f) / 0.5f); }

        /// <summary>빛기둥이 솟은 정도(0~1).</summary>
        public static float PillarRise(float p) { return EaseOut(p / 0.14f); }

        /// <summary>빛기둥의 세기: 한동안 유지하다 끝에서 0으로.</summary>
        public static float PillarAlpha(float p) { return p < 0.3f ? 1f : Clamp01(1f - (p - 0.3f) / 0.7f); }

        /// <summary>룬 원의 크기(0.4~1): 작게 시작해 펼쳐진다.</summary>
        public static float RuneScale(float p) { return 0.4f + 0.6f * EaseOut(p / 0.2f); }

        /// <summary>룬 원의 세기: 빠르게 나타나 오래 머물다 끝에서 0으로.</summary>
        public static float RuneAlpha(float p) { return p < 0.05f ? p / 0.05f : (p < 0.72f ? 1f : Clamp01(1f - (p - 0.72f) / 0.28f)); }

        /// <summary>화면 글자의 크기 배율: 크게 나타나 1로 내려앉는다.</summary>
        public static float Pop(float p) { float u = Clamp01(p / 0.09f); float k = 1f - u; return 1f + 1.3f * k * k; }

        /// <summary>화면 글자/장식의 세기: 바로 나타나 80%까지 유지하고 사라진다.</summary>
        public static float BannerAlpha(float p) { float fin = Clamp01(p / 0.03f); return fin * (p > 0.8f ? Clamp01((1f - p) / 0.2f) : 1f); }

        /// <summary>레벨 숫자가 이전 값에서 새 값으로 넘어가는 정도(0 = 이전, 1 = 새 값).</summary>
        public static float NumberRoll(float p) { return SmoothStep(0.14f, 0.26f, p); }
    }
}
