// BattleZone.Npc.cs : NPC 선물(판다). NPC 의 위치/단계는 Npc.json 이고 서버는 받는 사람을 검증한다.
// 규칙: 요청 -> 없는 NPC/다른 존/사망/거리/레벨/보유 검사 -> 판다 지급(처음이면 장착) -> 결과 + 보유 현황 + 능력치 통지 -> 즉시 저장.
using System;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private void HandleNpcGift(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcNpcGiftReq.TryRead(packet, out ZcNpcGiftReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        NpcGiftResult r = GiftFromNpc(player, req.NpcId, out uint tier);
        SendPacket(player, new ZcNpcGiftRes { NpcId = req.NpcId, Result = (byte)r, Tier = (byte)tier });
        if (r != NpcGiftResult.Ok)
            return;

        SendPetBook(player);
        ApplyHeroStats(player);
        SaveNow(player);
    }

    /// <summary>NPC 에게 요청을 할 수 있는 자리인지의 공통 검사(선물과 진급이 같이 쓴다). 없는 NPC/종류가 다름/다른 존이면 Unknown, 그다음 사망, 거리 순서.</summary>
    private enum NpcReach : byte { Ok, Unknown, Dead, TooFar }

    private NpcReach ReachNpc(ZonePlayer player, uint npcId, NpcKind kind, out NpcData.Npc? npc)
    {
        npc = _npcs.Find(npcId);
        if (npc == null || npc.Kind != kind || npc.ZoneId != ZoneId)
            return NpcReach.Unknown;
        if (!player.IsAlive)
            return NpcReach.Dead;
        return NearNpc(player, npc) ? NpcReach.Ok : NpcReach.TooFar;
    }

    /// <summary>NPC 에게 말을 걸 만큼 가까운가(존/사망 검사는 호출한 쪽이 한다).</summary>
    private static bool NearNpc(ZonePlayer player, NpcData.Npc npc)
        => Vec2.DistanceSq(player.Pos, new Vec2(npc.X, npc.Y)) <= NpcData.InteractRange * NpcData.InteractRange;

    private NpcGiftResult GiftFromNpc(ZonePlayer player, uint npcId, out uint tier)
    {
        tier = 0;
        NpcReach reach = ReachNpc(player, npcId, NpcKind.PetGift, out NpcData.Npc? npc);
        PetTierTemplate? t = npc != null && _pets.Enabled ? _pets.FindTier(npc.PetTier) : null;
        if (reach == NpcReach.Unknown || t == null)
            return NpcGiftResult.Unknown;
        if (reach == NpcReach.Dead)
            return NpcGiftResult.Dead;
        if (reach == NpcReach.TooFar)
            return NpcGiftResult.TooFar;
        if (player.Pets.Owns(t.Tier))
            return NpcGiftResult.AlreadyOwned;
        if (player.Level < Math.Max(npc!.MinLevel, t.UnlockLevel))
            return NpcGiftResult.LevelTooLow;

        player.Pets.Add(t.Tier);
        if (player.Pets.Equipped == 0)
            player.Pets.Equip(t.Tier);          // 처음 가진 판다는 바로 장착한다
        player.SaveDirty = true;
        tier = t.Tier;
        return NpcGiftResult.Ok;
    }
}
