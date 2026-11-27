// BattleZone.Rank.cs : 계급(공적치와 진급 심사). 계급표는 Rank.json 이고 서버는 공적치를 쌓고 진급을 판정한다.
// 규칙: 처치 -> 공적치 적립(본인에게 통지) / 진급 요청 -> 없는 NPC/다른 존/사망/거리/최고 계급/레벨/공적치 검사 -> 계급 +1 -> 결과 + 계급 통지 + 이름 통지(주변) + 능력치 -> 즉시 저장.
using System;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    /// <summary>계급 데이터(없으면 비어 있어 계급 기능이 꺼진다). 시작할 때 한 번 정한다.</summary>
    public RankData Ranks { get; set; } = new RankData();

    /// <summary>
    /// 입장 때 저장된 계급/공적치를 복원한다. 표가 줄어 넘치는 계급은 보정한다. 표가 없는(꺼진) 서버는 값을 건드리지 않고 그대로 들고 있다가 다시 저장한다:
    /// 설정 실수로 Rank.json 이 잠깐 빠져도 접속만 해도 저장된 계급과 공적치가 0 으로 지워지지 않게 한다(능력치 보너스와 통지는 표가 있을 때만 한다).
    /// </summary>
    private void RestoreRank(ZonePlayer player, PlayerState? restore)
    {
        player.Rank = restore == null ? (byte)0 : Ranks.Enabled ? Ranks.Clamp(restore.Rank) : restore.Rank;
        player.Merit = restore?.Merit ?? 0u;
    }

    private void SendRank(ZonePlayer player)
    {
        if (Ranks.Enabled)
            SendPacket(player, new ZcRankNotify { Rank = player.Rank, Merit = player.Merit });
    }

    /// <summary>다른 플레이어에게 보여 줄 계급. 계급표가 꺼진 서버는 저장값을 들고만 있으므로 보여 주지 않는다(0).</summary>
    private byte ShownRank(ZonePlayer player) => Ranks.Enabled ? player.Rank : (byte)0;

    /// <summary>주변 플레이어(와 본인)에게 이 플레이어의 이름과 계급을 다시 알린다(진급할 때).</summary>
    private void BroadcastName(ZonePlayer player)
    {
        if (player.Name.Length != 0)
            BroadcastPacket(player, new ZcPlayerNameNotify { EntityId = player.Id, Name = player.Name, Rank = ShownRank(player) });
    }

    /// <summary>몬스터를 잡은 플레이어에게 공적치를 쌓는다(monsterExp 는 경험치 지급이 이미 조회한 값). 계급이 없는 서버면 아무것도 하지 않는다. 존 스레드에서만 부른다.</summary>
    private void GrantMerit(ZonePlayer player, Monster slain, uint monsterExp)
    {
        if (!Ranks.Enabled)
            return;
        uint add = Ranks.MeritFor(monsterExp, slain.IsBoss);
        if (add == 0)
            return;                         // 경험치 보상이 없는 몬스터는 공적치도 없다
        add = AccessoryData.Boost(add, Accessories.MeritPermille(player.AccKind, player.AccTier), ref player.MeritBonusCarry);        // 징표 등 낀 장신구의 공적치 보너스
        player.Merit = (uint)Math.Min((ulong)player.Merit + add, uint.MaxValue);
        player.SaveDirty = true;
        SendRank(player);
    }

    private void HandleRankPromote(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcRankPromoteReq.TryRead(packet, out ZcRankPromoteReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        RankPromoteResult r = PromoteAtNpc(player, req.NpcId);
        SendPacket(player, new ZcRankPromoteRes { NpcId = req.NpcId, Result = (byte)r, Rank = player.Rank });
        if (r != RankPromoteResult.Ok)
            return;

        ApplyRankChange(player);
    }

    /// <summary>계급이 바뀐 뒤: 본인에게 계급/공적치 통지, 주변에 이름(계급) 다시 알림, 영웅 능력치 재적용(전투력 갱신 포함), 저장. 진급과 관리 명령이 같이 쓴다.</summary>
    private void ApplyRankChange(ZonePlayer player)
    {
        SendRank(player);
        BroadcastName(player);
        ApplyHeroStats(player);              // 계급 보너스가 영웅 능력치에 들어간다(판다 보정과 같은 경로)
        SaveNow(player);
    }

    private RankPromoteResult PromoteAtNpc(ZonePlayer player, uint npcId)
    {
        NpcReach reach = ReachNpc(player, npcId, NpcKind.Promote, out _);
        if (reach == NpcReach.Unknown || !Ranks.Enabled)
            return RankPromoteResult.Unknown;
        if (reach == NpcReach.Dead)
            return RankPromoteResult.Dead;
        if (reach == NpcReach.TooFar)
            return RankPromoteResult.TooFar;
        RankRow? next = Ranks.Find((uint)player.Rank + 1);
        if (next == null)
            return RankPromoteResult.MaxRank;
        if (player.Level < next.MinLevel)
            return RankPromoteResult.LevelTooLow;
        if (player.Merit < next.Merit)
            return RankPromoteResult.MeritTooLow;

        player.Rank = (byte)next.Rank;
        player.SaveDirty = true;
        return RankPromoteResult.Ok;
    }
}
