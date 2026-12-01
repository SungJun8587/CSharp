// GrowthRows.cs : Growth.json / GrowthReward.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Growth.xlsx):
//   Growth(Id:uint[1..], Name:string, Title:string?, Desc:string?, Days:uint[0..365])      Days 0 = 기간 없음(상시)
//   GrowthReward(EventId:uint[1..], No:uint[1..31], Cond:byte[1 접속일, 2 레벨], Target:uint[1..], CurrencyId:uint?, ItemId:uint?, Count:uint[1..])
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class GrowthRow
{
    public const string FileName = "Growth.json";

    public uint Id { get; set; }                // 이벤트 ID
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;    // 창 머리글(뷰어가 표에서 직접 읽는다. 비우면 Name)
    public string Desc { get; set; } = string.Empty;
    public uint Days { get; set; }              // 기간(일). 0 이면 기간 없음
}

public sealed class GrowthTable
{
    public List<GrowthRow> Growth { get; set; } = new List<GrowthRow>();
}

public sealed class GrowthRewardRow
{
    public const string FileName = "GrowthReward.json";

    public uint EventId { get; set; }
    public uint No { get; set; }                // 1..31. 받은 기록 비트의 자리
    public byte Cond { get; set; }              // 1 누적 접속일, 2 레벨
    public uint Target { get; set; }
    public uint CurrencyId { get; set; }        // 재화 보상(ItemId 와 둘 중 하나만 채운다)
    public uint ItemId { get; set; }            // 소모품 보상
    public uint Count { get; set; }
}

public sealed class GrowthRewardTable
{
    public List<GrowthRewardRow> GrowthReward { get; set; } = new List<GrowthRewardRow>();
}
