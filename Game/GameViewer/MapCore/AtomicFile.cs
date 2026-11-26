// AtomicFile.cs : 파일을 임시 파일에 쓴 뒤 교체한다. 쓰다 끊겨도 기존 파일이 깨지지 않는다(맵/아틀라스/표 파일이 같이 쓴다).
using System.Text;
using Core.Util;

namespace Game.MapCore;

public static class AtomicFile
{
    /// <summary>text 를 줄바꿈 LF 로 정규화해 path 에 쓴다(BOM 여부는 encoding 이 정한다). IO 오류는 호출한 쪽이 잡는다.</summary>
    public static void WriteAllText(string path, string text, Encoding encoding)
    {
        byte[] preamble = encoding.GetPreamble();
        byte[] body = encoding.GetBytes(text.Replace("\r\n", "\n"));
        byte[] all = new byte[preamble.Length + body.Length];
        preamble.CopyTo(all, 0);
        body.CopyTo(all, preamble.Length);
        FileUtil.WriteAtomically(path, all);        // 디스크까지 내리고, 잠긴 파일은 몇 번 다시 시도하고, 실패하면 임시 파일을 지운다
    }
}
