//***************************************************************************
// ServerPowerSource.cs : 전투력 창이 읽는 값을 뷰어 세션(서버가 알려 준 전투력 정보 + 데이터 표)에서 모은다.
// 전투력이나 판다/계급 현황이 바뀌면 서버에 다시 묻고(창이 열려 있을 때만, 0.4초에 한 번 이하), 길에 붙는 설명(필요 경험치, 진급 조건)은 내가 가진 값으로 만든다.
// 같은 입력이면 지난번에 만든 글자를 그대로 쓴다(프레임마다 새로 만들지 않는다).
//***************************************************************************
using System;
using System.Globalization;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public sealed class ServerPowerSource : IUiPowerSource
    {
        public const int ColorBase = unchecked((int)0xFF8CA0C0), ColorLevel = unchecked((int)0xFFF0C860), ColorPet = unchecked((int)0xFF7FC8A0), ColorEquip = unchecked((int)0xFFE89A4A), ColorRank = unchecked((int)0xFFB48CF0), ColorSkill = unchecked((int)0xFF5AA0F0);
        private static readonly string[] SourceNames = { "기본", "레벨", "판다", "장비", "계급", "스킬" };
        private static readonly int[] SourceColors = { ColorBase, ColorLevel, ColorPet, ColorEquip, ColorRank, ColorSkill };
        private static readonly string[] TermNames = { "공격", "방어", "체력", "MP", "회복", "스킬" };
        private static readonly int[] TermColors = { unchecked((int)0xFFE8645A), unchecked((int)0xFF8AA4C8), unchecked((int)0xFF6BD48A), unchecked((int)0xFF5AA0F0), unchecked((int)0xFF5ACFC0), unchecked((int)0xFFB48CF0) };

        private readonly Func<ViewerSession> _session;
        private readonly Func<long> _now;
        private readonly UiPowerInfo _info = new UiPowerInfo();
        private WorldModel _askedWorld; private int _askedDirty; private long _askedMs = -100000;
        private ZcPowerInfoRes _builtFor; private string _builtKey = "";

        public ServerPowerSource(Func<ViewerSession> session, Func<long> now) { _session = session; _now = now; }

        public UiPowerInfo Get()
        {
            ViewerSession s = _session();
            UiPowerInfo b = _info;
            if (s == null || s.State != SessionState.InZone || s.Data == null) { b.Known = false; b.Message = ""; return b; }
            Ask(s);
            ZcPowerInfoRes r = s.World.LastPowerInfo;
            if (r == null || r.Result != 0) { b.Known = false; b.Message = r != null ? "전투력 정보를 받을 수 없습니다." : ""; return b; }
            string key = Key(s.World);
            if (!ReferenceEquals(_builtFor, r) || key != _builtKey) { Fill(b, r, s.Data, s.World, s.HeroId); _builtFor = r; _builtKey = key; }
            return b;
        }

        /// <summary>길의 설명에 들어가는 내 값이 바뀌었는지 보는 열쇠(경험치, 공적, 레벨, 계급, 판다 현황).</summary>
        private static string Key(WorldModel w)
        {
            ZcPetNotify book = w.MyPets;
            long pet = 0;
            if (book != null) for (int i = 0; i < book.Count; ++i) pet = pet * 31 + book.Levels[i] * 1000003L + book.Exps[i];
            return w.MyLevel + ":" + w.MyExp + ":" + w.MyExpToNext + ":" + w.MyMerit + ":" + w.MyRank + ":" + w.MyCombatPower + ":" + pet + ":" + (book != null ? book.Equipped : 0);
        }

        /// <summary>전투력이나 판다/계급 현황이 바뀌었거나 처음이면 서버에 묻는다. 요청은 0.4초에 한 번을 넘지 않는다.</summary>
        private void Ask(ViewerSession s)
        {
            int dirty = s.World.PowerPreviewDirty;
            bool fresh = !ReferenceEquals(_askedWorld, s.World) || dirty != _askedDirty;
            long now = _now();
            if (!fresh || now - _askedMs < 400 || !s.SendPowerInfo()) return;
            _askedWorld = s.World; _askedDirty = dirty; _askedMs = now;
        }

        private static string Num(long v) { return v.ToString("N0", CultureInfo.InvariantCulture); }

        /// <summary>서버 응답과 내 값(데이터 표, 월드)으로 창 모델을 채운다. 세션 없이 시험할 수 있게 정적이다.</summary>
        public static void Fill(UiPowerInfo b, ZcPowerInfoRes r, GameData d, WorldModel w, uint heroId)
        {
            b.Known = true; b.Message = "";
            b.HeroName = d.HeroName(heroId); b.Level = w.MyLevel; b.Total = r.Current;
            b.Sources.Clear(); b.Terms.Clear(); b.Paths.Clear();
            long[] src = r.Sources();
            for (int i = 0; i < 6; ++i) b.Sources.Add(new UiPowerPart { Name = SourceNames[i], Color = SourceColors[i], Value = src[i] });
            for (int i = 0; i < 6; ++i) b.Terms.Add(new UiPowerPart { Name = TermNames[i], Color = TermColors[i], Value = r.Terms.Terms[i] });
            for (int i = 0; i < r.Paths.Length; ++i)
            {
                PowerInfoPath p = r.Paths[i];
                UiPowerPath row = new UiPowerPath { Delta = p.Delta };
                if (p.Kind == (byte)PowerPathKind.HeroLevel)
                {
                    row.Color = ColorLevel; row.Label = "레벨 업  Lv " + w.MyLevel + " → " + (w.MyLevel + 1);
                    row.Sub = w.MyExpToNext > 0 ? "경험치 " + Num(Math.Max(0L, (long)w.MyExpToNext - w.MyExp)) + " 남음" : "";
                }
                else if (p.Kind == (byte)PowerPathKind.PetLevel || p.Kind == (byte)PowerPathKind.PetEquip)
                {
                    PetTierRow t; string name = d.PetTiers.TryGetValue(p.Arg, out t) ? t.Name : "판다";
                    ZcPetNotify book = w.MyPets;
                    int idx = -1;
                    for (int k = 0; book != null && k < book.Count; ++k) if (book.Tiers[k] == p.Arg) idx = k;
                    row.Color = ColorPet;
                    if (p.Kind == (byte)PowerPathKind.PetLevel)
                    {
                        row.Label = name + " 레벨 업" + (idx >= 0 ? "  Lv " + book.Levels[idx] + " → " + (book.Levels[idx] + 1) : "");
                        row.Sub = idx >= 0 && book.ExpToNexts[idx] > 0 ? "경험치 " + Num(Math.Max(0L, (long)book.ExpToNexts[idx] - book.Exps[idx])) + " 남음" : "";
                    }
                    else
                    {
                        row.Label = name + " 장착"; row.Sub = "보유 중 · 판다 창에서 바꿉니다"; row.Ready = true;
                    }
                }
                else if (p.Kind == (byte)PowerPathKind.Rank)
                {
                    row.Color = ColorRank;
                    RankRow rk = p.Arg < d.Ranks.Count ? d.Ranks[p.Arg] : null;
                    row.Label = (rk != null ? rk.Name : "다음 계급") + " 진급";
                    if (rk != null)
                    {
                        bool lvOk = w.MyLevel >= rk.MinLevel, meritOk = w.MyMerit >= rk.Merit;
                        row.Ready = lvOk && meritOk;
                        row.Sub = row.Ready ? "조건 충족 · 진급 NPC에게" : (!lvOk ? "레벨 " + rk.MinLevel + " 필요" : "") + (!lvOk && !meritOk ? ", " : "") + (!meritOk ? "공적 " + Num((long)rk.Merit - w.MyMerit) + " 더 필요" : "");
                    }
                }
                else continue;
                b.Paths.Add(row);
            }
        }
    }
}
