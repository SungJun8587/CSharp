// BattleZone.Teleport.cs : 순간이동 캡슐. NPC/보스에게 자동 이동하는 중에 쓰며, 목적지는 서버가 정한다(클라이언트 좌표를 믿고 옮기지 않는다).
// 규칙: 요청 -> 사망/정의(Teleport 소모품)/보유/재사용 대기 검사 -> 목적지(NPC 표의 자리, 또는 가장 가까운 보스 출현 위치) -> 그 둘레에서 설 수 있는 자리 -> 캡슐 하나 차감 + 재사용 대기 + 순간이동.
// 어느 검사든 통과하지 못하면 수량도 재사용 대기도 건드리지 않는다. 순간이동은 FieldZoneBase.Teleport 라 이동 중단/주변 통지/본인 위치 보정이 기존 경로로 나간다.
using System;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private const float TeleportNpcStandOff = 2.4f;         // NPC 곁에 서는 거리(대화 거리 InteractRange 안, 뷰어의 TalkRange 4.5 안)
    private const float TeleportBossStandOff = 2.0f;        // 보스 출현 위치 곁에 서는 거리(뷰어의 지점 도착 거리 3.0 안)
    private const float TeleportBossMatchRange = 60.0f;     // 요청 좌표에서 이만큼 안에 있는 보스 출현 위치만 목적지로 삼는다

    private void SendTeleportResult(ZonePlayer player, TeleportResult result, uint itemId, uint cooldownMs = 0)
        => SendPacket(player, new ZcTeleportRes { Result = (byte)result, ItemId = itemId, Remaining = player.Inventory.GetCount(itemId), CooldownMs = cooldownMs });

    private void HandleTeleport(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcTeleportReq.TryRead(packet, out ZcTeleportReq req) || !float.IsFinite(req.X) || !float.IsFinite(req.Y))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        uint itemId = req.ItemId;
        if (player.IsLeaving || !player.IsAlive)
        {
            SendTeleportResult(player, TeleportResult.Dead, itemId);
            return;
        }
        ConsumableTemplate? item = _consumables.Find(itemId);
        if (item == null || !item.Teleport)
        {
            SendTeleportResult(player, TeleportResult.NotUsable, itemId);
            return;
        }
        if (player.Inventory.GetCount(itemId) == 0)
        {
            SendTeleportResult(player, TeleportResult.NotOwned, itemId);
            return;
        }
        ulong now = NowMs;
        ref ulong readyAt = ref player.ItemReadyAt(item.CooldownKey);
        if (now < readyAt)
        {
            SendTeleportResult(player, TeleportResult.Cooldown, itemId, (uint)Math.Min(readyAt - now, uint.MaxValue));
            return;
        }

        if (!TryTeleportTarget(req, out Vec2 target, out float standOff))
        {
            SendTeleportResult(player, TeleportResult.NoTarget, itemId);
            return;
        }
        if (!TryFindStandSpot(target, player.Pos, standOff, out Vec2 spot))
        {
            SendTeleportResult(player, TeleportResult.Blocked, itemId);
            return;
        }
        if (!Teleport(player.Id, spot))
        {
            SendTeleportResult(player, TeleportResult.Blocked, itemId);
            return;
        }

        player.Inventory.TryRemove(itemId, 1, out _);
        readyAt = now + item.CooldownMs;
        player.SaveDirty = true;
        SendTeleportResult(player, TeleportResult.Ok, itemId);
        QuestCount(player, QuestData.Kind.UseItem, itemId);
    }

    /// <summary>요청이 가리키는 목적지. NPC 는 이 존의 NPC 표 자리, 보스는 요청 좌표에서 가장 가까운(범위 안의) 이 존의 보스 출현 위치.</summary>
    private bool TryTeleportTarget(in ZcTeleportReq req, out Vec2 target, out float standOff)
    {
        target = default;
        standOff = TeleportNpcStandOff;
        if (req.Kind == (byte)TeleportKind.Npc)
        {
            NpcData.Npc? npc = _npcs.Find(req.TargetId);
            if (npc == null || npc.ZoneId != ZoneId)
                return false;
            target = new Vec2(npc.X, npc.Y);
            return true;
        }
        if (req.Kind == (byte)TeleportKind.Boss && _bossData != null && _monsters.Data != null)
        {
            float best = TeleportBossMatchRange * TeleportBossMatchRange;
            bool found = false;
            foreach (SpawnEntry sp in _monsters.Data.Spawns)
            {
                if (sp.ZoneId != ZoneId || _bossData.FindByMonster(sp.MonsterId) == null)
                    continue;
                float dx = sp.X - req.X, dy = sp.Y - req.Y, d = dx * dx + dy * dy;
                if (d > best)
                    continue;
                best = d;
                target = new Vec2(sp.X, sp.Y);
                found = true;
            }
            standOff = TeleportBossStandOff;
            return found;
        }
        return false;
    }

    /// <summary>target 둘레(standOff 에서 시작해 조금씩 넓혀 가며)에서 설 수 있는 자리를 찾는다. 영웅이 있던 쪽을 먼저 본다.</summary>
    private bool TryFindStandSpot(Vec2 target, Vec2 from, float standOff, out Vec2 spot)
    {
        float baseAngle = MathF.Atan2(from.Y - target.Y, from.X - target.X);
        for (int ring = 0; ring < 3; ++ring)
        {
            float r = standOff + ring * 1.2f;
            for (int i = 0; i < 16; ++i)
            {
                float a = baseAngle + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * (MathF.PI / 8f);
                Vec2 p = new Vec2(target.X + MathF.Cos(a) * r, target.Y + MathF.Sin(a) * r);
                if (IsWalkable(p))
                {
                    spot = p;
                    return true;
                }
            }
        }
        spot = default;
        return false;
    }
}
