// ZoneRuleFile.cs : GameData/ZoneRule.json(World.xlsx의 ZoneRule 시트) 읽기. 존 서버와 Gateway가 같은 형식으로 읽는다.
using System.Collections.Generic;
using System.IO;
using Core.Util;

namespace Game.ZoneCommon;

/// <summary>ZoneRule.json의 한 행.</summary>
public sealed class ZoneRuleRow
{
    public uint ZoneId { get; set; }
    public bool AllowPvp { get; set; }
    public bool AllowDuel { get; set; }
    public uint Terrain { get; set; }
    public uint AllMonsterCount { get; set; }
    public uint AllBossCount { get; set; }

    /// <summary>입장할 수 있는 최소 영웅 레벨. 0이면 제한이 없다.</summary>
    public uint MinLevel { get; set; }
}

/// <summary>ZoneRule.json 전체. 다른 게임 데이터와 같은 엄격한 읽기(JsonTableLoader)를 쓴다.</summary>
public sealed class ZoneRuleFile
{
    public const string FileName = "ZoneRule.json";

    public List<ZoneRuleRow> ZoneRule { get; set; } = new List<ZoneRuleRow>();

    /// <summary>
    /// 폴더의 ZoneRule.json을 읽는다. 파일이 없으면 성공이고 file은 null(규칙 없음). 형식이 틀리면 false. 같은 존의 행이 둘 이상인지는 쓰는 쪽이 자기 존에 대해 확인한다.
    /// </summary>
    public static bool TryLoad(string dir, out ZoneRuleFile? file)
    {
        file = null;
        string path = Path.Combine(dir, FileName);
        if (!File.Exists(path))
            return true;
        if (!JsonTableLoader.TryLoadFile(path, out ZoneRuleFile? loaded, out string error))
        {
            LogManager.Error("[ZoneRuleFile] {0}", error);
            return false;
        }
        file = loaded;
        return true;
    }

    /// <summary>존의 입장 최소 레벨(행이 없으면 0 = 제한 없음). zoneId는 와이어 값(0 = 시험장).</summary>
    public uint MinLevelOf(uint zoneId)
    {
        foreach (ZoneRuleRow r in ZoneRule)
            if (r.ZoneId == zoneId)
                return r.MinLevel;
        return 0;
    }
}
