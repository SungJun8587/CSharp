// RecordKeep.cs : 데이터 표가 없는 서버가 저장된 기록을 지우지 않고 그대로 들고 있다가 저장 때 돌려주는 공통 도우미.
// 설정 실수로 표(Quest/Attendance/Package)가 잠깐 빠져도 캐릭터의 진행/구매 기록이 다음 저장에서 지워지지 않게 한다.
using System;
using System.Collections.Generic;

namespace Game.ZoneServer;

internal static class RecordKeep
{
    /// <summary>입장 때 받은 기록을 복사해 둔다(비어 있으면 null).</summary>
    public static List<T>? Keep<T>(List<T> source) => source.Count != 0 ? new List<T>(source) : null;

    /// <summary>들고 있던 기록을 저장 상태에 최대 max 개까지 돌려준다(clone 이 있으면 복사해서).</summary>
    public static void Return<T>(List<T>? kept, List<T> dest, int max, Func<T, T>? clone = null)
    {
        if (kept == null)
            return;
        foreach (T r in kept)
        {
            if (dest.Count >= max)
                break;
            dest.Add(clone != null ? clone(r) : r);
        }
    }
}
