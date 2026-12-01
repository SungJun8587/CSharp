// BattleZone.Teleport.cs : 순간이동 캡슐. 유저가 캡슐 칸을 눌러야만 쓰며(자동 사용은 없다), 목적지는 NPC 번호나 보스 출현 위치로만 서버가 정한다(클라이언트 좌표를 믿고 옮기지 않는다).
// 규칙: 요청 -> 사망/정의(Teleport 소모품)/보유/재사용 대기 검사 -> 기절/속박/전투 중이면 거절 -> 목적지(NPC 표의 자리, 또는 가장 가까운 보스 출현 위치) -> 너무 가까우면 거절 -> 그 둘레에서 설 수 있는 자리 -> 캡슐 하나 차감 + 재사용 대기 + 순간이동.
// 어느 검사든 통과하지 못하면 수량도 재사용 대기도 건드리지 않는다. 순간이동은 FieldZoneBase.Teleport 라 이동 중단/주변 통지/본인 위치 보정이 기존 경로로 나간다.
using System;
using System.Collections.Generic;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private const float TeleportNpcStandOff = 2.4f;         // NPC 곁에 서는 거리(대화 거리 InteractRange 안, 뷰어의 TalkRange 4.5 안)
    private const float TeleportBossStandOff = 2.0f;        // 보스 출현 위치 곁에 서는 거리(뷰어의 지점 도착 거리 3.0 안)
    private const float TeleportMinDistance = 20.0f;      // 목적지가 이보다 가까우면 쓸 수 없다(캡슐 낭비 방지, 걸어서 몇 초 거리)
    private const float TeleportBossMatchRange = 60.0f;     // 요청 좌표에서 이만큼 안에 있는 보스 출현 위치만 목적지로 삼는다
    private const uint GateKeeperIdBase = 0x40000000u;      // 차원의 문지기 NPC 번호(뷰어 ZoneGates.KeeperIdBase 와 같다). 표에 없고 관문마다 번호 = 기준 + 존*16 + 관문 순번
    private const float GateKeeperInset = 1.6f;             // 문지기가 관문 가장자리에서 안쪽으로 서는 거리(뷰어 ZoneGates.KeeperInset 와 같다)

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
        ConsumableGate gate = CheckConsumable(player, itemId, teleport: true, out ConsumableTemplate? item, out ulong now, out uint cooldownLeft);
        if (gate != ConsumableGate.Ok)
        {
            SendTeleportResult(player, gate switch
            {
                ConsumableGate.Dead => TeleportResult.Dead,
                ConsumableGate.NotOwned => TeleportResult.NotOwned,
                ConsumableGate.Cooldown => TeleportResult.Cooldown,
                _ => TeleportResult.NotUsable,
            }, itemId, cooldownLeft);
            return;
        }

        if (IsStunned(player) || IsRooted(player))
        {
            SendTeleportResult(player, TeleportResult.Disabled, itemId);
            return;
        }
        if (InCombat(player))
        {
            SendTeleportResult(player, TeleportResult.InCombat, itemId);
            return;
        }
        if (!TryTeleportTarget(req, out Vec2 target, out float standOff))
        {
            SendTeleportResult(player, TeleportResult.NoTarget, itemId);
            return;
        }
        float dx = target.X - player.Pos.X, dy = target.Y - player.Pos.Y;
        if (dx * dx + dy * dy < TeleportMinDistance * TeleportMinDistance)
        {
            SendTeleportResult(player, TeleportResult.TooClose, itemId);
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
        player.ItemReadyAt(item!.CooldownKey) = now + item.CooldownMs;      // 이동·통지 뒤에 다시 가져온다(참조를 오래 쥐지 않는다)
        player.SaveDirty = true;
        SendInventory(player);                                              // 줄어든 수량을 가방 현황으로 알린다(뷰어의 캡슐 개수는 이 통지로 바뀐다)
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
            if (req.TargetId >= GateKeeperIdBase)
                return TryGateKeeperTarget(req.TargetId, out target);
            NpcData.Npc? npc = _npcs.Find(req.TargetId);
            if (npc == null || npc.ZoneId != ZoneId)
                return false;
            target = new Vec2(npc.X, npc.Y);
            return true;
        }
        if (req.Kind == (byte)TeleportKind.Boss)
        {
            float best = TeleportBossMatchRange * TeleportBossMatchRange;
            bool found = false;
            foreach (Vec2 sp in BossSpawnSpots())
            {
                float dx = sp.X - req.X, dy = sp.Y - req.Y, d = dx * dx + dy * dy;
                if (d > best)
                    continue;
                best = d;
                target = sp;
                found = true;
            }
            standOff = TeleportBossStandOff;
            return found;
        }
        return false;
    }

    /// <summary>
    /// 차원의 문지기는 NPC 표에 없고 뷰어가 관문(ZoneLink)마다 세운다(번호 = 기준 + 존*16 + 대상 존이 있는 관문의 순번). 같은 규칙으로 이 존의 관문에서 그 자리를 계산한다.
    /// 관문 가장자리 중심에서 안쪽으로 GateKeeperInset 만큼 들어온 곳이다.
    /// </summary>
    private bool TryGateKeeperTarget(uint id, out Vec2 target)
    {
        target = default;
        uint n = id - GateKeeperIdBase;
        if (n / 16u != ZoneId)
            return false;
        int want = (int)(n % 16u), idx = 0;
        foreach (ZoneGateLink g in _gates)
        {
            if (g.TargetZone == 0 || idx++ != want)
                continue;
            switch (g.Edge)
            {
                case 'W': target = new Vec2(_minX + GateKeeperInset, g.Pos); break;
                case 'E': target = new Vec2(_maxX - GateKeeperInset, g.Pos); break;
                case 'N': target = new Vec2(g.Pos, _minY + GateKeeperInset); break;
                default: target = new Vec2(g.Pos, _maxY - GateKeeperInset); break;
            }
            return true;
        }
        return false;
    }

    private Vec2[]? _bossSpots;

    /// <summary>이 존의 보스 출현 위치. 스폰 표와 보스 표는 실행 중 바뀌지 않으므로 처음 쓸 때 한 번만 모아 둔다.</summary>
    private Vec2[] BossSpawnSpots()
    {
        if (_bossSpots != null)
            return _bossSpots;
        List<Vec2> spots = new List<Vec2>();
        if (_bossData != null && _monsters.Data != null)
            foreach (SpawnEntry sp in _monsters.Data.Spawns)
                if (sp.ZoneId == ZoneId && _bossData.FindByMonster(sp.MonsterId) != null)
                    spots.Add(new Vec2(sp.X, sp.Y));
        return _bossSpots = spots.ToArray();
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
