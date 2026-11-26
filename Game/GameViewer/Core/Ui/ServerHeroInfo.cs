//***************************************************************************
// ServerHeroInfo.cs : 영웅 정보 창이 읽는 값을 뷰어 세션(서버가 알려 준 값)에서 모은다.
// 능력치는 서버의 ZcHeroStatsNotify 가 오면 그 값(레벨 배율 적용), 그 전(데모 등)에는 데이터 표의 기본값을 쓴다.
// 읽을 때마다 같은 UiHeroInfo 를 다시 채우므로 프레임마다 할당하지 않는다(스킬 줄은 ID 별로 한 번만 만든다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;

namespace GameViewer.Core.Ui
{
    public sealed class ServerHeroInfo : IUiHeroSource
    {
        private readonly Func<ViewerSession> _session;
        private readonly UiHeroInfo _info = new UiHeroInfo();
        private readonly Dictionary<ulong, UiHeroSkill> _skills = new Dictionary<ulong, UiHeroSkill>();      // (영웅 ID << 32 | 스킬 ID) -> 줄(이름/툴팁은 데이터가 같으면 변하지 않는다)
        private readonly List<UiHeroSkill> _order = new List<UiHeroSkill>();
        private GameData _skillsFor;

        public ServerHeroInfo(Func<ViewerSession> session) { _session = session; }

        public UiHeroInfo Get()
        {
            ViewerSession s = _session();
            UiHeroInfo h = _info;
            if (s == null) return h;
            Fill(h, s);
            return h;
        }

        private void Fill(UiHeroInfo h, ViewerSession s)
        {
            GameData d = s.Data;
            if (!ReferenceEquals(_skillsFor, d)) { _skills.Clear(); _skillsFor = d; }       // 데이터를 다시 읽었으면 이름/툴팁도 다시 만든다
            uint heroId = s.HeroId;
            h.HeroId = heroId;
            h.Name = d.HeroName(heroId);

            h.Level = s.World.MyLevel; h.MaxLevel = s.World.MyMaxLevel; h.Exp = s.World.MyExp; h.ExpToNext = s.World.MyExpToNext;
            h.CombatPower = s.World.MyCombatPower;
            h.Nickname = s.World.SelfName ?? "";
            h.RankName = s.World.RankKnown ? d.RankName(s.World.MyRank) : ""; h.Merit = s.World.MyMerit; h.Rank = s.World.MyRank;
            h.RankMerit = 0; h.NextRankMerit = 0; h.NextRankName = "";
            if (s.World.RankKnown && s.World.MyRank < d.Ranks.Count)
            {
                h.RankMerit = d.Ranks[s.World.MyRank].Merit;
                if (s.World.MyRank + 1 < d.Ranks.Count) { h.NextRankName = d.Ranks[s.World.MyRank + 1].Name; h.NextRankMerit = d.Ranks[s.World.MyRank + 1].Merit; }
            }

            GameViewer.Core.World.Entity self = s.World.Self;
            h.Hp = self != null ? self.Hp : 0;
            h.MaxHp = self != null ? self.MaxHp : 0;
            h.Mp = s.World.MyMp; h.MaxMp = s.World.MyMaxMp;

            Protocol.ZcHeroStatsNotify st = s.World.MyStats;
            if (st != null)
            {
                h.StatsFromServer = true;
                h.MaxHp = h.MaxHp > 0 ? h.MaxHp : st.MaxHp;
                h.Attack = st.Attack; h.Defense = st.Defense; h.HpRegen = st.HpRegen; h.MpRegen = st.MpRegen;
                h.AttackIntervalMs = st.AttackIntervalMs; h.AttackRange = st.AttackRange; h.Speed = st.Speed;
                if (h.MaxMp <= 0) h.MaxMp = st.MaxMp;
            }
            else
            {
                HeroRow row = d.Hero(heroId);
                h.StatsFromServer = false;
                if (row != null)
                {
                    h.Attack = row.Attack; h.Defense = row.Defense; h.AttackIntervalMs = row.AttackIntervalMs; h.AttackRange = (float)row.AttackRange; h.Speed = (float)row.Speed;
                    if (h.MaxHp <= 0) h.MaxHp = row.MaxHp;
                    if (h.MaxMp <= 0) h.MaxMp = row.MaxMp;
                }
                h.HpRegen = 0; h.MpRegen = 0;
            }

            FillSkills(h, s, heroId);

            h.Kills = s.World.KillsBySelf; h.Deaths = s.World.SelfDeaths;
            h.DamageDealt = s.World.DamageDealtBySelf; h.DamageTaken = s.World.DamageTakenBySelf;
        }

        /// <summary>보유 스킬을 장착 칸 번호 순(미장착은 뒤에 ID 순)으로 모은다.</summary>
        private void FillSkills(UiHeroInfo h, ViewerSession s, uint heroId)
        {
            GameData d = s.Data;
            h.Skills.Clear();
            _order.Clear();
            if (s.World.SkillBookKnown)
            {
                foreach (KeyValuePair<uint, byte> kv in s.World.SkillSlots)
                {
                    UiHeroSkill sk = Skill(d, heroId, kv.Key);
                    sk.Slot = kv.Value;
                    _order.Add(sk);
                }
            }
            else
            {
                List<uint> bar = s.MySkills;        // 서버가 스킬 현황을 알려 주기 전(데모 등)에는 데이터의 영웅 스킬이 스킬바 순서로 장착된 것으로 본다
                for (int i = 0; i < bar.Count; ++i)
                {
                    if (bar[i] == 0) continue;
                    UiHeroSkill sk = Skill(d, heroId, bar[i]);
                    sk.Slot = (byte)(i + 1);
                    _order.Add(sk);
                }
            }
            _order.Sort(CompareSkills);
            h.Skills.AddRange(_order);
        }

        private static int CompareSkills(UiHeroSkill a, UiHeroSkill b)
        {
            bool ea = a.Slot != 0, eb = b.Slot != 0;
            if (ea != eb) return ea ? -1 : 1;
            if (ea && a.Slot != b.Slot) return a.Slot.CompareTo(b.Slot);
            return a.Id.CompareTo(b.Id);
        }

        private UiHeroSkill Skill(GameData d, uint heroId, uint skillId)
        {
            ulong key = ((ulong)heroId << 32) | skillId;
            UiHeroSkill sk;
            if (_skills.TryGetValue(key, out sk)) return sk;
            sk = new UiHeroSkill { Id = skillId, Name = d.SkillName(skillId) };
            SkillRow r = d.Skill(skillId);
            if (r != null) BuildTip(sk.Tip, r);
            _skills[key] = sk;
            return sk;
        }

        private static string ShapeName(SkillRow r)
        {
            if (r.IsSelf) return "자신";
            if (r.IsCone) return "부채꼴";
            if (r.IsLine) return "직선";
            if (r.IsArea) return "범위";
            return "단일";
        }

        private static string Sec(uint ms) { return (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "초"; }

        /// <summary>스킬 툴팁 줄: 대상/모양, 피해/회복 비율, MP, 재사용 대기, 시전 시간, 사거리.</summary>
        public static void BuildTip(List<string> lines, SkillRow r)
        {
            lines.Add((r.IsAlly ? "아군 · " : "") + ShapeName(r) + (r.MaxTargets > 1 ? " · 최대 " + r.MaxTargets.ToString(CultureInfo.InvariantCulture) + "명" : ""));
            if (r.DamagePercent != 0 || r.FlatDamage != 0) lines.Add("피해 공격력의 " + r.DamagePercent.ToString(CultureInfo.InvariantCulture) + "%" + (r.FlatDamage != 0 ? " + " + r.FlatDamage.ToString(CultureInfo.InvariantCulture) : ""));
            if (r.Heals) lines.Add("회복 " + r.HealPercent.ToString(CultureInfo.InvariantCulture) + "%" + (r.FlatHeal != 0 ? " + " + r.FlatHeal.ToString(CultureInfo.InvariantCulture) : ""));
            if (r.MpCost != 0) lines.Add("MP " + r.MpCost.ToString(CultureInfo.InvariantCulture));
            if (r.CooldownMs != 0) lines.Add("재사용 " + Sec(r.CooldownMs));
            if (r.CastTimeMs != 0) lines.Add("시전 " + Sec(r.CastTimeMs));
            if (r.Range > 0) lines.Add("사거리 " + r.Range.ToString("0.#", CultureInfo.InvariantCulture));
        }
    }
}
