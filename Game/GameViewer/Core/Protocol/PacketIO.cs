//***************************************************************************
// PacketIO.cs : 리틀 엔디언 패킹 패킷 읽기/쓰기 도우미 (#pragma pack(1) 구조체와 1:1)
//***************************************************************************
using System;
using System.Text;

namespace GameViewer.Core.Protocol
{
    /// <summary>수신 버퍼에서 잘라낸 완전한 패킷 하나(헤더 포함 원문).</summary>
    public struct Frame
    {
        public ushort Type;
        public byte[] Data;
        public Frame(ushort type, byte[] data) { Type = type; Data = data; }
    }

    /// <summary>패킷 원문 읽기. 범위를 넘으면 PacketFormatException.</summary>
    public sealed class PacketReader
    {
        private readonly byte[] _b;
        private int _p;

        public PacketReader(byte[] data, int start)
        {
            _b = data; _p = start;
        }

        private void Need(int n)
        {
            if (_p + n > _b.Length)
                throw new PacketFormatException("packet too short");
        }

        /// <summary>고정 길이 UTF-8 문자열 필드(첫 NUL까지)를 읽고 필드 전체를 건너뛴다.</summary>
        public string Str(int fieldBytes)
        {
            Need(fieldBytes);
            int n = 0;
            while (n < fieldBytes && _b[_p + n] != 0)
                ++n;
            string s = Encoding.UTF8.GetString(_b, _p, n);
            _p += fieldBytes;
            return s;
        }

        public byte U8() { Need(1); return _b[_p++]; }
        public ushort U16() { Need(2); ushort v = (ushort)(_b[_p] | (_b[_p + 1] << 8)); _p += 2; return v; }
        public uint U32()
        {
            Need(4);
            uint v = (uint)(_b[_p] | (_b[_p + 1] << 8) | (_b[_p + 2] << 16) | (_b[_p + 3] << 24));
            _p += 4; return v;
        }
        public int I32() { return unchecked((int)U32()); }
        public ulong U64()
        {
            ulong lo = U32();
            ulong hi = U32();
            return lo | (hi << 32);
        }
        public float F32()
        {
            Need(4);
            float v = BitConverter.ToSingle(_b, _p);
            _p += 4; return v;
        }
    }

    /// <summary>패킷 원문 쓰기. 생성 시 헤더(size/type)를 채우고 Finish()에서 크기를 확정한다.</summary>
    public sealed class PacketWriter
    {
        private readonly byte[] _b;
        private int _p;

        public PacketWriter(ushort type, int totalSize)
        {
            _b = new byte[totalSize];
            U16((ushort)totalSize);
            U16(type);
        }

        /// <summary>고정 길이 UTF-8 문자열 필드를 쓴다. 마지막 바이트는 NUL로 남기고, 넘치면 문자 경계에서 자른다.</summary>
        public void Str(string v, int fieldBytes)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(v ?? string.Empty);
            int len = Math.Min(bytes.Length, fieldBytes - 1);
            while (len > 0 && len < bytes.Length && (bytes[len] & 0xC0) == 0x80)
                --len;
            Array.Copy(bytes, 0, _b, _p, len);
            _p += fieldBytes;
        }

        /// <summary>지금 쓰는 위치(나중에 값을 채울 칸을 기억해 둘 때).</summary>
        public int Position { get { return _p; } }

        /// <summary>이미 쓴 위치의 값을 바꾼다(길이처럼 뒤에 알게 되는 값).</summary>
        public void PutU8(int at, byte v) { _b[at] = v; }
        public void PutU16(int at, ushort v) { _b[at] = (byte)v; _b[at + 1] = (byte)(v >> 8); }

        /// <summary>고정 길이 UTF-8 필드를 필드 크기까지 꽉 채워 쓴다(NUL 을 남기지 않는다. 길이를 따로 보내는 필드용). 넘치면 문자 경계에서 자르고, 쓴 바이트 수를 돌려준다.</summary>
        public int Utf8Full(string v, int fieldBytes)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(v ?? string.Empty);
            int len = Math.Min(bytes.Length, fieldBytes);
            while (len > 0 && len < bytes.Length && (bytes[len] & 0xC0) == 0x80)
                --len;
            Array.Copy(bytes, 0, _b, _p, len);
            _p += fieldBytes;
            return len;
        }

        public void U8(byte v) { _b[_p++] = v; }
        public void U16(ushort v) { _b[_p++] = (byte)v; _b[_p++] = (byte)(v >> 8); }
        public void U32(uint v)
        {
            _b[_p++] = (byte)v; _b[_p++] = (byte)(v >> 8); _b[_p++] = (byte)(v >> 16); _b[_p++] = (byte)(v >> 24);
        }
        public void U64(ulong v) { U32((uint)v); U32((uint)(v >> 32)); }
        public void F32(float v)
        {
            byte[] t = BitConverter.GetBytes(v);
            for (int i = 0; i < 4; ++i) _b[_p++] = t[i];
        }

        public byte[] Finish()
        {
            if (_p != _b.Length)
                throw new InvalidOperationException("packet size mismatch: wrote " + _p + " of " + _b.Length);
            return _b;
        }
    }

    public sealed class PacketFormatException : Exception
    {
        public PacketFormatException(string msg) : base(msg) { }
    }

    /// <summary>
    /// TCP 바이트 스트림을 패킷 단위로 자른다. 서버의 ProcessPacketFrames 와 같은 규칙:
    /// size &lt; 4 또는 size &gt; max 면 프로토콜 위반(예외), 덜 온 패킷은 다음 Push 를 기다린다.
    /// </summary>
    public sealed class PacketFramer
    {
        private byte[] _buf = new byte[8192];
        private int _len;
        private readonly int _maxPacket;

        public PacketFramer(int maxPacket) { _maxPacket = maxPacket; }

        public void Push(byte[] data, int offset, int count, System.Collections.Generic.List<Frame> output)
        {
            if (_len + count > _buf.Length)
            {
                int cap = _buf.Length;
                while (cap < _len + count) cap *= 2;
                Array.Resize(ref _buf, cap);
            }
            Buffer.BlockCopy(data, offset, _buf, _len, count);
            _len += count;

            int pos = 0;
            while (_len - pos >= ProtocolConst.HeaderSize)
            {
                int size = _buf[pos] | (_buf[pos + 1] << 8);
                if (size < ProtocolConst.HeaderSize || size > _maxPacket)
                    throw new PacketFormatException("invalid packet size " + size);
                if (_len - pos < size)
                    break;
                byte[] pkt = new byte[size];
                Buffer.BlockCopy(_buf, pos, pkt, 0, size);
                output.Add(new Frame((ushort)(_buf[pos + 2] | (_buf[pos + 3] << 8)), pkt));
                pos += size;
            }
            if (pos > 0)
            {
                Buffer.BlockCopy(_buf, pos, _buf, 0, _len - pos);
                _len -= pos;
            }
        }
    }
}
