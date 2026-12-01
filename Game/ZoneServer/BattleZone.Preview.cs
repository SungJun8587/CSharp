// BattleZone.Preview.cs : 전투력 미리보기(읽기 전용). "이걸 바꾸면 전투력이 얼마나 달라지는가"를 서버가 실제 능력치 계산(StatsFor)과 같은 식으로 구해 알려 준다.
// 관리 명령이 아니므로 AdminCommands 와 무관하게 처리하고, 요청자 본인의 캐릭터만 읽는다(아무것도 바꾸지 않는다).
using System;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    private readonly PowerPreviewPet[] _previewPets = new PowerPreviewPet[ZcPowerPreviewRes.MaxEntries];     // 응답 조립용(패킷은 SendPacket 안에서 바로 직렬화되므로 존 스레드에서 재사용해도 안전하다)

    private void HandlePowerPreview(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcPowerPreviewReq.TryRead(packet, out ZcPowerPreviewReq q))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        if (q.Kind != (byte)PowerPreviewKind.Pets)
            SendPacket(player, new ZcPowerPreviewRes { Result = (byte)PowerPreviewResult.BadKind, Kind = q.Kind });
        else if (hero == null || !_pets.Enabled)
            SendPacket(player, new ZcPowerPreviewRes { Result = (byte)PowerPreviewResult.Unknown, Kind = q.Kind });
        else
            SendPacket(player, PreviewPets(player, hero));
    }

    /// <summary>입력만 바꿔 전투력을 구한다(캐릭터 상태는 읽지 않고 장비와 스킬 수만 현재 값을 쓴다). 지금 값도 같은 식으로 구하므로 차이가 실제 변화와 같다.</summary>
    private uint PowerOf(ZonePlayer player, HeroTemplate hero, uint level, uint petTier, uint petLevel, uint rank) =>
        _combatPower.Calculate(StatsFor(hero, level, petTier, petTier != 0 ? petLevel : 0u, rank, player.Equip, player.AccKind, player.AccTier), player.Skills.Count);

    private uint PowerWithPet(ZonePlayer player, HeroTemplate hero, uint petTier, uint petLevel) => PowerOf(player, hero, player.Level, petTier, petLevel, player.Rank);

    private ZcPowerPreviewRes PreviewPets(ZonePlayer player, HeroTemplate hero)
    {
        uint equipped = player.Pets.Equipped;
        uint current = PowerWithPet(player, hero, equipped, equipped != 0 ? player.Pets.LevelOf(equipped) : 0u);
        int n = 0;
        for (uint tier = 1; tier <= (uint)PetRules.MaxTier && n < _previewPets.Length; ++tier)
        {
            if (!player.Pets.Owns(tier))
                continue;
            uint level = player.Pets.LevelOf(tier);
            bool max = level >= _pets.MaxLevel;
            int equipDelta = tier == equipped ? 0 : Delta(PowerWithPet(player, hero, tier, level), current);
            int levelDelta = max ? equipDelta : Delta(PowerWithPet(player, hero, tier, level + 1), current);
            _previewPets[n++] = new PowerPreviewPet { Tier = (byte)tier, Flags = max ? PowerPreviewPet.FlagMaxLevel : (byte)0, EquipDelta = equipDelta, LevelDelta = levelDelta };
        }

        return new ZcPowerPreviewRes { Result = (byte)PowerPreviewResult.Ok, Kind = (byte)PowerPreviewKind.Pets, Count = (byte)n, Current = current, Pets = _previewPets };
    }

    private static int Delta(uint after, uint current) => (int)Math.Clamp((long)after - current, int.MinValue, int.MaxValue);

    // ------------------------------------------------------------------ 전투력 정보(유저용 전투력 창)

    private readonly PowerInfoPath[] _pathBuf = new PowerInfoPath[16];     // 길 후보(영웅 1 + 판다 레벨 1 + 판다 장착 최대 판다 수 + 계급 1 이내)

    private void HandlePowerInfo(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcPowerInfoReq.TryRead(packet, out _))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        HeroTemplate? hero = _heroes.Resolve(player.HeroId);
        SendPacket(player, hero == null ? new ZcPowerInfoRes { Result = (byte)PowerInfoResult.Unknown } : BuildPowerInfo(player, hero));
    }

    /// <summary>
    /// 지금 전투력과 그 출처, 항목별 점수, 전투력이 오르는 길을 구한다. 단계별 전투력은 스킬 점수를 뺀 값이라 서로 빼면 그 단계가 준 몫이 된다(StatsStaged 의 단계와 같은 식).
    /// 길은 "그것만 바꿨을 때" 전투력이 오르는 것만 담고 큰 순서로 최대 MaxPaths 개다.
    /// </summary>
    private ZcPowerInfoRes BuildPowerInfo(ZonePlayer player, HeroTemplate hero)
    {
        uint tier = player.Pets.Equipped, plv = tier != 0 ? player.Pets.LevelOf(tier) : 0u;
        CombatStats fin = StatsStaged(hero, player.Level, tier, plv, player.Rank, player.Equip, player.AccKind, player.AccTier, out CombatStats scaled, out CombatStats withPet, out CombatStats withEquip, player.EnhanceLevel);
        int skills = player.Skills.Count;
        uint current = _combatPower.Calculate(fin, skills);

        int n = 0;
        void Add(PowerPathKind kind, uint arg, uint power)
        {
            int d = Delta(power, current);
            if (d > 0 && n < _pathBuf.Length)
                _pathBuf[n++] = new PowerInfoPath { Kind = (byte)kind, Arg = (byte)arg, Delta = d };
        }

        if (player.Level < _levels.MaxLevel)
            Add(PowerPathKind.HeroLevel, 0, PowerOf(player, hero, player.Level + 1, tier, plv, player.Rank));
        if (tier != 0 && plv < _pets.MaxLevel)
            Add(PowerPathKind.PetLevel, tier, PowerOf(player, hero, player.Level, tier, plv + 1, player.Rank));
        if (_pets.Enabled)
            for (uint t = 1; t <= (uint)PetRules.MaxTier; ++t)
                if (t != tier && player.Pets.Owns(t))
                    Add(PowerPathKind.PetEquip, t, PowerOf(player, hero, player.Level, t, player.Pets.LevelOf(t), player.Rank));
        if (Ranks.Enabled && Ranks.Find((uint)player.Rank + 1) != null)
            Add(PowerPathKind.Rank, (uint)player.Rank + 1, PowerOf(player, hero, player.Level, tier, plv, (uint)player.Rank + 1));

        // 큰 순서(삽입 정렬: 후보가 열 개 안팎이다)
        for (int i = 1; i < n; ++i)
        {
            PowerInfoPath x = _pathBuf[i];
            int j = i - 1;
            for (; j >= 0 && _pathBuf[j].Delta < x.Delta; --j)
                _pathBuf[j + 1] = _pathBuf[j];
            _pathBuf[j + 1] = x;
        }

        return new ZcPowerInfoRes
        {
            Result = (byte)PowerInfoResult.Ok, Current = current,
            Stage0 = _combatPower.Calculate(hero.Stats, 0), Stage1 = _combatPower.Calculate(scaled, 0), Stage2 = _combatPower.Calculate(withPet, 0),
            Stage3 = _combatPower.Calculate(withEquip, 0), Stage4 = _combatPower.Calculate(fin, 0),
            Terms = Terms(_combatPower.Explain(fin, skills)),
            Count = (byte)Math.Min(n, ZcPowerInfoRes.MaxPaths), Paths = _pathBuf,
        };
    }
}
