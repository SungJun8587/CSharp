//***************************************************************************
// AccessoryInfo.cs : 장신구 부품. 종류 이름(AccessoryNames), 장신구 현황(UiAccessoryInfo: 낀 종류/단계, 종류별 갖고 있는 단계, 효과 표), 그 원본(IUiAccessorySource)과
// 서버가 알려 준 현황을 읽는 ServerAccessorySource. 장신구는 한 칸에 한 종류(반지/목걸이/귀걸이/부적/징표/발찌)의 한 단계만 낄 수 있고 종류마다 효과가 다르다
// (반지 = 공격력, 목걸이 = 방어력/체력, 귀걸이 = MP, 부적 = 처치 경험치, 징표 = 처치 공적치). 따로 창은 없다: 가방의 장비 탭이 부위 보기 '장신구'로 갖고 있는
// 장신구를 보여 주고 [장착](ZcAccessoryWearReq)을 보내며, 영웅 정보 창의 장비 탭이 낀 장신구를 6번째 칸으로 보여 주고 장비 합계에 더한다.
// 전투 중에는 서버가 거절하고(InCombat) 그 이유는 LastFailure 로 가방 정보 칸에 나온다.
//***************************************************************************
using System;
using Core.Ui;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    /// <summary>종류 이름과 단계 색(단계 이름/색은 장비와 같다).</summary>
    public static class AccessoryNames
    {
        public const int Kinds = ZcAccessoryNotify.Kinds;
        public static readonly string[] Kind = { "반지", "목걸이", "귀걸이", "부적", "징표", "발찌" };

        public static string KindName(int kind) { return kind >= 0 && kind < Kinds ? Kind[kind] : "?"; }
        public static string ItemName(int kind, int tier) { return tier >= 1 && tier <= EquipNames.Tiers ? EquipNames.Tier[tier - 1] + " " + KindName(kind) : KindName(kind); }
    }

    /// <summary>장신구 현황: 낀 종류/단계(단계 0 = 안 낌)와 종류별로 갖고 있는 단계(비트 1 &lt;&lt; 단계), 효과 표.</summary>
    public sealed class UiAccessoryInfo
    {
        public bool Known;
        public AccessoryTable Table = new AccessoryTable();
        public int Kind, Tier;
        public readonly byte[] Owned = new byte[AccessoryNames.Kinds];

        public bool Owns(int kind, int tier) { return kind >= 0 && kind < AccessoryNames.Kinds && tier >= 1 && tier <= EquipNames.Tiers && (Owned[kind] & (1 << tier)) != 0; }
        public bool IsWorn(int kind, int tier) { return Tier != 0 && Kind == kind && Tier == tier; }
        public int OwnedCount() { int n = 0; for (int k = 0; k < Owned.Length; ++k) for (int t = 1; t <= EquipNames.Tiers; ++t) if ((Owned[k] & (1 << t)) != 0) ++n; return n; }
    }

    public interface IUiAccessorySource
    {
        UiAccessoryInfo Get();
        /// <summary>갖고 있는 장신구를 끼겠다고 요청한다(결과는 현황 통지와 LastFailure 로 화면에 반영).</summary>
        void Wear(int kind, int tier);
        /// <summary>마지막 장착 요청이 실패했다면 그 이유(성공했거나 요청이 없으면 빈 글).</summary>
        string LastFailure();
    }

    public sealed class FixedAccessorySource : IUiAccessorySource
    {
        public readonly UiAccessoryInfo Info;
        public string Failure = "";
        public int WearCalls, LastKind, LastTier;
        public FixedAccessorySource(UiAccessoryInfo info) { Info = info; }
        public UiAccessoryInfo Get() { return Info; }
        public void Wear(int kind, int tier) { ++WearCalls; LastKind = kind; LastTier = tier; }
        public string LastFailure() { return Failure; }
    }

    /// <summary>뷰어 세션이 서버에게 받은 장신구 현황을 읽는다.</summary>
    public sealed class ServerAccessorySource : IUiAccessorySource
    {
        private readonly Func<ViewerSession> _session;
        private readonly UiAccessoryInfo _info = new UiAccessoryInfo();
        public ServerAccessorySource(Func<ViewerSession> session) { _session = session; }

        public UiAccessoryInfo Get()
        {
            ViewerSession s = _session();
            if (s != null && s.Data != null) _info.Table = s.Data.Accessories;
            if (s == null || s.State != SessionState.InZone || !s.World.AccessoryKnown) { _info.Known = false; _info.Kind = 0; _info.Tier = 0; Array.Clear(_info.Owned, 0, _info.Owned.Length); return _info; }
            _info.Known = true;
            _info.Kind = s.World.MyAccKind; _info.Tier = s.World.MyAccTier;
            Array.Copy(s.World.MyAccOwned, _info.Owned, AccessoryNames.Kinds);
            return _info;
        }

        public void Wear(int kind, int tier) { ViewerSession s = _session(); if (s != null) s.WearAccessory((byte)kind, (byte)tier); }

        public string LastFailure()
        {
            ViewerSession s = _session();
            ZcAccessoryWearRes r = s != null ? s.World.LastAccessoryWear : null;
            return r != null && r.Result != 0 ? ZcAccessoryWearRes.Text(r.Result) : "";
        }
    }
}
