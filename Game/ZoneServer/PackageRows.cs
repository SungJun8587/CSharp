// PackageRows.cs : Package.json / PackageReward.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Package.xlsx):
//   Package(Id:uint[1..], Name:string, Desc:string?, CurrencyId:uint[1..], Price:uint[1..], MinLevel:uint?)
//   PackageReward(PackageId:uint[1..], No:uint[1..32], Level:uint?, CurrencyId:uint?, ItemId:uint?, Count:uint[1..])
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class PackageRow
{
    public const string FileName = "Package.json";

    public uint Id { get; set; }                // 패키지 ID
    public string Name { get; set; } = string.Empty;
    public string Desc { get; set; } = string.Empty;
    public uint CurrencyId { get; set; }        // 가격 재화(유료가 아닌 재화)
    public uint Price { get; set; }
    public uint MinLevel { get; set; }          // 살 수 있는 최소 영웅 레벨(비우면 제한 없음)
}

public sealed class PackageTable
{
    public List<PackageRow> Package { get; set; } = new List<PackageRow>();
}

public sealed class PackageRewardRow
{
    public const string FileName = "PackageReward.json";

    public uint PackageId { get; set; }
    public uint No { get; set; }                // 패키지 안의 보상 번호(1~32). 받은 보상 기록이 이 번호를 쓰므로 한 번 정하면 바꾸지 않는다
    public uint Level { get; set; }             // 비우면 구매 즉시 지급, 아니면 받을 수 있는 영웅 레벨
    public uint CurrencyId { get; set; }        // 재화 보상(ItemId 와 둘 중 하나만 채운다)
    public uint ItemId { get; set; }            // 아이템 보상(소모품)
    public uint Count { get; set; }
}

public sealed class PackageRewardTable
{
    public List<PackageRewardRow> PackageReward { get; set; } = new List<PackageRewardRow>();
}
