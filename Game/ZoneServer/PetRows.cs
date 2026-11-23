// PetRows.cs : PetTier.json / PetLevel.json / PetFood.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Pet.xlsx):
//   PetTier(Tier:uint[1..5], Name:string, UnlockLevel:uint[1..], PriceCurrencyId:uint?, Price:uint?, Attack:uint[0..], AttackIntervalMs:uint[1..], HpBonusPermille:uint[0..500]?, DefenseBonusPermille:uint[0..500]?)
//   PetLevel(Level:uint[1..], ExpToNext:uint[0..], StatPercent:uint[100..100000], BonusPermille:uint[0..1000])
//   PetFood(ItemId:uint[1..], Exp:uint[1..])
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class PetTierRow
{
    public const string FileName = "PetTier.json";

    public uint Tier { get; set; }
    public string Name { get; set; } = string.Empty;
    public uint UnlockLevel { get; set; }
    public uint PriceCurrencyId { get; set; }
    public uint Price { get; set; }
    public uint Attack { get; set; }
    public uint AttackIntervalMs { get; set; }
    public uint HpBonusPermille { get; set; }
    public uint DefenseBonusPermille { get; set; }
}

public sealed class PetTierTable
{
    public List<PetTierRow> PetTier { get; set; } = new List<PetTierRow>();
}

public sealed class PetLevelRow
{
    public const string FileName = "PetLevel.json";

    public uint Level { get; set; }
    public uint ExpToNext { get; set; }
    public uint StatPercent { get; set; }
    public uint BonusPermille { get; set; }
}

public sealed class PetLevelTable
{
    public List<PetLevelRow> PetLevel { get; set; } = new List<PetLevelRow>();
}

public sealed class PetFoodRow
{
    public const string FileName = "PetFood.json";

    public uint ItemId { get; set; }
    public uint Exp { get; set; }
}

public sealed class PetFoodTable
{
    public List<PetFoodRow> PetFood { get; set; } = new List<PetFoodRow>();
}
