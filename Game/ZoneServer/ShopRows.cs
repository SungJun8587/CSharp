// ShopRows.cs : Shop.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Hero.xlsx): Shop(Id:uint[1..], ItemId:uint[1..], Count:uint[1..]?, CurrencyId:uint[1..], Price:uint[1..], DailyLimit:uint?).
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class ShopRow
{
    public const string FileName = "Shop.json";

    public uint Id { get; set; }                // 상품 ID
    public uint ItemId { get; set; }            // 지급 아이템(Consumable 표)
    public uint Count { get; set; }             // 한 번 살 때 지급 수량(비우면 1)
    public uint CurrencyId { get; set; }        // 가격 재화
    public uint Price { get; set; }             // 가격
    public uint DailyLimit { get; set; }        // 하루 구매 한도(묶음 수, 비우면 제한 없음)
}

public sealed class ShopTable
{
    public List<ShopRow> Shop { get; set; } = new List<ShopRow>();
}
