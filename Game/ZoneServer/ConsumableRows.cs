// ConsumableRows.cs : Consumable.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Hero.xlsx): Consumable(Id:uint[1..], Name:string, HpHeal:int[0..]?, MpHeal:int[0..]?, StatusId:uint?, CooldownMs:uint?, CooldownGroup:uint?, HotStatusId:uint?, HeroExp:uint?, PetExp:uint?, Teleport:bool?, Material:bool?, NoSlot:bool?).
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class ConsumableRow
{
    public const string FileName = "Consumable.json";

    public uint Id { get; set; }                // 아이템 종류 ID
    public string Name { get; set; } = string.Empty;
    public int HpHeal { get; set; }             // 즉시 체력 회복량
    public int MpHeal { get; set; }             // 즉시 MP 회복량
    public uint StatusId { get; set; }          // 사용자에게 거는 상태 효과 (Status 표 ID, 0이면 없음)
    public uint HotStatusId { get; set; }       // 즉시 회복에 더해 거는 지속 체력 회복 (Status 표의 Hot, 0이면 없음)
    public uint HeroExp { get; set; }           // 사용하면 영웅이 얻는 경험치(0이면 없음)
    public uint PetExp { get; set; }            // 사용하면 장착한 판다가 얻는 경험치(0이면 없음)
    public uint CooldownMs { get; set; }        // 사용 뒤 재사용 대기
    public uint CooldownGroup { get; set; }     // 같은 번호끼리 재사용 대기를 공유 (0이면 이 아이템만)
    public bool Teleport { get; set; }          // 순간이동 캡슐(1). 효과 열은 모두 비운다
    public bool NoSlot { get; set; }            // 칸 없음(1): 가방 칸을 차지하지 않고 따로 쌓인다(일반 물약)
    public bool Material { get; set; }          // 재료(1): 강화석/조각/보호권. 효과 열은 모두 비운다(쓸 수 없고 강화/승급에서 소모된다)
}

public sealed class ConsumableTable
{
    public List<ConsumableRow> Consumable { get; set; } = new List<ConsumableRow>();
}
