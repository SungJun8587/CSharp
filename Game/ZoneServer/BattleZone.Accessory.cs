// BattleZone.Accessory.cs : 장신구(한 칸, 종류 6 x 단계 6). 캐릭터는 갖고 있는 장신구 중 한 개만 끼며, 종류마다 효과가 다르다.
// 능력치 효과(공격/방어/체력/MP)는 장비와 같은 경로로 영웅 능력치에 더해지고(StatsStaged: 레벨 배율 -> 판다 -> 장비 + 장신구 -> 계급) 전투력에도 들어간다.
// 획득 효과(경험치/공적치)는 몬스터 처치 보상에만 곱해지고 전투력에는 들어가지 않는다(OnEntityDied, GrantMerit).
// 이 파일은 장신구 데이터, 처치 보상(드롭), 플레이어의 장착 요청(전투 중에는 바꿀 수 없다)과 저장한 장신구의 복원을 둔다.
// 낀 종류/단계와 갖고 있는 단계는 PlayerState 로 저장되며 players 표의 acc_worn/acc_owned 열에 들어간다.
using System;
using System.Collections.Generic;
using Game.ZoneCommon;
using Game.ZoneCore;

namespace Game.ZoneServer;

public sealed partial class BattleZone
{
    public AccessoryData Accessories { get; set; } = new AccessoryData();

    /// <summary>몬스터별 장신구 드롭표(AccessoryDrop.json). 비어 있으면 장신구를 떨어뜨리지 않는다. 구동 전에 정한다.</summary>
    public AccessoryDropData AccessoryDrops { get; set; } = new AccessoryDropData();

    private readonly Random _accessoryDropRng;

    /// <summary>낀 장신구(발찌)의 이동 속도 보너스까지 반영한 영웅 기본 속도(이동속도 버프 전).</summary>
    private float HeroSpeedOf(ZonePlayer player, HeroTemplate hero) => Accessories.SpeedOf(hero.Speed, player.AccKind, player.AccTier);

    /// <summary>낀 장신구에 맞춰 이동 속도를 다시 정한다. 이동 중이면 본인과 주변에 새 속도로 이동을 다시 알린다. 속도가 바뀌었으면 true.</summary>
    private bool ApplyHeroSpeed(ZonePlayer player, HeroTemplate hero) => ChangeBaseSpeed(player.Id, HeroSpeedOf(player, hero));

    /// <summary>내 장신구 현황(낀 종류/단계와 갖고 있는 단계)을 알린다.</summary>
    private void SendAccessory(ZonePlayer player) => SendPacket(player, ZcAccessoryNotify.From(player.AccKind, player.AccTier, player.AccOwned));

    /// <summary>
    /// 입장 때 저장된 장신구를 복원한다. 갖고 있는 단계는 1~6 비트만 남기고, 낀 것은 갖고 있는 것만 인정한다. 표가 켜져 있는데 표에 없는 칸이 된 장신구는 벗긴다(갖고 있는 것은 남는다).
    /// 표가 없는(꺼진) 서버는 값을 건드리지 않고 그대로 들고 있다가 다시 저장한다: 설정 실수로 표가 잠깐 빠져도 접속만 해서 장신구가 지워지지 않게 한다.
    /// </summary>
    private void RestoreAccessory(ZonePlayer player, PlayerState? restore)
    {
        for (int k = 0; k < AccessoryData.Kinds; ++k)
            player.AccOwned[k] = restore == null ? (byte)0 : (byte)(restore.AccOwned[k] & 0x7E);
        byte kind = restore == null ? (byte)0 : restore.AccKind, tier = restore == null ? (byte)0 : restore.AccTier;
        if (tier == 0 || kind >= AccessoryData.Kinds || tier > AccessoryData.MaxTier || !TierBits.Has(player.AccOwned[kind], tier) || (Accessories.Enabled && !Accessories.CanWear(kind, tier)))
            kind = tier = 0;
        player.AccKind = kind;
        player.AccTier = tier;
    }

    /// <summary>장신구 드롭 굴림이 쓰는 규칙(TierDrops.Roll). 종류 6칸, 표에 있는 단계만, 가진 단계는 제외, 얻으면 바로 갖게 한다.</summary>
    private readonly struct AccessoryDropRules : ITierDropRules
    {
        private readonly AccessoryData _accessories;
        private readonly ZonePlayer _player;
        public AccessoryDropRules(AccessoryData accessories, ZonePlayer player) { _accessories = accessories; _player = player; }
        public uint Groups => AccessoryData.Kinds;
        public uint Any => AccessoryDropRow.AnyKind;
        public bool CanWear(uint group, uint tier) => _accessories.CanWear(group, tier);
        public bool Owns(uint group, uint tier) => BattleZone.OwnsAccessory(_player, group, tier);
        public void Grant(uint group, uint tier) => BattleZone.GiveAccessory(_player, group, tier);
    }

    /// <summary>그 종류/단계의 장신구를 갖게 한다(끼우지는 않는다). 드롭과 퀘스트 보상이 같이 쓴다.</summary>
    private static void GiveAccessory(ZonePlayer player, uint kind, uint tier) => player.AccOwned[kind] = TierBits.With(player.AccOwned[kind], tier);

    private static bool OwnsAccessory(ZonePlayer player, uint kind, uint tier) => TierBits.Has(player.AccOwned[kind], tier);

    /// <summary>전투 중인가: 마지막으로 때리거나 맞은 뒤 AccessoryData.CombatLockMs 가 지나지 않았다(OnEntityDamaged 가 CombatUntilMs 를 정한다).</summary>
    private bool InCombat(ZonePlayer player) => NowMs < player.CombatUntilMs;

    // ------------------------------------------------------------------------------------------------
    // 처치 보상과 플레이어 장착 요청
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 몬스터를 잡은 플레이어에게 장신구 드롭표대로 장신구를 준다(지면에 떨어뜨리지 않고 바로 갖게 한다). 행마다 독립적으로 굴리며,
    /// 이미 갖고 있는 종류/단계는 나오지 않는다(AnyKind 행은 그 단계를 아직 갖지 않은 종류 중에서 고른다). 끼지는 않는다.
    /// 얻은 것이 있으면 장신구 현황(ZcAccessoryNotify)을 한 번 보내고 얻은 칸마다 ZcAccessoryGainNotify 를 보낸 뒤 바로 저장한다. 존 스레드에서만 부른다.
    /// </summary>
    private void GrantAccessoryDrops(ZonePlayer player, Monster slain)
    {
        if (!Accessories.Enabled || player.IsLeaving)
            return;
        IReadOnlyList<AccessoryDropRow>? rows = AccessoryDrops.Find(slain.Template.Id);
        if (rows == null)
            return;

        Span<byte> gainKind = stackalloc byte[AccessoryDropRow.MaxPerKill];
        Span<byte> gainTier = stackalloc byte[AccessoryDropRow.MaxPerKill];
        int gained = TierDrops.Roll(rows, _accessoryDropRng, new AccessoryDropRules(Accessories, player), gainKind, gainTier);
        if (gained == 0)
            return;

        player.SaveDirty = true;
        SendAccessory(player);
        for (int i = 0; i < gained; ++i)
            SendPacket(player, new ZcAccessoryGainNotify { Kind = gainKind[i], Tier = gainTier[i] });
        SaveNow(player);
    }

    private void HandleAccessoryWear(ZonePlayer player, ReadOnlySpan<byte> packet)
    {
        if (!ZcAccessoryWearReq.TryRead(packet, out ZcAccessoryWearReq req))
        {
            Reject(player, Limits.MalformedWeight);
            return;
        }

        AccessoryWearResult r = WearAccessory(player, req.Kind, req.Tier);
        SendPacket(player, new ZcAccessoryWearRes { Result = (byte)r, Kind = req.Kind, Tier = req.Tier });
    }

    /// <summary>
    /// 갖고 있는 장신구를 낀다(끼고 있던 것은 벗겨진다). 갖고 있지 않으면 NotOwned, 전투 중이면 InCombat. 바뀌면 능력치와 전투력을 다시 계산하고 현황을 알린 뒤 바로 저장한다.
    /// </summary>
    private AccessoryWearResult WearAccessory(ZonePlayer player, uint kind, uint tier)
    {
        if (!Accessories.Enabled || kind >= AccessoryData.Kinds || tier < 1 || tier > AccessoryData.MaxTier || !Accessories.CanWear(kind, tier))
            return AccessoryWearResult.Unknown;
        if (!player.IsAlive)
            return AccessoryWearResult.Dead;
        if (!OwnsAccessory(player, kind, tier))
            return AccessoryWearResult.NotOwned;
        if (player.AccKind == kind && player.AccTier == tier)
            return AccessoryWearResult.AlreadyWorn;
        if (InCombat(player))
            return AccessoryWearResult.InCombat;

        player.AccKind = (byte)kind;
        player.AccTier = (byte)tier;
        player.SaveDirty = true;
        ApplyHeroStats(player);
        SendAccessory(player);
        SaveNow(player);
        return AccessoryWearResult.Ok;
    }
}
