// AttendanceRows.cs : Attendance.json / AttendanceReward.json 의 행 형식. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(Attendance.xlsx):
//   Attendance(Id:uint[1..], Name:string, Desc:string?, Days:uint[1..30], Title:string?)
//   AttendanceReward(EventId:uint[1..], Day:uint[1..30], CurrencyId:uint?, ItemId:uint?, Count:uint[1..])
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class AttendanceRow
{
    public const string FileName = "Attendance.json";

    public uint Id { get; set; }                // 이벤트 ID
    public string Name { get; set; } = string.Empty;
    public string Desc { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;    // 창 머리글(뷰어가 표에서 직접 읽는다. 비우면 Name)
    public uint Days { get; set; }              // 총 출석 일수(7/15/30)
}

public sealed class AttendanceTable
{
    public List<AttendanceRow> Attendance { get; set; } = new List<AttendanceRow>();
}

public sealed class AttendanceRewardRow
{
    public const string FileName = "AttendanceReward.json";

    public uint EventId { get; set; }
    public uint Day { get; set; }               // 몇 번째 출석에 받는가
    public uint CurrencyId { get; set; }        // 재화 보상(ItemId 와 둘 중 하나만 채운다)
    public uint ItemId { get; set; }            // 소모품 보상
    public uint Count { get; set; }
}

public sealed class AttendanceRewardTable
{
    public List<AttendanceRewardRow> AttendanceReward { get; set; } = new List<AttendanceRewardRow>();
}
