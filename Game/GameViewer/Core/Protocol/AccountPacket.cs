//***************************************************************************
// AccountPacket.cs : 계정 로그인/캐릭터 패킷(Gateway <-> Client, 20~27). 서버의 AccountPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 GatewayPacketType 열거형에는 없고 번호만 쓴다.
//   AuthRes      [헤더 4][result u8][pad 3][accountId u64][expiresInSec u32][token 200]            = 220
//   CharListRes  [헤더 4][result u8][count u8][pad 2][entry 48 x 8]                                = 392
//   CharCreateRes[헤더 4][result u8][pad 3][entry 48]                                              = 56
//   entry        [charId u64][heroId u32][level u32][name 32]
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    public static class AccountPacketType
    {
        public const ushort RegisterReq = 20, LoginReq = 21, TokenLoginReq = 22, AuthRes = 23;
        public const ushort CharListReq = 24, CharListRes = 25, CharCreateReq = 26, CharCreateRes = 27;
        public static bool IsAccount(ushort type) { return type >= RegisterReq && type <= CharCreateRes; }
    }

    public enum AccountResult : byte
    {
        Ok = 0, InvalidName = 1, InvalidPassword = 2, NameTaken = 3, BadCredentials = 4, TooManyAttempts = 5, InvalidToken = 6,
        TokenExpired = 7, NotAuthenticated = 8, CharLimit = 9, InvalidHero = 10, CharNameTaken = 11, InvalidCharName = 12,
        Busy = 13, ServerError = 14, Disabled = 15, AlreadyAuthenticated = 16,
    }

    public static class AccountLimits
    {
        public const int NameBytes = 32, PasswordBytes = 80, TokenBytes = 200, MaxListed = 8;
        public const int AccountNameMin = 4, AccountNameMax = 16, PasswordMin = 8, PasswordMax = 64, CharNameMin = 2, CharNameMax = 12;
    }

    /// <summary>화면에 보여 줄 문구와 입력 검사. 서버가 최종 판단하지만, 보내기 전에 뻔한 오류를 막아 왕복을 줄인다.</summary>
    public static class AccountText
    {
        public static string Describe(AccountResult r)
        {
            switch (r)
            {
                case AccountResult.Ok: return "성공";
                case AccountResult.InvalidName: return "계정 이름은 영문/숫자/밑줄 4~16자입니다";
                case AccountResult.InvalidPassword: return "비밀번호는 8~64자입니다";
                case AccountResult.NameTaken: return "이미 있는 계정 이름입니다";
                case AccountResult.BadCredentials: return "계정 이름 또는 비밀번호가 맞지 않습니다";
                case AccountResult.TooManyAttempts: return "시도가 너무 많습니다. 잠시 뒤에 다시 하세요";
                case AccountResult.InvalidToken: return "로그인 정보가 올바르지 않습니다. 다시 로그인하세요";
                case AccountResult.TokenExpired: return "로그인이 만료되었습니다. 다시 로그인하세요";
                case AccountResult.NotAuthenticated: return "먼저 로그인해야 합니다";
                case AccountResult.CharLimit: return "더 만들 수 없습니다 (캐릭터 수 한도)";
                case AccountResult.InvalidHero: return "고를 수 없는 영웅입니다";
                case AccountResult.CharNameTaken: return "이미 있는 캐릭터 이름입니다";
                case AccountResult.InvalidCharName: return "캐릭터 이름은 한글/영문/숫자 2~12자입니다";
                case AccountResult.Busy: return "이전 요청을 처리 중입니다. 잠시 뒤에 다시 하세요";
                case AccountResult.ServerError: return "서버 오류입니다. 잠시 뒤에 다시 하세요";
                case AccountResult.Disabled: return "이 서버는 계정 로그인을 쓰지 않습니다";
                case AccountResult.AlreadyAuthenticated: return "이미 로그인되어 있습니다";
                default: return "알 수 없는 오류 (" + (int)r + ")";
            }
        }

        /// <summary>로그인/가입 입력 검사. 문제가 없으면 null, 있으면 화면에 보일 문구.</summary>
        public static string CheckCredentials(string name, string password, bool register)
        {
            name = name ?? ""; password = password ?? "";
            if (name.Length == 0) return "계정 이름을 입력하세요";
            if (password.Length == 0) return "비밀번호를 입력하세요";
            if (!register) return null;                         // 로그인은 서버가 판단한다(규칙이 바뀌어도 옛 계정이 막히지 않게)
            if (name.Length < AccountLimits.AccountNameMin || name.Length > AccountLimits.AccountNameMax || !IsNameChars(name))
                return Describe(AccountResult.InvalidName);
            if (password.Length < AccountLimits.PasswordMin || password.Length > AccountLimits.PasswordMax)
                return Describe(AccountResult.InvalidPassword);
            return null;
        }

        /// <summary>캐릭터 만들기 입력 검사(이름 길이/글자). 문제가 없으면 null.</summary>
        public static string CheckCharName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length < AccountLimits.CharNameMin || name.Length > AccountLimits.CharNameMax) return Describe(AccountResult.InvalidCharName);
            foreach (char c in name) if (!char.IsLetterOrDigit(c)) return Describe(AccountResult.InvalidCharName);
            return null;
        }

        private static bool IsNameChars(string s)
        {
            foreach (char c in s)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')) return false;
            return true;
        }
    }

    public struct CharEntry
    {
        public const int Size = 8 + 4 + 4 + AccountLimits.NameBytes;
        public ulong CharId; public uint HeroId, Level; public string Name;

        internal static CharEntry Read(PacketReader r)
        {
            CharEntry e = new CharEntry();
            e.CharId = r.U64(); e.HeroId = r.U32(); e.Level = r.U32(); e.Name = r.Str(AccountLimits.NameBytes);
            return e;
        }
        internal void Write(PacketWriter w) { w.U64(CharId); w.U32(HeroId); w.U32(Level); w.Str(Name, AccountLimits.NameBytes); }
    }

    /// <summary>계정 패킷 만들기(Client -> Gateway).</summary>
    public static class AccountBuild
    {
        public static byte[] Register(string name, string password) { return Credentials(AccountPacketType.RegisterReq, name, password); }
        public static byte[] Login(string name, string password) { return Credentials(AccountPacketType.LoginReq, name, password); }

        private static byte[] Credentials(ushort type, string name, string password)
        {
            PacketWriter w = new PacketWriter(type, 4 + AccountLimits.NameBytes + AccountLimits.PasswordBytes);
            w.Str(name, AccountLimits.NameBytes); w.Str(password, AccountLimits.PasswordBytes);
            return w.Finish();
        }

        public static byte[] TokenLogin(string token)
        {
            PacketWriter w = new PacketWriter(AccountPacketType.TokenLoginReq, 4 + AccountLimits.TokenBytes);
            w.Str(token, AccountLimits.TokenBytes);
            return w.Finish();
        }

        public static byte[] CharList() { return new PacketWriter(AccountPacketType.CharListReq, 4).Finish(); }

        public static byte[] CharCreate(uint heroId, string name)
        {
            PacketWriter w = new PacketWriter(AccountPacketType.CharCreateReq, 8 + AccountLimits.NameBytes);
            w.U32(heroId); w.Str(name, AccountLimits.NameBytes);
            return w.Finish();
        }
    }

    public sealed class GwAuthRes
    {
        public const int Size = 4 + 4 + 8 + 4 + AccountLimits.TokenBytes;
        public AccountResult Result; public ulong AccountId; public uint ExpiresInSec; public string Token = "";

        public static GwAuthRes Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            GwAuthRes p = new GwAuthRes();
            p.Result = (AccountResult)r.U8(); r.U8(); r.U8(); r.U8();
            p.AccountId = r.U64(); p.ExpiresInSec = r.U32(); p.Token = r.Str(AccountLimits.TokenBytes);
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(AccountPacketType.AuthRes, Size);
            w.U8((byte)Result); w.U8(0); w.U8(0); w.U8(0);
            w.U64(AccountId); w.U32(ExpiresInSec); w.Str(Token, AccountLimits.TokenBytes);
            return w.Finish();
        }
    }

    public sealed class GwCharListRes
    {
        public const int Size = 8 + AccountLimits.MaxListed * CharEntry.Size;
        public AccountResult Result; public List<CharEntry> Chars = new List<CharEntry>();

        public static GwCharListRes Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            GwCharListRes p = new GwCharListRes();
            p.Result = (AccountResult)r.U8(); int n = r.U8(); r.U8(); r.U8();
            if (n > AccountLimits.MaxListed) throw new PacketFormatException("char count " + n);
            for (int i = 0; i < n; ++i) p.Chars.Add(CharEntry.Read(r));
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(AccountPacketType.CharListRes, Size);
            int n = Math.Min(Chars.Count, AccountLimits.MaxListed);
            w.U8((byte)Result); w.U8((byte)n); w.U8(0); w.U8(0);
            for (int i = 0; i < AccountLimits.MaxListed; ++i)
            {
                if (i < n) Chars[i].Write(w);
                else new CharEntry { Name = "" }.Write(w);
            }
            return w.Finish();
        }
    }

    public sealed class GwCharCreateRes
    {
        public const int Size = 8 + CharEntry.Size;
        public AccountResult Result; public CharEntry Char;

        public static GwCharCreateRes Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            GwCharCreateRes p = new GwCharCreateRes();
            p.Result = (AccountResult)r.U8(); r.U8(); r.U8(); r.U8();
            p.Char = CharEntry.Read(r);
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(AccountPacketType.CharCreateRes, Size);
            w.U8((byte)Result); w.U8(0); w.U8(0); w.U8(0);
            Char.Write(w);
            return w.Finish();
        }
    }
}
