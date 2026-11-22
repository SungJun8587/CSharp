//***************************************************************************
// AutoPotion.cs : 체력/MP 가 설정한 기준 아래로 내려가면 물약을 자동으로 쓴다(UI 비의존).
// 쓸 아이템은 PotionBar 가 고르고(등급 정책 반영), 수량/재사용 대기/효과는 서버가 검증한다.
// 서버 응답을 기다리는 동안 같은 요청을 거듭 보내지 않도록 종류마다 짧은 최소 간격을 둔다. 물약이 없으면 한 번만 알린다.
//***************************************************************************
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public sealed class AutoPotion
    {
        public const long RetryMs = 700;                 // 같은 종류를 다시 시도하기까지의 최소 간격(서버 응답/재사용 대기 대비)

        private readonly ViewerSession _s;
        private long _nextHp, _nextMp;
        private bool _warnedHp, _warnedMp;

        public AutoPotion(ViewerSession session) { _s = session; }

        public void Update(ViewSettings cfg, long now)
        {
            if (_s.State != SessionState.InZone) return;
            WorldModel w = _s.World;
            if (!w.ItemsKnown) return;                   // 가방 현황을 받기 전에는 보유 여부를 모른다
            Entity me = w.Self;
            if (me == null || me.Dead) return;
            Try(cfg.AutoPotionHp, true, cfg.AutoPotionHpPercent, cfg, w, now, ref _nextHp, ref _warnedHp);
            Try(cfg.AutoPotionMp && w.MyMaxMp > 0, false, cfg.AutoPotionMpPercent, cfg, w, now, ref _nextMp, ref _warnedMp);
        }

        private void Try(bool on, bool hp, int percent, ViewSettings cfg, WorldModel w, long now, ref long next, ref bool warned)
        {
            if (!on) return;
            int ratio = PotionBar.Ratio(w, hp);
            if (ratio > percent) { warned = false; return; }
            if (now < next) return;
            uint id = PotionBar.Pick(w, hp, cfg.PotionPolicy, ratio);
            if (w.ItemCount(id) == 0)
            {
                if (!warned) { warned = true; w.AddLog(now, 1, (hp ? "체력" : "마나") + " 물약이 없어 자동 사용을 못 합니다"); }
                return;
            }
            warned = false;
            if (w.ItemCooldownLeftMs(id, now) > 0) return;
            next = now + RetryMs;
            w.MarkAutoUse(id, now);
            _s.UseItem(id);
        }
    }
}
