//***************************************************************************
// ServerAdminSource.cs : 관리 창의 명령을 뷰어 세션으로 보내고, 서버가 돌려준 마지막 결과를 글로 만든다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class ServerAdminSource : IUiAdminSource, IUiServerInfoSource, IUiServerListSource
    {
        private readonly Func<ViewerSession> _session;
        public ServerAdminSource(Func<ViewerSession> session) { _session = session; }

        public bool Send(AdminOp op, bool set, uint arg, long value)
        {
            ViewerSession s = _session();
            return s != null && s.SendAdmin(op, set, arg, value);
        }

        public bool SendServerInfo()
        {
            ViewerSession s = _session();
            return s != null && s.SendServerInfo();
        }

        public ZcServerInfoRes ServerInfo(out int seq)
        {
            ViewerSession s = _session();
            seq = s == null ? 0 : s.World.ServerInfoSeq;
            return s == null ? null : s.World.LastServerInfo;
        }

        public bool SendServerList()
        {
            ViewerSession s = _session();
            return s != null && s.SendServerList();
        }

        public GwServerListRes ServerList(out int seq)
        {
            ViewerSession s = _session();
            seq = s == null ? 0 : s.ServerListSeq;
            return s == null ? null : s.LastServerList;
        }

        public string ConnectedAddress
        {
            get { ViewerSession s = _session(); return s == null || s.Config == null ? "" : s.Config.Host + ":" + s.Config.Port; }
        }

        public uint MyZoneId { get { ViewerSession s = _session(); return s == null ? 0u : s.ZoneId; } }

        public bool SendCombatSim(CombatSimInput q)
        {
            ViewerSession s = _session();
            return s != null && s.SendCombatSim(q);
        }

        public ZcCombatSimRes CombatSim(out int seq)
        {
            ViewerSession s = _session();
            seq = s == null ? 0 : s.World.CombatSimSeq;
            return s == null ? null : s.World.LastCombatSim;
        }

        public bool SendMail(MailKind kind, byte days, string title, string body, IList<KeyValuePair<uint, uint>> rewards)
        {
            ViewerSession s = _session();
            return s != null && s.SendMailSend(kind, days, 0, title, body, rewards);
        }

        private int _adminSeen, _mailSeen; private bool _mailLatest;       // 마지막으로 도착한 결과가 관리 명령인지 우편 보내기인지

        public string Result(out bool ok)
        {
            ok = true;
            ViewerSession s = _session();
            if (s == null) return "";
            if (s.World.AdminSeq != _adminSeen) { _adminSeen = s.World.AdminSeq; _mailLatest = false; }
            if (s.World.MailSendSeq != _mailSeen) { _mailSeen = s.World.MailSendSeq; _mailLatest = true; }
            if (_mailLatest && s.World.MailSendSeq != 0)
            {
                ok = s.World.LastMailSendResult == (byte)MailSendResult.Ok;
                return ok ? "결과: 우편을 보냈습니다(우편 번호 " + s.World.LastMailSendId + ")" : "실패: " + MailText.SendResultText(s.World.LastMailSendResult);
            }
            if (s.World.AdminSeq == 0) return "";
            byte r = s.World.LastAdminResult;
            ok = r == (byte)AdminResult.Ok;
            return ok ? "결과: 적용됨, 현재 값 " + s.World.LastAdminValue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "실패: " + ZcAdminRes.Text(r);
        }
    }
}
