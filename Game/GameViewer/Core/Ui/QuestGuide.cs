//***************************************************************************
// QuestGuide.cs : 퀘스트 안내. (1) 가야 할 곳: 퀘스트마다 지금 가면 되는 지점(받는 NPC, 목표 지점, 완료 NPC) 하나를 고른다.
// 퀘스트 창의 [가기] 단추와 월드맵 표시가 같은 계산을 쓴다. 지점은 지금 있는 존의 것만 센다(다른 존으로는 자동으로 가지 않는다).
// (2) 도움말(Tip): 목표 표(QuestObjective)의 Tip 은 그 목표가 진행 중이 되었을 때 한 번만 알리고(QuestTipQueue), {Key:동작} 은 지금 키 설정으로 바꾼다.
// 화면과 무관한 순수 계산이라 시험할 수 있다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Text;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;

namespace GameViewer.Core.Ui
{
    /// <summary>퀘스트가 가리키는 지점 하나. NpcId 가 0 이 아니면 그 NPC 에게(대화까지), 아니면 (X, Y) 로 간다.</summary>
    public sealed class QuestSpot
    {
        public uint QuestId; public string QuestName = "", Text = "";
        public UiQuestState State;
        public float X, Y, Radius; public uint NpcId;
        public string Label { get { return State == UiQuestState.Ready ? "완료하러 가기: " + Text : State == UiQuestState.Open ? "받으러 가기: " + Text : "목표 위치로 가기"; } }
    }

    public static class QuestGuide
    {
        /// <summary>그 퀘스트의 안내 지점(지금 있는 존 안에서). 완료할 수 있으면 완료 NPC, 받을 수 있으면 주는 NPC, 진행 중이면 아직 안 채운 첫 목표 중 이 존의 지점이 있는 것. 없으면 null.</summary>
        public static QuestSpot SpotOf(UiQuest q, uint zoneId, GameData data)
        {
            if (q == null) return null;
            if (q.State == UiQuestState.Active)
            {
                foreach (UiQuestObjective o in q.Objectives)
                    if (!o.Done && o.ZoneId != 0 && o.ZoneId == zoneId)
                        return new QuestSpot { QuestId = q.Id, QuestName = q.Name, Text = o.Text, State = q.State, X = o.X, Y = o.Y, Radius = o.Radius };
                return null;
            }
            uint npcId = q.State == UiQuestState.Ready ? q.TurnInNpcId : q.GiverNpcId;
            NpcRow n = npcId != 0 && data != null ? data.FindNpc(npcId) : null;       // NPC 표는 선택한 존의 것이라 다른 존의 NPC 는 없다
            if (n == null) return null;
            return new QuestSpot { QuestId = q.Id, QuestName = q.Name, Text = n.Name, State = q.State, X = n.X, Y = n.Y, NpcId = n.Id };
        }

        /// <summary>월드맵에 표시할 지점들: 진행 중이거나 완료할 수 있는 퀘스트의 것(받을 수 있는 퀘스트는 NPC 표시가 이미 있어 넣지 않는다).</summary>
        public static List<QuestSpot> All(UiQuestLog log, uint zoneId, GameData data)
        {
            List<QuestSpot> l = new List<QuestSpot>();
            foreach (UiQuest q in log.Quests)
            {
                if (!q.IsActive) continue;
                QuestSpot s = SpotOf(q, zoneId, data);
                if (s != null) l.Add(s);
            }
            return l;
        }

        /// <summary>월드맵의 화면 좌표(sx, sy)에 있는 표시(반지름 radius 픽셀 안에서 가장 가까운 것). 없으면 null.</summary>
        public static QuestSpot AtMapPoint(IList<QuestSpot> spots, MapProjection m, float sx, float sy, float radius = 13f)
        {
            if (spots == null) return null;
            QuestSpot best = null; float bd = radius * radius;
            for (int i = 0; i < spots.Count; ++i)
            {
                float dx = m.ToScreenX(spots[i].X) - sx, dy = m.ToScreenY(spots[i].Y) - sy, d = dx * dx + dy * dy;
                if (d <= bd) { bd = d; best = spots[i]; }
            }
            return best;
        }

        /// <summary>도움말의 {Key:동작} 을 지금 키 설정의 키 이름으로 바꾼다. 모르는 동작 이름은 그대로 둔다(표의 오타가 눈에 띄도록).</summary>
        public static string ExpandTip(string tip, KeyBindings keys)
        {
            if (string.IsNullOrEmpty(tip) || tip.IndexOf("{Key:", StringComparison.Ordinal) < 0) return tip ?? "";
            if (keys == null) keys = new KeyBindings();
            StringBuilder sb = new StringBuilder(tip.Length);
            int i = 0;
            while (i < tip.Length)
            {
                int at = tip.IndexOf("{Key:", i, StringComparison.Ordinal);
                int end = at < 0 ? -1 : tip.IndexOf('}', at);
                if (at < 0 || end < 0) { sb.Append(tip, i, tip.Length - i); break; }
                sb.Append(tip, i, at - i);
                string name = tip.Substring(at + 5, end - at - 5);
                BindAction a;
                if (Enum.TryParse(name, false, out a) && Enum.IsDefined(typeof(BindAction), a)) sb.Append(KeyBindings.KeyName(keys.Get(a)));
                else sb.Append(tip, at, end - at + 1);
                i = end + 1;
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 도움말(Tip) 알림 줄: 진행 중인 퀘스트의 아직 안 채운 목표 중 도움말이 있고 한 번도 알리지 않은 것을 하나씩 내준다(너무 몰리지 않게 GapMs 간격).
    /// 알린 목표는 Seen 에 남는다(설정 파일에 저장해 다음 실행에도 다시 알리지 않는다). 완료할 수 있는 퀘스트와 받을 수 있는 퀘스트의 도움말은 알리지 않는다.
    /// </summary>
    public sealed class QuestTipQueue
    {
        public const long GapMs = 5000;
        public readonly HashSet<uint> Seen;
        public bool Dirty;                                  // Seen 이 늘었다(설정을 저장해야 한다)
        private long _nextMs;

        public QuestTipQueue(HashSet<uint> seen) { Seen = seen ?? new HashSet<uint>(); }

        /// <summary>목표 하나를 가리키는 키(퀘스트 번호 x 16 + 목표 순번). 목표는 퀘스트당 8개까지다.</summary>
        public static uint KeyOf(uint questId, int objectiveIndex) { return questId * 16u + (uint)objectiveIndex; }

        /// <summary>지금 알릴 도움말 글(키 이름을 바꾼 것). 없으면 null. 반환하면 그 목표는 알린 것으로 친다.</summary>
        public string Next(UiQuestLog log, long now, KeyBindings keys)
        {
            if (!log.Known || now < _nextMs) return null;
            foreach (UiQuest q in log.Quests)
            {
                if (q.State != UiQuestState.Active) continue;
                for (int i = 0; i < q.Objectives.Count; ++i)
                {
                    UiQuestObjective o = q.Objectives[i];
                    if (o.Done || o.Tip.Length == 0) continue;
                    if (!Seen.Add(KeyOf(q.Id, i))) continue;
                    Dirty = true; _nextMs = now + GapMs;
                    return QuestGuide.ExpandTip(o.Tip, keys);
                }
            }
            return null;
        }
    }

    /// <summary>퀘스트 창이 보는 안내: 퀘스트의 안내 지점과 거기로 가는 일(가는 방법은 화면 쪽이 정한다).</summary>
    public interface IQuestGuide
    {
        QuestSpot SpotOf(UiQuest q);
        void Go(QuestSpot spot);
        /// <summary>진행 중인 퀘스트의 목표(순번)를 하러 간다(처치 목표면 그 몬스터에게, 아니면 그 지점으로). 기본은 아무것도 하지 않는다.</summary>
        void GoObjective(UiQuest q, int objectiveIndex) { }
    }

    /// <summary>NPC 에게 퀘스트를 받거나 완료할 때 대화창을 거치는가. 받기는 늘 바로 받고, 완료도 바로 하되 본편(Main) 퀘스트의 완료만 마무리 이야기를 보이도록 대화창을 연다.</summary>
    public static class QuestQuick
    {
        public static bool NeedsDialog(UiQuest q) { return q != null && q.State == UiQuestState.Ready && q.Category == "Main"; }
    }

    /// <summary>안내가 없는 쪽(서버에 접속하지 않은 데모, 시험): 가기 단추가 보이지 않는다.</summary>
    public sealed class NoQuestGuide : IQuestGuide
    {
        public QuestSpot SpotOf(UiQuest q) { return null; }
        public void Go(QuestSpot spot) { }
    }

    /// <summary>세션의 존과 표로 안내 지점을 고르고, 가는 일은 OnGo(화면 쪽이 길을 찾아 간다)에 맡긴다.</summary>
    public sealed class SessionQuestGuide : IQuestGuide
    {
        private readonly Func<ViewerSession> _session;
        public Action<QuestSpot> OnGo;
        public Action<uint, int> OnGoObjective;
        public SessionQuestGuide(Func<ViewerSession> session) { _session = session; }

        public QuestSpot SpotOf(UiQuest q)
        {
            ViewerSession s = _session();
            return s == null || s.State != SessionState.InZone ? null : QuestGuide.SpotOf(q, s.ZoneId, s.Data);
        }

        public void Go(QuestSpot spot) { if (spot != null && OnGo != null) OnGo(spot); }
        public void GoObjective(UiQuest q, int objectiveIndex) { if (q != null && OnGoObjective != null) OnGoObjective(q.Id, objectiveIndex); }
    }
}
