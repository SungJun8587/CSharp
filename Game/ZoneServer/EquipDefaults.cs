// EquipDefaults.cs : 장비표의 내장 기본값. GameData/Equip.json 이 없으면 서버는 이 표로 장비 기능을 켠다(파일이 있으면 파일이 우선).
// 뷰어(EquipBonusTable.CreateDefault)와 같은 값이며, 시험이 Equip.json 과 두 기본표가 서로 같은지 확인한다.
using System;

namespace Game.ZoneServer;

public static class EquipDefaults
{
    private static readonly string[] SlotNames = { "무기", "갑옷", "투구", "신발", "장갑" };
    private static readonly string[] TierNames = { "일반", "고급", "희귀", "영웅", "전설", "신화" };

    // 부위(무기, 갑옷, 투구, 신발, 장갑)마다 단계 1~6 의 공격/방어/체력/MP(천분율)
    private static readonly uint[] Values =
    {
        // 무기
        30, 0, 0, 0,
        60, 0, 0, 0,
        100, 0, 0, 0,
        150, 0, 0, 0,
        210, 0, 0, 0,
        260, 0, 0, 0,
        // 갑옷
        0, 18, 36, 0,
        0, 36, 72, 0,
        0, 60, 120, 0,
        0, 90, 180, 0,
        0, 126, 252, 0,
        0, 156, 312, 0,
        // 투구
        0, 24, 12, 0,
        0, 48, 24, 0,
        0, 80, 40, 0,
        0, 120, 60, 0,
        0, 168, 84, 0,
        0, 208, 104, 0,
        // 신발
        0, 15, 0, 24,
        0, 30, 0, 48,
        0, 50, 0, 80,
        0, 75, 0, 120,
        0, 105, 0, 168,
        0, 130, 0, 208,
        // 장갑
        15, 0, 9, 0,
        30, 0, 18, 0,
        50, 0, 30, 0,
        75, 0, 45, 0,
        105, 0, 63, 0,
        130, 0, 78, 0,
    };

    /// <summary>내장 기본 행들(부위 x 단계 30개).</summary>
    public static EquipRow[] Rows()
    {
        EquipRow[] rows = new EquipRow[EquipData.Slots * EquipData.MaxTier];
        for (int s = 0; s < EquipData.Slots; ++s)
            for (int k = 0; k < EquipData.MaxTier; ++k)
            {
                int i = (s * EquipData.MaxTier + k) * 4;
                rows[s * EquipData.MaxTier + k] = new EquipRow { Slot = (uint)s, Tier = (uint)(k + 1), Name = TierNames[k] + " " + SlotNames[s], AttackPermille = Values[i], DefensePermille = Values[i + 1], HpPermille = Values[i + 2], MpPermille = Values[i + 3] };
            }
        return rows;
    }
}
