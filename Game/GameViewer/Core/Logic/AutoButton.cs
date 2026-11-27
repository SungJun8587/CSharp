//***************************************************************************
// AutoButton.cs : 전투 화면의 "자동 전투" 단추(UI 비의존). 위치, 상태, 누름 판정, 누르면 어떻게 바뀌는지를 정한다.
// 단추는 스킬바 왼쪽의 체력 구슬 바로 옆(왼쪽)에 붙고, 상태는 자동 전투(AutoPilot)와 돌진(BossRush)에서 읽는다. 그리는 일은 화면 쪽(HudRenderer)이 한다.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    public enum AutoButtonState { Off, On, Chase, Standby }

    public static class AutoButton
    {
        public const float Radius = 22f;            // 지름 44
        public const float RingPad = 5f;            // 몸통 바깥의 금속 테두리 두께(체력/MP 구슬 테두리와 같은 모양)
        public const float HitPad = RingPad;        // 누름 판정 = 금속 테두리 바깥까지
        public const float Gap = 8f;                // 체력 구슬과의 간격
        /// <summary>단추가 차지하는 가로 폭(테두리와 구슬 사이 간격 포함). 왼쪽 아래 로그 창이 이만큼 더 물러난다.</summary>
        public const float Span = 2f * (Radius + RingPad) + Gap;

        /// <summary>단추 가운데: 체력 구슬의 왼쪽 끝(hpOrbLeft)에서 간격만큼 떨어뜨리고, 구슬과 같은 높이(orbCy)에 둔다.</summary>
        public static void Center(float hpOrbLeft, float orbCy, out float cx, out float cy)
        {
            cx = hpOrbLeft - Gap - Radius - RingPad; cy = orbCy;
        }

        /// <summary>
        /// 지금 상태. 돌진(보스/NPC/월드맵 이동) 중이면 자동 전투가 잠시 꺼져 있다 - 끝나면 이어 가기로 했으면 Standby, 아니면 Off.
        /// </summary>
        public static AutoButtonState State(PilotMode mode, BossRush rush)
        {
            if (rush != null && rush.Active) return rush.ResumeAuto ? AutoButtonState.Standby : AutoButtonState.Off;
            switch (mode)
            {
                case PilotMode.Auto: return AutoButtonState.On;
                case PilotMode.Chase: return AutoButtonState.Chase;
                default: return AutoButtonState.Off;
            }
        }

        /// <summary>단추를 누르면 자동 전투를 켜는가(켜져 있을 때만 끈다. 추적/대기 중에 누르면 자동 전투로 간다).</summary>
        public static bool PressTurnsOn(AutoButtonState s) { return s != AutoButtonState.On; }

        public static bool Hit(float cx, float cy, float x, float y)
        {
            float dx = x - cx, dy = y - cy, r = Radius + HitPad;
            return dx * dx + dy * dy <= r * r;
        }

        /// <summary>단추 밑에 적는 글자.</summary>
        public static string Label(AutoButtonState s)
        {
            switch (s)
            {
                case AutoButtonState.On: return "ON";
                case AutoButtonState.Chase: return "추적";
                case AutoButtonState.Standby: return "대기";
                default: return "OFF";
            }
        }

        /// <summary>마우스를 올렸을 때 설명 줄(키 이름이 비어 있으면 키 안내는 뺀다).</summary>
        public static string Tip(AutoButtonState s, string keyName)
        {
            string head;
            switch (s)
            {
                case AutoButtonState.On: head = "자동 전투 켜짐 - 누르면 끕니다"; break;
                case AutoButtonState.Chase: head = "선택한 대상을 추적 중 - 누르면 자동 전투로 바꿉니다"; break;
                case AutoButtonState.Standby: head = "이동이 끝나면 자동 전투로 돌아갑니다 - 누르면 지금 켭니다"; break;
                default: head = "자동 전투 꺼짐 - 누르면 켭니다"; break;
            }
            return string.IsNullOrEmpty(keyName) ? head : head + "  (" + keyName + ")";
        }
    }
}
