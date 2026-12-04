//***************************************************************************
// SavedLogin.cs : 자동 로그인에 쓰는 저장 값(서버가 발급한 토큰과 마지막으로 들어간 캐릭터). 파일(login.json)로 저장/복원한다.
// 비밀번호는 저장하지 않는다. 토큰은 서버가 정한 시간이 지나면 못 쓰므로 만료 시각도 같이 적어 두고, 다른 서버에는 보내지 않도록 서버 키(host:port)를 함께 적는다.
// 순수 데이터라 WinForms/Unity 어디서든 쓴다. 파일이 없거나 깨져 있으면 저장된 로그인이 없는 것으로 본다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Core.Util;

namespace GameViewer.Core.Logic
{
    public sealed class SavedLogin
    {
        private const int MaxFileBytes = 16384;

        public string Server = "";      // 토큰을 받은 서버("host:port")
        public string Token = "";
        public ulong CharId;            // 마지막으로 들어간 캐릭터(0 이면 아직 고르지 않았다: 캐릭터 선택 화면으로 간다)
        public long ExpiresAtUnix;      // 토큰이 끝나는 UTC 시각(초). 0 이면 모른다(서버가 거절하면 그때 버린다)

        public static string ServerKey(string host, int port) { return (host ?? "").Trim().ToLowerInvariant() + ":" + port.ToString(CultureInfo.InvariantCulture); }

        public static long UnixNow() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }

        /// <summary>이 서버에 이 시각에 쓸 수 있는가(토큰이 있고, 같은 서버이고, 만료 전).</summary>
        public bool UsableFor(string serverKey, long nowUnix)
        {
            return !string.IsNullOrEmpty(Token) && Server == serverKey && (ExpiresAtUnix == 0 || nowUnix < ExpiresAtUnix);
        }

        public string ToJson()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\r\n");
            sb.Append("  \"Server\": \"" + Esc(Server) + "\",\r\n");
            sb.Append("  \"Token\": \"" + Esc(Token) + "\",\r\n");
            sb.Append("  \"CharId\": \"" + CharId.ToString(CultureInfo.InvariantCulture) + "\",\r\n");       // 문자열: JSON 숫자(double)로는 큰 캐릭터 번호가 깨진다
            sb.Append("  \"ExpiresAtUnix\": \"" + ExpiresAtUnix.ToString(CultureInfo.InvariantCulture) + "\"\r\n");
            sb.Append("}\r\n");
            return sb.ToString();
        }

        private static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\""); }

        /// <summary>JSON 문자열에서 읽는다. 깨졌으면 null.</summary>
        public static SavedLogin FromJson(string text)
        {
            try
            {
                Dictionary<string, object> o = MiniJson.AsObject(MiniJson.Parse(text));
                if (o == null) return null;
                SavedLogin v = new SavedLogin();
                v.Server = MiniJson.Str(o, "Server", "");
                v.Token = MiniJson.Str(o, "Token", "");
                ulong id; long exp;
                v.CharId = ulong.TryParse(MiniJson.Str(o, "CharId", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out id) ? id : 0UL;
                if (!long.TryParse(MiniJson.Str(o, "ExpiresAtUnix", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out exp)) return null;
                v.ExpiresAtUnix = exp;
                return v.Token.Length > 0 && Encoding.UTF8.GetByteCount(v.Token) < GameViewer.Core.Protocol.AccountLimits.TokenBytes && v.Server.Length > 0 ? v : null;
            }
            catch (Exception) { return null; }
        }

        public static SavedLogin Load(string path)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                {
                    if (stream.Length > MaxFileBytes) return null;
                    byte[] bytes = new byte[(int)stream.Length];
                    stream.ReadExactly(bytes);
                    if (stream.ReadByte() != -1) return null;
                    return FromJson(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>저장한다. 쓰기 위치가 막혀 있어도 게임은 계속되어야 하므로 실패는 false 로만 알린다.</summary>
        public bool Save(string path)
        {
            string temp = null;
            try
            {
                string json = ToJson();
                if (FromJson(json) == null || Encoding.UTF8.GetByteCount(json) > MaxFileBytes) return false;
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, path, true);
                return true;
            }
            catch (Exception) { return false; }
            finally { if (temp != null) Delete(temp); }
        }

        /// <summary>저장된 로그인을 지운다(없어도 괜찮다).</summary>
        public static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }
    }
}
