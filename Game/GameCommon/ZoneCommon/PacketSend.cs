// PacketSend.cs : 패킷 구조체를 직렬화해서 세션으로 보내는 공용 도우미 (Gateway와 ZoneServer가 같이 쓴다).
using System;
using System.Buffers;
using Core.Net;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PacketSend
{
    /// <summary>
    /// 작은 패킷은 스택, 큰 패킷은 공유 풀에 직렬화한다. Session.Send는 원문을 복사한다.
    /// 반환값은 Session.Send와 같다(큐에 넣었으면 true).
    /// </summary>
    public static bool SendPacket<T>(this Session session, in T packet) where T : struct, IPacket
    {
        int size = T.PacketSize;
        if (size < PacketIO.HeaderSize || size > ProtocolConst.MaxServerPacketBytes || !session.IsConnected)
            return false;

        byte[]? rented = null;
        Span<byte> buf = size <= 1024 ? stackalloc byte[size] : (rented = ArrayPool<byte>.Shared.Rent(size)).AsSpan(0, size);
        try
        {
            buf.Clear();
            if (packet.Write(buf) != size || !PacketIO.HasValidHeader(buf))
                return false;

            return session.Send(buf);
        }
        finally
        {
            if (rented != null)
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }
}
