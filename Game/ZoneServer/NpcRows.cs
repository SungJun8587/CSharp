// NpcRows.cs : Npc.json 의 행 형식과 서버가 쓰는 NPC 데이터. 엑셀 변환기가 만드는 파일(Generated)이 아니라 손으로 쓴 파일이다.
// 시트 헤더(World.xlsx): Npc(Id:uint[1..], Name:string, ZoneId:uint, X:float, Y:float, Kind:string(PetGift|Talk|Shop|Promote 중 하나), PetTier:uint[1..5]?(PetGift 만), MinLevel:uint?, Intro:string?, Ready:string?, TooLow:string?, Done:string?, Thanks:string?, Title:string?, Look:uint[0..3]?)
// 서버는 위치/종류/판다 단계/요구 레벨만 쓰고, 대사 글(Intro~Thanks)은 클라이언트가 같은 표에서 읽어 보여 준다.
using System;
using System.Collections.Generic;

namespace Game.ZoneServer;

public sealed class NpcRow
{
    public const string FileName = "Npc.json";

    public uint Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public uint ZoneId { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public string Kind { get; set; } = string.Empty;        // PetGift: 판다 선물, Talk: 이야기만, Shop: 이야기 뒤 상점 창(둘 다 서버가 판정할 일이 없다), Promote: 진급 심사(BattleZone.Rank.cs 가 판정)
    public uint PetTier { get; set; }                       // PetGift 가 주는 판다 단계
    public uint MinLevel { get; set; }                      // 받을 수 있는 영웅 레벨(판다 단계의 해금 레벨과 큰 쪽을 쓴다)

    // 아래는 클라이언트가 보여 주는 대사다. 표는 한 파일을 함께 쓰므로 열을 맞춰 두지만 서버는 쓰지 않는다.
    public string Intro { get; set; } = string.Empty;       // 선물을 받기 전 이야기('|' 로 쪽을 나눈다)
    public string Ready { get; set; } = string.Empty;       // 마지막 쪽(받을지 묻는 말)
    public string TooLow { get; set; } = string.Empty;      // 레벨이 모자랄 때({level} 은 필요한 레벨)
    public string Done { get; set; } = string.Empty;        // 이미 받은 뒤
    public string Thanks { get; set; } = string.Empty;      // 받은 직후 인사
    public string Title { get; set; } = string.Empty;       // 이름 아래 칭호(비우면 종류에 따른 기본 칭호)
    public uint? Look { get; set; }                         // 모습 번호(0 노인, 1 상인, 2 교관, 3 약초꾼). 비우면 종류에 따라 정한다
}

public sealed class NpcTable
{
    public List<NpcRow> Npc { get; set; } = new List<NpcRow>();
}

/// <summary>NPC 종류(Npc.json 의 Kind). 서버가 판정하는 것은 PetGift 와 Promote 뿐이고 Talk/Shop 은 클라이언트가 처리한다.</summary>
public enum NpcKind : byte
{
    Talk = 0,
    PetGift = 1,
    Shop = 2,
    Promote = 3,
}

/// <summary>NPC 데이터. 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.</summary>
public sealed class NpcData
{
    public sealed class Npc
    {
        public uint Id;
        public uint ZoneId;
        public float X, Y;
        public uint PetTier;        // 0 이면 선물 NPC 가 아니다
        public NpcKind Kind;        // 종류. 선물/진급 요청은 그 종류의 NPC 에게만 받는다
        public uint MinLevel;
    }

    /// <summary>이 NPC 와 말을 나눌 수 있는 거리. 클라이언트는 이보다 가까이 걸어가서 요청한다.</summary>
    public const float InteractRange = 6.0f;

    private readonly Dictionary<uint, Npc> _byId = new Dictionary<uint, Npc>();
    private readonly HashSet<uint> _giftTiers = new HashSet<uint>();

    public bool Add(Npc n)
    {
        if (n.Id == 0 || _byId.ContainsKey(n.Id) || (n.Kind == NpcKind.PetGift) != (n.PetTier != 0))
            return false;               // 선물 NPC 만 판다 단계를 가진다(그 반대도)
        _byId.Add(n.Id, n);
        if (n.Kind == NpcKind.PetGift)
            _giftTiers.Add(n.PetTier);
        return true;
    }

    /// <summary>Kind 글자를 읽는다(대소문자 무시). 빈 글은 Talk. 모르는 글이면 false(오타가 조용히 이야기 NPC 가 되지 않게 한다).</summary>
    public static bool TryParseKind(string? text, out NpcKind kind)
    {
        kind = NpcKind.Talk;
        return string.IsNullOrEmpty(text) || Enum.TryParse(text, true, out kind) && Enum.IsDefined(kind);
    }

    public Npc? Find(uint id) => _byId.TryGetValue(id, out Npc? n) ? n : null;

    /// <summary>NPC 가 주는 판다 단계인가. 그 단계는 레벨이 되어도 자동 지급하지 않는다(NPC 를 만나야 받는다).</summary>
    public bool IsGiftTier(uint tier) => _giftTiers.Contains(tier);

    public int Count => _byId.Count;

    /// <summary>이 종류의 NPC 가 하나라도 있는가(시작 때 설정 점검용).</summary>
    public bool HasKind(NpcKind kind)
    {
        foreach (Npc n in _byId.Values)
            if (n.Kind == kind)
                return true;
        return false;
    }
}
