//***************************************************************************
// ServerQuest.cs : 퀘스트를 서버와 연결하는 IQuestBackend.
// 서버가 알려 준 현황(World.QuestActive/QuestDone)과 퀘스트 표로 목록 모델(UiQuestLog)을 만들고(Pump, 프레임마다), 받기/완료/포기/건너뛰기를 서버에 요청한다.
// 요청은 하나씩만 보내고(답이 올 때까지 같은 종류의 요청을 막는다) 서버가 스스로 알리는 일(시작/완료/목표 달성/일일 초기화)은 알림 글로 바꾸어 Notice 로 내보낸다.
// 대화와 창 열기는 답을 기다리지 않고(서버가 조용히 세고, 결과는 현황으로만 보인다), 그 목표가 남아 있는 퀘스트가 있을 때만 보낸다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public sealed class ServerQuestBackend : IQuestBackend
    {
        /// <summary>서버 QuestData.Windows 와 같은 순서(와이어 계약: 창 열기 요청의 Arg 가 이 순번이다). 창 ID 는 클라이언트 창 ID 다.</summary>
        public static readonly string[] Windows = { "inventory", "skillbook", "pet", "hero", "mail", "shop", "power" };

        private readonly UiQuestLog _log;
        private readonly ItemCatalog _catalog;
        private readonly Func<ViewerSession> _session;
        private readonly Func<uint> _level;
        private ViewerSession _seenSession; private int _seenVersion = -1; private uint _seenLevel; private bool _dirty = true;
        private Action<UiResult> _done; private QuestOp _op; private int _sentMs;
        private const int ReplyTimeoutMs = 8000;        // 서버가 요청을 버리면(요청 제한 등) 답이 없으므로 이 시간 뒤 포기한다

        /// <summary>알릴 일이 생겼을 때(글, 좋은 소식인가). 화면이 토스트와 로그로 보여 준다.</summary>
        public Action<string, bool> Notice = delegate { };

        public ServerQuestBackend(UiQuestLog log, ItemCatalog catalog, Func<ViewerSession> session, Func<uint> level)
        {
            _log = log; _catalog = catalog; _session = session; _level = level;
        }

        private static bool Live(ViewerSession s) { return s != null && s.State == SessionState.InZone; }

        public void Refresh() { ViewerSession s = _session(); if (Live(s)) s.SendQuest(QuestOp.Sync); }
        public void Talk(uint npcId) { ViewerSession s = _session(); if (Live(s) && npcId != 0 && HasTalkGoal(s, npcId)) s.SendQuest(QuestOp.Talk, 0, npcId); }

        /// <summary>그 NPC 와 대화하는 목표가 아직 안 채워진 퀘스트가 진행 중인가(없으면 NPC 를 누를 때마다 요청을 보내지 않는다).</summary>
        private static bool HasTalkGoal(ViewerSession s, uint npcId)
        {
            GameData d = s.Data;
            if (d == null || d.Quests.Count == 0) return false;
            foreach (QuestEntry e in s.World.QuestActive)
            {
                QuestRow q = d.FindQuest(e.QuestId);
                if (q == null) continue;
                for (int i = 0; i < q.Objectives.Count && i < e.Value.Length; ++i)
                    if (q.Objectives[i].Kind == "TalkNpc" && q.Objectives[i].TargetId == npcId && e.Value[i] < q.Objectives[i].Count) return true;
            }
            return false;
        }

        public void OpenedWindow(string windowId)
        {
            ViewerSession s = _session();
            int i = Array.IndexOf(Windows, windowId);
            if (i < 0 || !Live(s) || !HasWindowGoal(s)) return;
            s.SendQuest(QuestOp.Window, 0, (uint)i);
        }

        /// <summary>창 열기 목표가 진행 중인 퀘스트에 하나라도 있는가(없으면 창을 열 때마다 요청을 보내지 않는다).</summary>
        private static bool HasWindowGoal(ViewerSession s)
        {
            GameData d = s.Data;
            if (d == null || d.Quests.Count == 0) return false;
            foreach (QuestEntry e in s.World.QuestActive)
            {
                QuestRow q = d.FindQuest(e.QuestId);
                if (q == null) continue;
                for (int i = 0; i < q.Objectives.Count; ++i)
                    if (i < e.Value.Length && q.Objectives[i].Kind == "OpenWindow" && e.Value[i] < q.Objectives[i].Count) return true;
            }
            return false;
        }

        public void Accept(uint questId, uint npcId, Action<UiResult> done) { Send(QuestOp.Accept, questId, npcId, done); }
        public void Complete(uint questId, uint npcId, Action<UiResult> done) { Send(QuestOp.Complete, questId, npcId, done); }
        public void Abandon(uint questId, Action<UiResult> done) { Send(QuestOp.Abandon, questId, 0, done); }
        public void Skip(Action<UiResult> done) { Send(QuestOp.Skip, 0, 0, done); }

        private void Send(QuestOp op, uint questId, uint arg, Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_done != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _op = op; _done = done; _sentMs = Environment.TickCount;
            if (!s.SendQuest(op, questId, arg)) { _done = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        private void Finish(UiResult r) { Action<UiResult> d = _done; _done = null; if (d != null) d(r); }

        /// <summary>프레임마다: 서버 알림과 요청 결과를 처리하고 목록을 현황에 맞춘다. 목록이 바뀌었으면 true.</summary>
        public bool Pump()
        {
            ViewerSession s = _session();
            if (!Live(s))
            {
                if (_done != null) Finish(UiResult.Fail("서버와 연결이 끊겼습니다"));
                return false;
            }
            WorldModel w = s.World;
            while (w.QuestNotices.Count > 0) OnNotice(w.QuestNotices.Dequeue(), s.Data);
            if (_done != null && unchecked(Environment.TickCount - _sentMs) > ReplyTimeoutMs)
                Finish(UiResult.Fail("서버 응답이 없습니다. 잠시 후 다시 시도하세요"));

            uint level = _level();
            bool changed = false;
            if (_dirty || !ReferenceEquals(_seenSession, s) || _seenVersion != w.QuestVersion || _seenLevel != level)
            {
                _dirty = false; _seenSession = s; _seenVersion = w.QuestVersion; _seenLevel = level;
                QuestViewBuilder.Build(_log, s.Data, _catalog, w.QuestActive, w.QuestDone, level, w.QuestKnown);
                _log.Notify();
                changed = true;
            }
            return changed;
        }

        private void OnNotice(ZcQuestRes r, GameData data)
        {
            QuestOp op = (QuestOp)r.Op;
            // 요청의 답: 우리가 기다리는 요청과 같은 종류이면 끝낸다. 건너뛰기는 성공이 알림(Skipped)으로만 오고 실패만 요청의 답으로 온다
            if (_done != null)
            {
                if (op == _op && r.Result != 0) { Finish(UiResult.Fail(QuestText.ResultText(r.Result))); return; }
                if (op == _op && _op != QuestOp.Skip)
                {
                    string name = QuestViewBuilder.QuestName(data, r.QuestId);
                    // 완료는 서버의 완료 알림(Completed)이 글을 내보내므로 여기서는 글을 비운다(같은 말이 두 번 나오지 않게)
                    Finish(UiResult.Success(_op == QuestOp.Accept ? "퀘스트를 받았습니다: " + name : _op == QuestOp.Abandon ? "퀘스트를 포기했습니다: " + name : ""));
                    return;
                }
                if (op == QuestOp.Skipped && _op == QuestOp.Skip) { Finish(UiResult.Success(r.Extra + "개의 첫 걸음을 건너뛰었습니다")); return; }
            }
            // 서버가 스스로 알린 일(요청의 답이 아니라 알림 종류가 온다)
            switch (op)
            {
                case QuestOp.Started: Notice("새 퀘스트: " + QuestViewBuilder.QuestName(data, r.QuestId), true); break;
                case QuestOp.Completed:
                    if (r.Result == (byte)QuestResult.BagFull) Notice("가방과 우편함이 가득 차 '" + QuestViewBuilder.QuestName(data, r.QuestId) + "' 보상을 받지 못했습니다. 자리를 비워 주세요", false);
                    else Notice("퀘스트 완료: " + QuestViewBuilder.QuestName(data, r.QuestId) + ((r.Extra & 1) != 0 ? " (보상 일부는 우편으로 보냈습니다)" : ""), true);
                    break;
                case QuestOp.Skipped: Notice("첫 걸음 " + r.Extra + "개를 건너뛰었습니다", true); break;
                case QuestOp.Expired: Notice("일일 퀘스트가 초기화되었습니다", true); break;
                case QuestOp.Ready:
                {
                    QuestRow q = data != null ? data.FindQuest(r.QuestId) : null;
                    string to = q != null && q.TurnInNpcId != 0 ? " - " + QuestViewBuilder.NpcName(data, q.TurnInNpcId) + "에게 가세요" : "";
                    Notice("목표 달성: " + QuestViewBuilder.QuestName(data, r.QuestId) + to, true);
                    break;
                }
            }
        }
    }
}
