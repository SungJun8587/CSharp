//***************************************************************************
// ServerAdminSource.cs : 관리 창의 명령을 뷰어 세션으로 보내고, 서버가 돌려준 마지막 결과를 글로 만든다.
//***************************************************************************
using System;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class ServerAdminSource : IUiAdminSource
    {
        private readonly Func<ViewerSession> _session;
        public ServerAdminSource(Func<ViewerSession> session) { _session = session; }

        public bool Send(AdminOp op, bool set, uint arg, long value)
        {
            ViewerSession s = _session();
            return s != null && s.SendAdmin(op, set, arg, value);
        }

        public string Result(out bool ok)
        {
            ok = true;
            ViewerSession s = _session();
            if (s == null || s.World.AdminSeq == 0) return "";
            byte r = s.World.LastAdminResult;
            ok = r == (byte)AdminResult.Ok;
            return ok ? "결과: 적용됨, 현재 값 " + s.World.LastAdminValue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "실패: " + ZcAdminRes.Text(r);
        }
    }
}
