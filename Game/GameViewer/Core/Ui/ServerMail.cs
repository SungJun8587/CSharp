//***************************************************************************
// ServerMail.cs : 우편함을 서버와 연결하는 IMailBackend.
// 서버가 알려 준 우편함(World.Mails)을 우편함 창 모델(UiMailbox)에 맞추고(Sync, 프레임마다), 읽기/받기/모두 받기/지우기를 서버에 요청한다.
// 받기는 서버가 정답이므로 요청을 보낸 뒤 결과가 올 때까지 같은 종류의 요청을 막고, 결과 통지(우편 목록)가 오면 모델이 바뀐다.
// 패키지 우편은 패키지의 구매 즉시 보상을 첨부로 보여 주고, 본문 끝에 받으면 얻는 패키지 이름을 적는다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public sealed class ServerMailBackend : IMailBackend
    {
        private readonly UiMailbox _box;
        private readonly Func<ViewerSession> _session;
        private ViewerSession _seenSession; private int _seenVersion = -1;
        private Action<UiResult> _done; private int _resSeq; private byte _op; private int _sentMs;
        private const int ReplyTimeoutMs = 8000;        // 서버가 요청을 버리면(요청 제한 등) 답이 없으므로 이 시간 뒤 포기한다

        public ServerMailBackend(UiMailbox box, Func<ViewerSession> session) { _box = box; _session = session; }

        private static bool Live(ViewerSession s) { return s != null && s.State == SessionState.InZone; }

        public void Refresh() { ViewerSession s = _session(); if (Live(s)) s.RequestMailBox(); }

        public void Read(uint id)
        {
            ViewerSession s = _session();
            UiMail m = _box.Find(id);
            if (!Live(s) || m == null || m.Read) return;
            m.Read = true; _box.Notify();                    // 읽음 표시는 바로 보이고, 서버가 알려 주는 우편함이 같은 값을 다시 준다
            s.SendMail(MailOp.Read, id);
        }

        public void Claim(uint id, Action<UiResult> done) { Send(MailOp.Claim, id, done); }
        public void ClaimAll(Action<UiResult> done) { Send(MailOp.ClaimAll, 0, done); }
        public void DeleteRead(Action<UiResult> done) { Send(MailOp.DeleteRead, 0, done); }

        private void Send(MailOp op, uint id, Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_done != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _resSeq = s.World.MailResSeq; _op = (byte)op; _done = done; _sentMs = Environment.TickCount;
            if (!s.SendMail(op, id)) { _done = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        /// <summary>프레임마다: 서버 응답을 끝내고 우편함 모델을 서버 값에 맞춘다. 모델이 바뀌었으면 true.</summary>
        public bool Sync()
        {
            ViewerSession s = _session();
            if (!Live(s))
            {
                if (_done != null) { Action<UiResult> d = _done; _done = null; d(UiResult.Fail("서버와 연결이 끊겼습니다")); }
                return false;
            }
            WorldModel w = s.World;
            bool changed = false;
            if (!ReferenceEquals(_seenSession, s) || _seenVersion != w.MailVersion)
            {
                _seenSession = s; _seenVersion = w.MailVersion;
                Rebuild(w, s.Data);
                changed = true;
            }
            if (_done != null && w.MailResSeq != _resSeq && (w.LastMailRes == null || w.LastMailRes.Op != _op))
                _resSeq = w.MailResSeq;         // 앞서 보낸 읽기 요청의 결과 같은 다른 요청의 결과다: 우리 요청의 결과를 계속 기다린다
            if (_done != null && unchecked(Environment.TickCount - _sentMs) > ReplyTimeoutMs)
            {
                Action<UiResult> d = _done; _done = null;
                d(UiResult.Fail("서버 응답이 없습니다. 잠시 후 다시 시도하세요"));
            }
            else if (_done != null && w.MailResSeq != _resSeq)
            {
                Action<UiResult> d = _done; _done = null;
                ZcMailRes r = w.LastMailRes;
                if (r.Result != (byte)MailResult.Ok) d(UiResult.Fail(MailText.ResultText(r.Result)));
                else if (r.Op == (byte)MailOp.DeleteRead) d(UiResult.Success("읽은 우편 " + r.Count + "통을 삭제했습니다"));
                else if (r.Op == (byte)MailOp.ClaimAll) d(UiResult.Success(r.Count + "통의 첨부를 받았습니다"));
                else d(UiResult.Success("첨부를 받았습니다"));
            }
            return changed;
        }

        /// <summary>서버가 준 우편함으로 모델을 다시 만든다.</summary>
        private void Rebuild(WorldModel w, GameData data)
        {
            _box.Mails.Clear();
            foreach (MailEntry e in w.Mails)
                _box.Mails.Add(Convert(e, w.MailNow, data));
            _box.Notify();
        }

        public static UiMail Convert(MailEntry e, uint now, GameData data)
        {
            UiMail m = new UiMail
            {
                Id = e.MailId, Sender = "운영팀", Title = e.Title, Body = e.Body, Read = e.Read, Claimed = e.Claimed,
                SentText = DateTimeOffset.FromUnixTimeSeconds(e.ReceivedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                DaysLeft = e.ExpireAt == 0 ? -1 : e.ExpireAt <= now ? 0 : (int)Math.Min(int.MaxValue, (e.ExpireAt - now) / 86400),
            };
            if (e.Kind == MailKind.Item)
            {
                foreach (KeyValuePair<uint, uint> r in e.Rewards) m.Items.Add(new UiMailItem { Id = r.Key, Count = r.Value });
                return m;
            }
            m.HasPackage = true;
            StringBuilder names = new StringBuilder();
            foreach (KeyValuePair<uint, uint> r in e.Rewards)
            {
                ShopPackageRow pk = data == null ? null : data.ShopPackages.Find(x => x.Id == r.Key);
                if (names.Length > 0) names.Append(", ");
                names.Append(pk != null ? pk.Name : "패키지 " + r.Key);
                if (pk == null) continue;
                foreach (ShopPackageRewardRow w in pk.Rewards)
                    if (w.Level == 0) m.Items.Add(new UiMailItem { IsCurrency = w.IsCurrency, Id = w.IsCurrency ? w.CurrencyId : w.ItemId, Count = w.Count });
            }
            m.Body = (m.Body.Length > 0 ? m.Body + "\n\n" : "") + "[패키지] " + names + "\n받으면 이 패키지를 얻습니다. 레벨 보상은 상점에서 받습니다.";
            return m;
        }
    }
}
