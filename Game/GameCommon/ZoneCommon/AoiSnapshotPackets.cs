using System;
using System.Buffers.Binary;

namespace Game.Generated;

// Zone -> Client. Ordered before the owned entry spawn replay.
public struct ZcAoiResetNotify : IPacket
{
    public const ushort Type = 2199;
    public const int Size = 12;
    public static int PacketSize => Size;
    public ulong SelfId;

    public int Write(Span<byte> packet)
    {
        PacketIO.WriteHeader(packet, Size, Type);
        BinaryPrimitives.WriteUInt64LittleEndian(packet.Slice(4), SelfId);
        return Size;
    }
}
