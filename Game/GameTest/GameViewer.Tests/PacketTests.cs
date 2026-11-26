using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameViewer.Core.Protocol;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    public static class PacketTests
    {
        public static void SizesMatchCpp()
        {
            string path = Program.Dir("cpp_packet_sizes.txt");
            if (!File.Exists(path)) { Console.WriteLine("  (skip: cpp_packet_sizes.txt not found)"); return; }
            Assembly asm = typeof(Frame).Assembly;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Trim().Split(' ');
                if (p.Length != 2) continue;
                string cpp = p[0];                                  // e.g. ZcSpawnNotifyPacket
                int expect = int.Parse(p[1]);
                string name = cpp.EndsWith("Packet") ? cpp.Substring(0, cpp.Length - 6) : cpp;
                int actual = -1;
                Type t = asm.GetType("GameViewer.Core.Protocol." + name);
                if (t != null)
                {
                    FieldInfo f = t.GetField("Size");
                    if (f != null) actual = (int)f.GetRawConstantValue();
                }
                else
                {
                    FieldInfo f = typeof(Build).GetField(name + "Size");
                    if (f != null) actual = (int)f.GetRawConstantValue();
                }
                if (actual < 0) { Console.WriteLine("  note: " + cpp + " has no C# class (server-only / not needed)"); continue; }
                T.Eq(expect, actual, "sizeof(" + cpp + ")");
            }
        }

        /// <summary>서버 생성 파일(GameCommon/Generated)을 찾는다. 소스 트리 밖에서 돌리면 null.</summary>
        private static string FindServerGenerated(string file)
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string c = Path.Combine(d.FullName, "GameCommon", "Generated", file);
                if (File.Exists(c)) return c;
                c = Path.Combine(d.FullName, "Game", "GameCommon", "Generated", file);
                if (File.Exists(c)) return c;
            }
            return null;
        }

        /// <summary>
        /// 서버와 클라이언트가 각자 생성한 패킷 정의가 어긋나지 않았는지 본다: 패킷 종류 번호(enum 값)와 와이어 크기.
        /// 같은 Excel에서 나왔더라도 한쪽만 다시 생성하면 클라이언트가 조용히 잘못 읽으므로 여기서 잡는다.
        /// </summary>
        public static void MatchesServerGenerated()
        {
            string packets = FindServerGenerated("Packets.gen.cs");
            string types = FindServerGenerated("ProtocolTypes.gen.cs");
            if (packets == null || types == null) { Console.WriteLine("  (skip: server generated files not found)"); return; }

            // 1) 패킷 종류 enum: 서버 텍스트의 이름=값이 클라이언트 enum과 같아야 한다(클라이언트에 있는 이름만 비교).
            System.Text.RegularExpressions.Regex enumRe = new System.Text.RegularExpressions.Regex(@"public enum (\w+) : ushort\s*\{(.*?)\}", System.Text.RegularExpressions.RegexOptions.Singleline);
            System.Text.RegularExpressions.Regex memRe = new System.Text.RegularExpressions.Regex(@"^\s*(\w+)\s*=\s*(\d+)\s*,", System.Text.RegularExpressions.RegexOptions.Multiline);
            Dictionary<string, int> serverType = new Dictionary<string, int>();   // "GatewayPacketType.GwLoginReq" -> 1
            foreach (System.Text.RegularExpressions.Match e in enumRe.Matches(File.ReadAllText(types)))
                foreach (System.Text.RegularExpressions.Match m in memRe.Matches(e.Groups[2].Value))
                    serverType[e.Groups[1].Value + "." + m.Groups[1].Value] = int.Parse(m.Groups[2].Value);

            Assembly asm = typeof(Frame).Assembly;
            foreach (Type et in new[] { typeof(GatewayPacketType), typeof(ZonePacketType) })
                foreach (object v in Enum.GetValues(et))
                {
                    string key = et.Name + "." + v;
                    if (!serverType.TryGetValue(key, out int sv)) { T.Check(false, "server enum has " + key); continue; }
                    T.Eq(sv, (int)(ushort)v, "packet type id " + key);
                }

            // 2) 와이어 크기: 서버 구조체의 Size와 클라이언트 클래스/Build 상수의 Size.
            System.Text.RegularExpressions.Regex pkRe = new System.Text.RegularExpressions.Regex(@"public struct (\w+) : IPacket\s*\{\s*public const int Size = (\d+);");
            int compared = 0;
            foreach (System.Text.RegularExpressions.Match m in pkRe.Matches(File.ReadAllText(packets)))
            {
                string name = m.Groups[1].Value;
                int expect = int.Parse(m.Groups[2].Value);
                int actual = -1;
                Type t = asm.GetType("GameViewer.Core.Protocol." + name);
                FieldInfo f = t != null ? t.GetField("Size") : typeof(Build).GetField(name + "Size");
                if (f != null) actual = (int)f.GetRawConstantValue();
                if (actual < 0) continue;       // 서버 전용 패킷
                T.Eq(expect, actual, "wire size " + name);
                ++compared;
            }
            T.Check(compared > 0, "compared at least one packet with the server definition");
        }

        private static string FieldSig(int offset, string type, string name)
            => offset + ":" + type + ":" + (name.Length > 0 ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name);

        /// <summary>
        /// 서버 생성 파일과 클라이언트 생성 파일의 필드 배치(오프셋, 형식, 이름 순서)를 비교한다.
        /// 서버 Write()가 쓰는 위치와 클라이언트 Parse()/Build가 읽고 쓰는 위치가 같아야 한다. 이름의 첫 글자 대소문자는 무시한다.
        /// </summary>
        public static void FieldLayoutMatchesServer()
        {
            string packets = FindServerGenerated("Packets.gen.cs");
            if (packets == null) { Console.WriteLine("  (skip: server generated files not found)"); return; }
            string clientPath = FindClientGenerated();
            if (clientPath == null) { Console.WriteLine("  (skip: client generated file not found)"); return; }

            // 서버: 구조체별 Write() 본문에서 (오프셋, 형식, 필드)를 읽는다.
            Dictionary<string, List<string>> server = new Dictionary<string, List<string>>();
            System.Text.RegularExpressions.Regex structRe = new System.Text.RegularExpressions.Regex(@"public struct (\w+) : IPacket.*?public readonly int Write\(Span<byte> p\)\s*\{(.*?)return Size;", System.Text.RegularExpressions.RegexOptions.Singleline);
            System.Text.RegularExpressions.Regex prim = new System.Text.RegularExpressions.Regex(@"Write(UInt64|UInt32|Int32|UInt16|Single)LittleEndian\(s\.Slice\((\d+)\), (\w+)\)");
            System.Text.RegularExpressions.Regex u8 = new System.Text.RegularExpressions.Regex(@"s\[(\d+)\] = (\w+);");
            System.Text.RegularExpressions.Regex str = new System.Text.RegularExpressions.Regex(@"WriteString\(s\.Slice\((\d+), ([\w.]+)\), (\w+)\)");
            Dictionary<string, string> primName = new Dictionary<string, string> { { "UInt64", "U64" }, { "UInt32", "U32" }, { "Int32", "I32" }, { "UInt16", "U16" }, { "Single", "F32" } };
            foreach (System.Text.RegularExpressions.Match m in structRe.Matches(File.ReadAllText(packets)))
            {
                List<string> f = new List<string>();
                foreach (string line in m.Groups[2].Value.Split('\n'))
                {
                    System.Text.RegularExpressions.Match a = prim.Match(line);
                    if (a.Success) { f.Add(FieldSig(int.Parse(a.Groups[2].Value), primName[a.Groups[1].Value], a.Groups[3].Value)); continue; }
                    a = u8.Match(line);
                    if (a.Success) { f.Add(FieldSig(int.Parse(a.Groups[1].Value), "U8", a.Groups[2].Value)); continue; }
                    a = str.Match(line);
                    if (a.Success) f.Add(FieldSig(int.Parse(a.Groups[1].Value), "Str(" + a.Groups[2].Value + ")", a.Groups[3].Value));
                }
                server[m.Groups[1].Value] = f;
            }

            string client = File.ReadAllText(clientPath);
            Dictionary<string, int> width = new Dictionary<string, int> { { "U64", 8 }, { "U32", 4 }, { "I32", 4 }, { "F32", 4 }, { "U16", 2 }, { "U8", 1 } };
            int compared = 0;

            // 클라이언트가 받는 패킷: Parse()의 읽기 순서. 오프셋은 헤더 뒤부터 형식 너비를 더해 간다.
            System.Text.RegularExpressions.Regex clsRe = new System.Text.RegularExpressions.Regex(@"public sealed class (\w+)\s*\{(.*?)public static \w+ Parse\(byte\[\] d\)(.*?)return p;", System.Text.RegularExpressions.RegexOptions.Singleline);
            System.Text.RegularExpressions.Regex rd = new System.Text.RegularExpressions.Regex(@"p\.(\w+) = (?:\(\w+\))?r\.(U64|U32|I32|F32|U8|U16|Str)\(([\w.]*)\)");
            foreach (System.Text.RegularExpressions.Match m in clsRe.Matches(client))
            {
                if (!server.TryGetValue(m.Groups[1].Value, out List<string> want)) continue;
                int off = ProtocolConst.HeaderSize;
                List<string> got = new List<string>();
                foreach (System.Text.RegularExpressions.Match r in rd.Matches(m.Groups[3].Value))
                {
                    string type = r.Groups[2].Value;
                    if (type == "Str") { got.Add(FieldSig(off, "Str(" + r.Groups[3].Value + ")", r.Groups[1].Value)); off += ProtocolConst.ChatTextBytes; continue; }
                    got.Add(FieldSig(off, type, r.Groups[1].Value));
                    off += width[type];
                }
                T.Eq(string.Join(" ", want), string.Join(" ", got), "field layout " + m.Groups[1].Value);
                ++compared;
            }

            // 클라이언트가 보내는 패킷: Build.X(...)의 쓰기 순서.
            System.Text.RegularExpressions.Regex bRe = new System.Text.RegularExpressions.Regex(@"public static byte\[\] (\w+)\(.*?\)\s*\{(.*?)return w\.Finish", System.Text.RegularExpressions.RegexOptions.Singleline);
            System.Text.RegularExpressions.Regex wr = new System.Text.RegularExpressions.Regex(@"w\.(U64|U32|I32|F32|U8|U16|Str)\((?:\(\w+\))?(\w+)");
            foreach (System.Text.RegularExpressions.Match m in bRe.Matches(client))
            {
                if (!server.TryGetValue(m.Groups[1].Value, out List<string> want)) continue;
                int off = ProtocolConst.HeaderSize;
                List<string> got = new List<string>();
                foreach (System.Text.RegularExpressions.Match r in wr.Matches(m.Groups[2].Value))
                {
                    string type = r.Groups[1].Value;
                    if (type == "Str") continue;        // 문자열 쓰기는 길이 상수가 호출식에 없어 형식 검사에서 제외한다(크기는 위에서 비교한다)
                    got.Add(FieldSig(off, type, r.Groups[2].Value));
                    off += width[type];
                }
                List<string> wantNoStr = want.FindAll(x => !x.Contains(":Str("));
                T.Eq(string.Join(" ", wantNoStr), string.Join(" ", got), "field layout " + m.Groups[1].Value);
                ++compared;
            }
            T.Check(compared > 0, "compared field layouts with the server definition");
            Console.WriteLine("  compared " + compared + " packet layouts");
        }

        private static string FindClientGenerated()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string c = Path.Combine(d.FullName, "Core", "Protocol", "Generated", "Packets.gen.cs");
                if (File.Exists(c)) return c;
                c = Path.Combine(d.FullName, "GameViewer", "Core", "Protocol", "Generated", "Packets.gen.cs");
                if (File.Exists(c)) return c;
            }
            return null;
        }

        public static void Framer()
        {
            PacketFramer fr = new PacketFramer(4096);
            List<Frame> o = new List<Frame>();
            byte[] a = Pk.Despawn(7), b = Pk.Stop(9, 1.5f, 2.5f, true);
            byte[] all = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, all, 0, a.Length); Buffer.BlockCopy(b, 0, all, a.Length, b.Length);

            // 한 번에
            fr.Push(all, 0, all.Length, o);
            T.Eq(2, o.Count, "two packets in one push");
            // 한 바이트씩
            o.Clear();
            for (int i = 0; i < all.Length; ++i) fr.Push(all, i, 1, o);
            T.Eq(2, o.Count, "two packets byte by byte");
            T.Eq((int)ZonePacketType.ZcDespawnNotify, (int)o[0].Type, "first type");
            T.Eq((int)ZonePacketType.ZcStopNotify, (int)o[1].Type, "second type");
            // 중간에 잘림
            o.Clear();
            fr.Push(all, 0, a.Length + 3, o);
            T.Eq(1, o.Count, "partial second packet waits");
            fr.Push(all, a.Length + 3, b.Length - 3, o);
            T.Eq(2, o.Count, "second completes");
            // 큰 패킷(버퍼 확장)
            byte[] big = new byte[4000]; big[0] = 0xA0; big[1] = 0x0F; big[2] = 0xD1; big[3] = 0x07;
            o.Clear();
            fr.Push(big, 0, big.Length, o);
            T.Eq(1, o.Count, "4000 byte packet");
            // 잘못된 크기
            bool threw = false;
            try { fr.Push(new byte[] { 3, 0, 1, 0 }, 0, 4, o); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "size<4 is a protocol error");
            fr = new PacketFramer(4096);
            threw = false;
            try { fr.Push(new byte[] { 0x01, 0x20, 1, 0 }, 0, 4, o); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "size>max is a protocol error");
        }

        public static void Parsers()
        {
            ZcSpawnNotify s = ZcSpawnNotify.Parse(Pk.Spawn(0x8000000000000001UL, EntityType.Monster, 1.5f, -2.25f, 10f, 20f, 3.5f, true, 120, 150, false, 42));
            T.Eq(0x8000000000000001UL, s.EntityId, "spawn id (top bit)");
            T.Eq((byte)1, s.EntityType, "spawn type");
            T.Near(1.5, s.PosX, 1e-6, "spawn x"); T.Near(-2.25, s.PosY, 1e-6, "spawn y");
            T.Near(10, s.DestX, 1e-6, "spawn dest x"); T.Near(3.5, s.Speed, 1e-6, "spawn speed");
            T.Check(s.Moving && !s.Dead, "spawn flags");
            T.Eq(120, s.Hp, "spawn hp"); T.Eq(150, s.MaxHp, "spawn maxhp"); T.Eq(42u, s.TemplateId, "spawn template");

            ZcDamageNotify d = ZcDamageNotify.Parse(Pk.Damage(5, 6, 77, 23, 100));
            T.Eq(5UL, d.AttackerId, "dmg attacker"); T.Eq(6UL, d.TargetId, "dmg target");
            T.Eq(77, d.Damage, "dmg"); T.Eq(23, d.Hp, "dmg hp"); T.Eq(100, d.MaxHp, "dmg maxhp");

            ZcProjectileNotify p = ZcProjectileNotify.Parse(Pk.Projectile(9, 1, 3, 2, 1f, 2f, 3f, 4f, 250));
            T.Eq(9u, p.ProjectileId, "proj id"); T.Eq(250u, p.FlightMs, "proj flight"); T.Near(4, p.Y1, 1e-6, "proj y1");

            ZcStatusNotify st = ZcStatusNotify.Parse(Pk.Status(3, 1, 4, 6000, true));
            T.Check(st.Applied, "status applied"); T.Eq(6000u, st.DurationMs, "status dur");

            ZcSkillRejectNotify rj = ZcSkillRejectNotify.Parse(Pk.SkillReject(7, SkillRejectReason.Cooldown));
            T.Eq(SkillRejectReason.Cooldown, rj.Reason, "skill reject reason");

            // 짧은 패킷은 예외
            bool threw = false;
            try { ZcSpawnNotify.Parse(new byte[10]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "truncated packet throws");
        }

        public static void Builders()
        {
            byte[] l = Build.GwLoginReq(0x1122334455667788UL);
            T.Eq(12, l.Length, "login size");
            T.Eq(12, l[0] | (l[1] << 8), "login header size");
            T.Eq(1, l[2] | (l[3] << 8), "login header type");
            T.Eq((byte)0x88, l[4], "login charId LE low byte"); T.Eq((byte)0x11, l[11], "login charId LE high byte");

            byte[] e = Build.GwEnterZoneReq(5, 2);
            T.Eq(3, e[2], "enter type"); T.Eq(5, e[4], "enter zone"); T.Eq(2, e[8], "enter hero");

            byte[] m = Build.ZcMoveReq(1f, 2f, 3f, 4f);
            T.Eq(20, m.Length, "move size"); T.Eq(2001, m[2] | (m[3] << 8), "move type");
            T.Near(4.0, BitConverter.ToSingle(m, 16), 1e-6, "move dest y");

            byte[] a = Build.ZcAttackReq(99);
            T.Eq(12, a.Length, "attack size"); T.Eq(99, a[4], "attack target");

            byte[] s = Build.ZcSkillReq(3, 7, 1.5f, 2.5f);
            T.Eq(24, s.Length, "skill size"); T.Eq(3, s[4], "skill id"); T.Eq(7, s[8], "skill target");
            T.Near(2.5, BitConverter.ToSingle(s, 20), 1e-6, "skill y");

            T.Eq(4, Build.GwLeaveZoneReq().Length, "leave size");
        }
    }
}
