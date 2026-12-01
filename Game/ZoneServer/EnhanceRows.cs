// EnhanceRows.cs : Enhance.json / EquipUpgrade.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Equip.xlsx):
//   Enhance(Level:uint[1..30], RatePermille:uint[1..1000], StoneItemId:uint, Stones:uint[1..], Gold:uint[0..]?, FailDown:bool?, Floor:uint?, ProtectItemId:uint?,
//           PityStepPermille:uint?, PityGuarantee:uint[0..200]?, BonusPermille:uint[0..3000])         Level 은 1부터 빠짐없이
//   EquipUpgrade(Category:uint[1 장비, 2 장신구], Tier:uint[2..6], PieceItemId:uint, Pieces:uint[1..], Gold:uint[0..]?)
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class EnhanceRow
{
    public const string FileName = "Enhance.json";

    public uint Level { get; set; }                 // 목표 레벨(이 레벨로 올리는 시도의 조건)
    public uint RatePermille { get; set; }
    public uint StoneItemId { get; set; }
    public uint Stones { get; set; }
    public uint Gold { get; set; }
    public bool FailDown { get; set; }              // 실패하면 레벨이 하나 내려간다
    public uint Floor { get; set; }                 // 하향 하한 레벨
    public uint ProtectItemId { get; set; }         // 보호권(0이면 없음)
    public uint PityStepPermille { get; set; }      // 연속 실패 1회당 성공률 보정
    public uint PityGuarantee { get; set; }         // 이 횟수만큼 연속 실패하면 다음은 100%(0이면 없음)
    public uint BonusPermille { get; set; }         // 이 레벨의 능력치 보너스(누적, 천분율)
}

public sealed class EnhanceTable
{
    public List<EnhanceRow> Enhance { get; set; } = new List<EnhanceRow>();
}

public sealed class EquipUpgradeJsonRow
{
    public const string FileName = "EquipUpgrade.json";

    public uint Category { get; set; }              // 1 = 장비 부위, 2 = 장신구 종류
    public uint Tier { get; set; }                  // 목표 단계
    public uint PieceItemId { get; set; }
    public uint Pieces { get; set; }
    public uint Gold { get; set; }
}

public sealed class EquipUpgradeTable
{
    public List<EquipUpgradeJsonRow> EquipUpgrade { get; set; } = new List<EquipUpgradeJsonRow>();
}
