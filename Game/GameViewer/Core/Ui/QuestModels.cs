//***************************************************************************
// QuestModels.cs : 퀘스트 창이 보는 모델. 서버가 알려 준 현황(진행 중/끝낸 것)과 퀘스트 표를 합쳐 목록(UiQuestLog)을 만든다.
// 목록은 완료할 수 있는 것, 진행 중인 것(받은 순), 지금 받을 수 있는 것(표의 순서) 순서다. 진행은 모두 서버가 판정하므로 뷰어는 서버가 알려 준 값만 보인다.
// "지금 받을 수 있음"은 서버와 같은 규칙으로 가린다: NPC 에게서 받는 퀘스트 중 진행 중이 아니고 오늘 끝내지 않았고 선행을 끝냈고 레벨이 된 것(자동으로 시작하는 퀘스트는 서버가 알아서 시작한다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public enum UiQuestState { Ready, Active, Open }      // 완료할 수 있음(목표를 다 채움) / 진행 중 / 지금 받을 수 있음

    public sealed class UiQuestObjective
    {
        public string Text = "", Tip = "", Kind = "", Target = ""; public uint Value, Count = 1, ZoneId, TalkNpcId, TargetId; public float X, Y, Radius;          // TalkNpcId: 대화 목표의 NPC(아니면 0)
        public bool HasPlace { get { return ZoneId != 0; } }      // 가야 할 곳이 있다(ZoneId 가 0 이 아니다)
        public bool Done { get { return Value >= Count; } }
        public float Fraction { get { return Count == 0 ? 1f : Math.Min(1f, Value / (float)Count); } }
    }

    /// <summary>보상 한 줄: 아이콘(종류, 번호, 등급)과 글. 아이콘이 없는 보상(영웅 경험치)은 Icon 이 None 이다.</summary>
    public sealed class UiQuestReward
    {
        public UiIconKind Icon; public uint Id; public int Grade; public string Text = "", Badge = "";      // Badge: 아이콘 대신 보이는 작은 딱지(영웅 경험치는 "EXP")
    }

    public sealed class UiQuest
    {
        public uint Id; public string Category = "", Name = "", Summary = "";
        public string[] Story = new string[0], Done = new string[0];
        public UiQuestState State;
        public uint MinLevel, GiverNpcId, TurnInNpcId; public string Giver = "", TurnIn = "";
        public bool CanAbandon, Daily;
        public readonly List<UiQuestObjective> Objectives = new List<UiQuestObjective>();
        public readonly List<string> Rewards = new List<string>();
        public readonly List<UiQuestReward> RewardRows = new List<UiQuestReward>();      // Rewards 와 같은 순서(아이콘과 함께)
        /// <summary>목표를 채운 정도 0..1(목표 수량 합 기준). 완료할 수 있으면 1, 받을 수 있는 것은 0.</summary>
        public float Progress
        {
            get
            {
                if (State == UiQuestState.Ready) return 1f;
                if (State == UiQuestState.Open) return 0f;
                float have = 0, total = 0;
                foreach (UiQuestObjective o in Objectives) { total += o.Count; have += Math.Min(o.Value, o.Count); }
                return total <= 0 ? 0f : have / total;
            }
        }
        public string CategoryName { get { return QuestRow.CategoryName(Category); } }
        public bool IsActive { get { return State != UiQuestState.Open; } }
    }

    public sealed class UiQuestLog
    {
        public readonly List<UiQuest> Quests = new List<UiQuest>();
        public bool CanSkip;                                       // 건너뛸 수 있는 첫 걸음이 남아 있다
        public KeyBindings Keys;                                   // 도움말의 {Key:동작} 을 바꿀 키 설정(없으면 기본 키)
        public bool Known;                                         // 서버가 현황을 한 번이라도 알려 주었다
        internal readonly Dictionary<uint, UiQuest> Made = new Dictionary<uint, UiQuest>();      // 표에서 만든 정적 부분(이름/글/보상 글). 진행과 상태만 다시 채운다
        internal object MadeData, MadeCatalog; internal int MadeVersion;                                                   // Made 를 만든 표와 아이템 목록(바뀌면 버린다)
        public event Action Changed;
        public void Notify() { if (Changed != null) Changed(); }
        public int ReadyCount { get { int n = 0; foreach (UiQuest q in Quests) if (q.State == UiQuestState.Ready) ++n; return n; } }
        public int ActiveCount { get { int n = 0; foreach (UiQuest q in Quests) if (q.IsActive) ++n; return n; } }
        public int OpenCount { get { int n = 0; foreach (UiQuest q in Quests) if (q.State == UiQuestState.Open) ++n; return n; } }
        public UiQuest Find(uint id) { foreach (UiQuest q in Quests) if (q.Id == id) return q; return null; }

        /// <summary>이 NPC 가 지금 내줄 수 있는 일: 완료할 수 있는 퀘스트(이 NPC 가 완료 NPC)가 먼저, 그 다음 받을 수 있는 퀘스트(이 NPC 가 주는 NPC).</summary>
        public List<UiQuest> OffersOf(uint npcId)
        {
            List<UiQuest> l = new List<UiQuest>();
            if (npcId == 0) return l;
            foreach (UiQuest q in Quests) if (q.State == UiQuestState.Ready && q.TurnInNpcId == npcId) l.Add(q);
            foreach (UiQuest q in Quests) if (q.State == UiQuestState.Open && q.GiverNpcId == npcId) l.Add(q);
            return l;
        }
    }

    public interface IQuestBackend
    {
        void Accept(uint questId, uint npcId, Action<UiResult> done);
        void Complete(uint questId, uint npcId, Action<UiResult> done);
        void Abandon(uint questId, Action<UiResult> done);
        void Skip(Action<UiResult> done);
        void Talk(uint npcId);                       // NPC 와 대화했음을 알린다(대화 목표). 결과는 현황으로만 보인다
        void OpenedWindow(string windowId);          // 창을 열었음을 알린다(창 열기 목표). 퀘스트가 보는 창이 아니면 보내지 않는다
        void Refresh();                              // 퀘스트 창을 열 때: 서버에서 현황을 다시 받는다
        bool Pump();                                 // 프레임마다: 서버 알림/응답을 반영하고 목록을 맞춘다. 목록이 바뀌었으면 true
    }

    /// <summary>서버에 연결되지 않은 데모: 퀘스트가 없다.</summary>
    public sealed class NoQuestBackend : IQuestBackend
    {
        public void Accept(uint questId, uint npcId, Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
        public void Complete(uint questId, uint npcId, Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
        public void Abandon(uint questId, Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
        public void Skip(Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
        public void Talk(uint npcId) { }
        public void OpenedWindow(string windowId) { }
        public void Refresh() { }
        public bool Pump() { return false; }
    }

    /// <summary>퀘스트 표와 서버 현황으로 목록(UiQuestLog)을 만든다(화면과 무관한 순수 계산이라 시험할 수 있다).</summary>
    public static class QuestViewBuilder
    {
        /// <summary>목표를 모두 채웠는가(표의 목표 수량 기준).</summary>
        public static bool IsFinished(QuestRow q, ushort[] value)
        {
            for (int i = 0; i < q.Objectives.Count && i < value.Length; ++i)
                if (value[i] < q.Objectives[i].Count) return false;
            return q.Objectives.Count > 0;
        }

        public static string NpcName(GameData data, uint id)
        {
            if (id == 0) return "";
            NpcRow n = data != null ? data.FindNpc(id) : null;
            if (n != null) return n.Name;
            return "NPC " + id.ToString(CultureInfo.InvariantCulture);
        }

        public static string QuestName(GameData data, uint id)
        {
            QuestRow q = data != null ? data.FindQuest(id) : null;
            return q != null ? q.Name : "퀘스트 " + id.ToString(CultureInfo.InvariantCulture);
        }

        public static string RewardText(QuestRewardRow r, ItemCatalog catalog)
        {
            string n = r.Count.ToString("N0", CultureInfo.InvariantCulture);
            if (r.CurrencyId != 0) return UiWallet.Name(r.CurrencyId) + " " + n;
            if (r.ItemId != 0) { ItemInfo it = catalog != null ? catalog.Get(r.ItemId) : null; return (it != null ? it.Name : "아이템 " + r.ItemId) + " x" + n; }
            if (r.HeroExp) return "영웅 경험치 " + n;
            if (r.EquipTier != 0) return EquipNames.ItemName((int)r.EquipSlot, (int)r.EquipTier) + " (장비)";
            if (r.AccTier != 0) return AccessoryNames.ItemName((int)r.AccKind, (int)r.AccTier) + " (장신구)";
            return "";
        }

        /// <summary>보상 한 줄의 아이콘: 재화/아이템/장비/장신구는 그 아이콘, 영웅 경험치는 없음(창이 EXP 배지를 그린다).</summary>
        private static UiQuestReward RewardRow(QuestRewardRow r, string text, ItemCatalog catalog)
        {
            UiQuestReward u = new UiQuestReward { Text = text };
            if (r.CurrencyId != 0) { u.Icon = UiIconKind.Currency; u.Id = r.CurrencyId; }
            else if (r.ItemId != 0) { ItemInfo it = catalog != null ? catalog.Get(r.ItemId) : null; u.Icon = UiIconKind.Item; u.Id = r.ItemId; u.Grade = it != null ? it.Grade : 0; }
            else if (r.EquipTier != 0) { u.Icon = UiIconKind.Equip; u.Id = r.EquipSlot; u.Grade = (int)r.EquipTier; }
            else if (r.HeroExp) u.Badge = "EXP";
            else if (r.AccTier != 0) { u.Icon = UiIconKind.Equip; u.Id = (uint)EquipNames.AccessorySlot + r.AccKind; u.Grade = (int)r.AccTier; }
            return u;
        }

        /// <summary>표에서 만든 항목을 다시 쓴다(진행이 바뀔 때마다 모든 퀘스트의 글과 보상 글을 새로 만들지 않는다). 진행은 0, 상태는 호출한 쪽이 채운다.</summary>
        private static UiQuest Get(UiQuestLog log, QuestRow q, GameData data, ItemCatalog catalog)
        {
            UiQuest u;
            if (!log.Made.TryGetValue(q.Id, out u)) { u = Make(q, data, catalog); log.Made[q.Id] = u; }
            foreach (UiQuestObjective o in u.Objectives) o.Value = 0;
            return u;
        }

        private static UiQuest Make(QuestRow q, GameData data, ItemCatalog catalog)
        {
            UiQuest u = new UiQuest
            {
                Id = q.Id, Category = q.Category, Name = q.Name, Summary = q.Summary, Story = q.Story, Done = q.Done, MinLevel = q.MinLevel,
                GiverNpcId = q.GiverNpcId, TurnInNpcId = q.TurnInNpcId, Giver = NpcName(data, q.GiverNpcId), TurnIn = NpcName(data, q.TurnInNpcId), CanAbandon = q.CanAbandon, Daily = q.IsDaily,
            };
            foreach (QuestObjectiveRow o in q.Objectives) u.Objectives.Add(new UiQuestObjective { Text = o.Text, Tip = o.Tip, Kind = o.Kind, Target = o.Target, Count = o.Count, ZoneId = o.ZoneId, TalkNpcId = o.Kind == "TalkNpc" ? o.TargetId : 0, TargetId = o.TargetId, X = o.X, Y = o.Y, Radius = o.Radius });
            foreach (QuestRewardRow r in q.Rewards) { string t = RewardText(r, catalog); if (t.Length == 0) continue; u.Rewards.Add(t); u.RewardRows.Add(RewardRow(r, t, catalog)); }
            return u;
        }

        /// <summary>
        /// 목록을 다시 만든다. active 는 서버가 알려 준 진행 중인 퀘스트(받은 순), done 은 끝낸 퀘스트 ID(일일은 오늘 끝낸 것만), level 은 영웅 레벨.
        /// 표에 없는 퀘스트(서버와 표가 어긋남)는 건너뛴다.
        /// </summary>
        public static void Build(UiQuestLog log, GameData data, ItemCatalog catalog, IList<QuestEntry> active, ICollection<ushort> done, uint level, bool known)
        {
            log.Quests.Clear();
            log.Known = known;
            log.CanSkip = false;
            int ver = catalog != null ? catalog.Version : 0;
            if (!ReferenceEquals(log.MadeData, data) || !ReferenceEquals(log.MadeCatalog, catalog) || log.MadeVersion != ver) { log.Made.Clear(); log.MadeData = data; log.MadeCatalog = catalog; log.MadeVersion = ver; }
            if (data == null || data.Quests.Count == 0) return;

            List<UiQuest> ready = new List<UiQuest>(), going = new List<UiQuest>(), open = new List<UiQuest>();
            HashSet<uint> activeIds = new HashSet<uint>();
            foreach (QuestEntry e in active)
            {
                QuestRow q = data.FindQuest(e.QuestId);
                if (q == null) continue;
                activeIds.Add(q.Id);
                UiQuest u = Get(log, q, data, catalog);
                for (int i = 0; i < u.Objectives.Count && i < e.Value.Length; ++i) u.Objectives[i].Value = Math.Min(e.Value[i], u.Objectives[i].Count);
                bool fin = IsFinished(q, e.Value);
                u.State = fin ? UiQuestState.Ready : UiQuestState.Active;
                (fin ? ready : going).Add(u);
            }
            foreach (QuestRow q in data.Quests)
            {
                if (q.Skippable && !done.Contains((ushort)q.Id)) log.CanSkip = true;
                if (q.AutoStart || activeIds.Contains(q.Id) || done.Contains((ushort)q.Id)) continue;
                if (q.PrereqId != 0 && !done.Contains((ushort)q.PrereqId)) continue;
                if (level < q.MinLevel) continue;
                UiQuest u = Get(log, q, data, catalog);
                u.State = UiQuestState.Open;
                open.Add(u);
            }
            log.Quests.AddRange(ready); log.Quests.AddRange(going); log.Quests.AddRange(open);
        }
    }

    /// <summary>진행 중인 퀘스트를 화면 오른쪽 추적창(UiTracker)의 줄로 만든다. 완료할 수 있는 것이 먼저(목록 순서 그대로), 최대 MaxQuests 건. 줄을 누르면 그 퀘스트를 퀘스트 창에서 연다(Tag = 퀘스트 ID).</summary>
    public static class QuestTrackerBuilder
    {
        public const int MaxQuests = 5;
        private const float TitleSize = 20, BodySize = 19, Indent = 10, QuestGap = 7, ChipW = 86;

        public static void Fill(UiTracker t, UiQuestLog log)
        {
            t.Title = "퀘스트";
            t.Lines.Clear();
            t.Count = log.ActiveCount;
            t.Badge = log.ReadyCount;
            int n = 0;
            foreach (UiQuest q in log.Quests)
            {
                if (!q.IsActive) continue;
                if (++n > MaxQuests) break;
                bool ready = q.State == UiQuestState.Ready;
                int head = ready ? UiTheme.Good : QuestWindow.CategoryColor(q.Category);
                string title = (ready ? "✔ " : "") + q.Name;
                bool first = true;
                string chip = "[" + q.CategoryName + "]";
                foreach (string w in UiTextMetrics.Wrap(title, TitleSize, UiTracker.PanelW - 2 * UiTracker.Pad - UiTracker.BodyInset - ChipW - UiTrackerLine.StatusW))
                {
                    t.Lines.Add(new UiTrackerLine { Text = w, Argb = ready ? UiTheme.Good : head, Bold = true, Size = TitleSize, Tag = q.Id, Gap = first && n > 1 ? QuestGap : 0, Status = first ? (ready ? "완료 가능" : (Math.Max(0f, Math.Min(1f, q.Progress)) * 100f).ToString("0.#") + "%") : "", Prefix = first ? chip : "", PrefixArgb = head, Indent = first ? 0 : ChipW });
                    first = false;
                }
                t.Lines.Add(new UiTrackerLine { Bar = q.Progress, Argb = head, Tag = q.Id });
                if (ready)
                {
                    string go = q.TurnInNpcId != 0 ? q.TurnIn + "에게 가서 완료하세요" : "완료 처리 중";
                    foreach (string w in UiTextMetrics.Wrap("→ " + go, BodySize, UiTracker.PanelW - 2 * UiTracker.Pad - UiTracker.BodyInset - Indent))
                        t.Lines.Add(new UiTrackerLine { Text = w, Argb = UiTheme.Good, Size = BodySize, Indent = Indent, Tag = q.Id });
                    continue;
                }
                foreach (UiQuestObjective o in q.Objectives)
                {
                    string text = (o.Done ? "✔ " : "· ") + o.Text + (o.Count > 1 ? " (" + Math.Min(o.Value, o.Count) + "/" + o.Count + ")" : "");
                    foreach (string w in UiTextMetrics.Wrap(text, BodySize, UiTracker.PanelW - 2 * UiTracker.Pad - UiTracker.BodyInset - Indent))
                        t.Lines.Add(new UiTrackerLine { Text = w, Argb = o.Done ? UiTheme.TextDim : UiTheme.Text, Size = BodySize, Indent = Indent, Tag = q.Id });
                }
            }
        }
    }
}
