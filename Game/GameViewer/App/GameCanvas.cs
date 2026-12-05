//***************************************************************************
// GameCanvas.cs : 게임 화면을 그리는 더블 버퍼 컨트롤 + 마우스/키보드 입력 처리.
// 로직은 Core(ViewerSession/AutoPilot)에 있고, 이 클래스는 입력을 명령으로 바꾸고 SceneRenderer 로 그리기만 한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using CancellationTokenSource = System.Threading.CancellationTokenSource;
using System.Threading.Tasks;
using GameViewer.App.Render;
using GameViewer.Core;
using GameViewer.Core.Audio;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Net;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;

namespace GameViewer.App
{
    public sealed partial class GameCanvas : Control
    {
        private bool _mapExplorerOpen;
        private readonly SceneRenderer _renderer = new SceneRenderer();
        private readonly ViewState _view = new ViewState();
        private readonly UiManager _ui = new UiManager();           // 가방/상점/우편/환경설정 같은 새 창(Core/Ui). 입력은 이쪽이 먼저 받는다.
        private readonly GdiUiCanvas _uic = new GdiUiCanvas();
        private readonly UiDemoData _uiData = new UiDemoData();     // 서버 연동 전 데모 데이터
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private ViewerSession _session;
        private EquipGainPrompt _equipPrompt;                       // 처치 보상으로 더 좋은 장비를 얻으면 장착을 묻는 창(Core/Ui)
        private AutoPilot _pilot;
        private BossRush _rush;
        private NpcGuide _npcGuide;
        private QuestTipQueue _questTips;          // 퀘스트 도움말(Tip)을 한 번씩 알린다(알린 것은 settings.json 에 남는다)
        private bool _questSpotsDirty = true;    // 월드맵의 퀘스트 안내 지점을 다시 계산해야 한다
        private ViewerSession _questSpotsSession;
        private bool _npcResumeAuto;            // NPC 안내로 오기 전에 자동 전투 중이었으면, 대화창을 닫을 때 다시 켠다
        private AutoPotion _autoPotion;
        private ItemPicker _picker;
        private DemoDirector _demo;
        private bool _follow = true;
        private double _targetScale;                    // 확대 목표(부드럽게 따라간다)
        private bool _rightDown;
        private bool _itemResume;                   // 자동 전투 중에 아이템을 눌러 줍는 동안: 다 주우면 자동 전투를 다시 켠다
        private bool _clickResume;                  // 이번 클릭 직전에 '대기'(이동 후 자동 전투 복귀) 상태였는가
        private int _fpsFrames; private long _fpsLast;
        private double _perfPaintSum, _perfPaintMax, _perfPresentSum;
        private long _perfAlloc, _perfReadCalls, _perfReadBytes;
        private double _perfReadMs;
        private int _perfGc0, _perfGc1, _perfGc2;
        private bool _perfStarted;
        private static readonly bool PerfLog = GameViewer.Core.Config.EngineConfig.Current.Diagnostics.EnablePerformanceLog;
        private void SamplePaint(double paint, double present, long allocated)
        {
            long now = Now;
            if (!_perfStarted || now - _fpsLast > 5000)
            {
                _perfStarted = true; _fpsLast = now; _fpsFrames = 0;
                _perfPaintSum = _perfPaintMax = _perfPresentSum = 0; _perfAlloc = 0;
                _perfReadCalls = Forest.MonsterGl.ReadbackCalls; _perfReadBytes = Forest.MonsterGl.ReadbackBytes;
                _perfReadMs = Forest.MonsterGl.ReadbackMilliseconds;
                _perfGc0 = GC.CollectionCount(0); _perfGc1 = GC.CollectionCount(1); _perfGc2 = GC.CollectionCount(2);
                _renderer.ResetPerf(); return;
            }
            ++_fpsFrames; _perfPaintSum += paint; _perfPaintMax = Math.Max(_perfPaintMax, paint);
            _perfPresentSum += present; _perfAlloc += Math.Max(0, allocated);
            if (now - _fpsLast < 1000) return;
            int n = _fpsFrames;
            _view.Fps = n * 1000.0 / (now - _fpsLast);
            _view.PerfTiming = $"Paint {_perfPaintSum/n:0.0} / max {_perfPaintMax:0.0} ms · Present {_perfPresentSum/n:0.0} ms";
            _view.PerfMemory = $"Alloc {_perfAlloc/1024.0/n:0.0} KiB/frame · GC {GC.CollectionCount(0)-_perfGc0}/{GC.CollectionCount(1)-_perfGc1}/{GC.CollectionCount(2)-_perfGc2}";
            _view.PerfReadback = $"3D readback {(Forest.MonsterGl.ReadbackMilliseconds-_perfReadMs)/n:0.00} ms · {(Forest.MonsterGl.ReadbackBytes-_perfReadBytes)/1024.0/n:0.0} KiB/frame · {(Forest.MonsterGl.ReadbackCalls-_perfReadCalls)/(double)n:0.0} calls";
            _view.PerfScene = _renderer.PerfSummary(n);
            if (PerfLog) Console.WriteLine($"PERF {now} FPS {_view.Fps:0.0} | {_view.PerfTiming} | {_view.PerfMemory} | {_view.PerfReadback} | {_view.PerfScene}");
            _fpsLast = now; _fpsFrames = 0;
            _perfPaintSum = _perfPaintMax = _perfPresentSum = 0; _perfAlloc = 0;
            _perfReadCalls = Forest.MonsterGl.ReadbackCalls; _perfReadBytes = Forest.MonsterGl.ReadbackBytes;
            _perfReadMs = Forest.MonsterGl.ReadbackMilliseconds;
            _perfGc0 = GC.CollectionCount(0); _perfGc1 = GC.CollectionCount(1); _perfGc2 = GC.CollectionCount(2);
            _renderer.ResetPerf();
        }
        private readonly ViewerConfig _cfg;
        private GameData _data;                        // 로딩이 끝나면 채운다
        private readonly StartupLoader _loader;
        private enum Phase { Loading, Select, Playing, Failed }
        private Phase _phase = Phase.Loading;
        private StartScreen _start;
        private float _loadShown;                       // 화면에 보이는 진행률(실제 진행률을 부드럽게 따라간다)
        private int _selIndex, _hoverCard = -1;         // 영웅 선택 화면: 고른 카드 / 마우스가 올라간 카드(-2 = 시작 버튼)
        private readonly bool _demoMode;
        private readonly SoundFx _sfx = new SoundFx();
        private readonly HashSet<ViewEffect> _sfxSeen = new HashSet<ViewEffect>();
        private bool _sfxPrimed;
        private readonly HeartbeatClock _heart = new HeartbeatClock();
        private readonly string _settingsPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
        private readonly string _loginPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "login.json");      // 자동 로그인(토큰/마지막 캐릭터)
        private long _introSeen = -1;                   // 마지막으로 연출을 시작한 입장 시각(같은 입장에 연출을 두 번 하지 않게)
        private int _reconnectsSeen;
        private readonly TextBox _chat = new TextBox();
        private readonly Stopwatch _drawSw = new Stopwatch();
        private bool _mapDrag, _mapMoved; private int _mapDownX, _mapDownY;
        private readonly BgmPlayer _bgm = new BgmPlayer();
        private readonly BgmDirector _bgmDir = new BgmDirector();
        private Forest.ZoneGl _gl;                      // 3D 존 화면: 게임 창에 OpenGL 로 직접 그린다(없으면 예전 GDI+ 2D)
        private readonly Forest.ZoneCamera _zcam = new Forest.ZoneCamera();
        private ServerPanel _servers;                   // 시작 화면의 서버 선택(서버 모드에서만)
        private ServerProbe _probe;

        public GameCanvas(ViewerConfig cfg, StartupLoader loader, bool demoMode)
        {
            _cfg = cfg; _loader = loader; _demoMode = demoMode;
            _view.EnforceZoneLevel = !demoMode;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.Selectable, true);
            DoubleBuffered = true;
            TabStop = true;
            _view.Scale = cfg.PixelsPerUnit; _targetScale = _view.Scale;
            if (cfg.Renderer == "skia")
            {
#if SKIA
                try { _skia = new SkiaFrame(); }
                catch (Exception ex) { Console.Error.WriteLine("Skia 를 시작하지 못해 GDI+ 로 진행합니다: " + ex.Message); }
#else
                Console.Error.WriteLine("--renderer skia 는 앱을 -p:UseSkia=true 로 빌드해야 합니다. GDI+ 로 진행합니다.");
#endif
            }
            _start = new StartScreen(_renderer.Res);
            _view.Settings = ViewSettings.Load(_settingsPath);
            LoadSavedLogin();
            ApplySettings(false);
            _uiData.UseServerData(delegate { return _session; }, delegate { return Now; });          // 가방/재화는 서버가 주는 값으로 채운다
            _uiData.Register(_ui, _view.Settings, delegate { ApplySettings(true); });
            _questTips = new QuestTipQueue(_view.Settings.QuestTipsSeen);
            _uiData.QuestLog.Keys = _view.Settings.Keys;                                     // 도움말의 {Key:동작} 은 지금 키 설정으로 바꾼다
            SessionQuestGuide questGuide = _uiData.QuestGuide as SessionQuestGuide;
            if (questGuide != null) { questGuide.OnGo = GoToQuestSpot; questGuide.OnGoObjective = delegate (uint qid, int oi) { GoObjective(qid, oi); }; }                          // 퀘스트 창의 [가기]
            ServerQuestBackend questBackend = _uiData.QuestBackend as ServerQuestBackend;
            if (questBackend != null)
                questBackend.Notice = delegate (string text, bool good)
                {
                    _ui.Toast(text, good ? UiTheme.Text : UiTheme.Bad);
                    if (_session != null) _session.World.AddLog(Now, good ? 0 : 1, text);
                };
            _ui.Tracker.LineClick = delegate (uint questId)          // 추적창의 줄: 완료할 수 있는 퀘스트는 완료 NPC 에게(도착하면 보상 대화), 진행 중인 퀘스트는 다음 목표 위치로 자동으로 가고, 갈 곳이 없으면 퀘스트 창에서 연다
            {
                if (GoTurnIn(questId) || GoObjective(questId)) return;
                QuestWindow qw = (_ui.Find(QuestWindow.WindowId) ?? _ui.Open(QuestWindow.WindowId)) as QuestWindow;
                if (qw != null) qw.Select(questId);
            };
            _uiData.QuestLog.Changed += delegate { QuestTrackerBuilder.Fill(_ui.Tracker, _uiData.QuestLog); _questSpotsDirty = true; };
            SetupDock();
            _ui.Dock.OnHover = delegate { if (_sfx.Enabled) _sfx.Play(SfxKind.DockHover, 0.5f); };
            _ui.Dock.OnPress = delegate { if (_sfx.Enabled) _sfx.Play(SfxKind.DockPress, 0.6f); };
            _ui.Dock.OnClick = delegate { if (_sfx.Enabled) _sfx.Play(SfxKind.DockClick, 0.7f); };
            _ui.Dock.OnToggle = delegate { if (_sfx.Enabled) _sfx.Play(SfxKind.DockFold, 0.6f); };
            _equipPrompt = new EquipGainPrompt(delegate { return _session; }, _ui);
            _ui.WindowToggled += delegate { if (_sfx.Enabled) _sfx.Play(SfxKind.UiTick, 0.8f); };
            _ui.WindowToggled += delegate (UiWindow w, bool open) { if (open) _uiData.QuestBackend.OpenedWindow(w.Id); };          // 창 열기 퀘스트 목표(서버가 세고, 진행 중인 목표가 없으면 보내지 않는다)
            _chat.Visible = false; _chat.MaxLength = 120; _chat.BorderStyle = BorderStyle.FixedSingle;
            _chat.BackColor = Color.FromArgb(24, 30, 28); _chat.ForeColor = Color.White;
            _chat.Font = new Font(_renderer.Res.FontFamily, 9.5f);
            _chat.KeyDown += ChatKeyDown;
            _chat.LostFocus += delegate { if (_view.ChatActive) CloseChat(); };
            Controls.Add(_chat);
            SetupAccountUi();
        }

        /// <summary>전투 화면 오른쪽 위의 창 열기 단추 줄. 단축키 표시는 키 설정을 따라간다.</summary>
        private int _attNoticeSeen;          // 자동 출석 알림을 어디까지 보였는지
        private bool _attAutoShown;          // 그날 첫 접속의 출석 창을 이미 띄웠는지(실행당 한 번)
        private const int BagDockIndex = 1;          // 창 열기 단추에서 가방의 번호(SetupDock 의 둘째 단추)

        private void SetupDock()
        {
            Func<BindAction, Func<string>> hk = delegate (BindAction a) { return delegate { return KeyBindings.KeyName(_view.Settings.Keys.Get(a)); }; };
            UiDock d = _ui.Dock;
            UiSkin.GlyphOn = GlyphArt.Available;
            UiSkin.ButtonArtOn = ButtonArt.Available;
            UiWindow.Skinned = WindowFrameArt.Available;                        // 창 틀 그림(Assets/ui/window_frame_*.png)이 있으면 모든 창이 그 틀을 쓴다
            d.LabeledCards = true; d.Skinned = false; d.SkinScale = 0.5f;             // 확장형 PC 격자: 고정 3행 그림 대신 동적 금속 판을 사용한다
            d.Collapsible = true; d.Columns = 5; d.HandleHotkey = "`";          // 5칸 확장형 격자. 오른쪽 끝 손잡이나 ` 키로 격자 전체가 오른쪽으로 미끄러져 숨고 나온다
            Func<string, UiIconKind, int, int, Action, Func<bool>, Func<int>, UiDockItem> add = delegate (string label, UiIconKind icon, int row, int accent, Action click, Func<bool> isOpen, Func<int> badge)
            {
                UiDockItem it = d.Add(label, icon, click, null, isOpen, badge); it.Row = row; it.Accent = accent; it.IconId = DockArt.Id; return it;
            };
            Func<string, Action> soon = delegate (string what) { return delegate { _session.World.AddLog(Now, 1, what + " 기능은 준비 중입니다"); }; };
            Func<string, Func<bool>> open = delegate (string id) { return delegate { return _ui.IsOpen(id); }; };
            // 1줄: 영웅 가방 강화 스킬 판다
            add("영웅", UiIconKind.Hero, 0, unchecked((int)0xFFD2A24A), delegate { ToggleHeroTab(HeroWindow.TabGeneral); }, delegate { return HeroTabOpen(HeroWindow.TabGeneral); }, null);
            add("가방", UiIconKind.Bag, 0, unchecked((int)0xFFE8A458), delegate { _ui.Toggle(InventoryWindow.WindowId); }, open(InventoryWindow.WindowId), null);
            add("강화", UiIconKind.Enhance, 0, unchecked((int)0xFFB86CFF), delegate { _ui.Toggle(EnhanceWindow.WindowId); }, open(EnhanceWindow.WindowId), null);
            add("스킬", UiIconKind.Book, 0, unchecked((int)0xFFB985FF), delegate { _ui.Toggle(SkillBookWindow.WindowId); }, open(SkillBookWindow.WindowId), null);
            add("판다", UiIconKind.Pet, 0, unchecked((int)0xFF7FC8A0), delegate { _ui.Toggle(PetWindow.WindowId); }, open(PetWindow.WindowId), null);
            // 2줄: 임무 출석 업적 미션 성장 (업적/미션은 자리만 있다)
            add("임무", UiIconKind.Quest, 1, unchecked((int)0xFFA0E0B0), delegate { _ui.Toggle(QuestWindow.WindowId); }, open(QuestWindow.WindowId), delegate { return _uiData.QuestLog.ReadyCount; });
            add("출석", UiIconKind.Calendar, 1, unchecked((int)0xFF6CC48A), delegate { _ui.Toggle(AttendanceWindow.WindowId); }, open(AttendanceWindow.WindowId), delegate { return _uiData.Attendance.Claimable; });
            add("업적", UiIconKind.Achieve, 1, unchecked((int)0xFFF2B84A), soon("업적"), null, null).Label = "업적 (준비 중)";
            add("미션", UiIconKind.Mission, 1, unchecked((int)0xFF58B8F0), soon("미션"), null, null).Label = "미션 (준비 중)";
            add("성장", UiIconKind.Growth, 1, unchecked((int)0xFFE8C45A), delegate { _ui.Toggle(GrowthWindow.WindowId); }, open(GrowthWindow.WindowId), delegate { return _uiData.Growth.Claimable; });
            // 3줄: 상점 우편 치트(관리자 도구를 켠 때만) 환경설정
            add("상점", UiIconKind.Shop, 2, unchecked((int)0xFFEE6A5E), delegate { _ui.Toggle(ShopWindow.WindowId); }, open(ShopWindow.WindowId), null);
            add("우편", UiIconKind.Mail, 2, unchecked((int)0xFFF4DC96), delegate { _ui.Toggle(MailWindow.WindowId); }, open(MailWindow.WindowId), delegate { return _uiData.Mailbox.Unread; });
            add("랭킹 (준비 중)", UiIconKind.Rank, 2, unchecked((int)0xFFE4BD68), soon("랭킹"), null, null);
            add("환경설정", UiIconKind.Gear, 2, unchecked((int)0xFF9DB6D8), delegate { _ui.Toggle(SettingsWindow.WindowId); }, open(SettingsWindow.WindowId), null);
            if (_cfg.AdminTool) add("치트", UiIconKind.Cheat, 2, unchecked((int)0xFFE06A6A), delegate { _ui.Toggle(AdminWindow.WindowId); }, open(AdminWindow.WindowId), null);
            add("장비", UiIconKind.Equip, 3, unchecked((int)0xFFD2A24A), delegate { ToggleHeroTab(HeroWindow.TabEquip); }, delegate { return HeroTabOpen(HeroWindow.TabEquip); }, null);
            add("전투력", UiIconKind.Power, 3, unchecked((int)0xFFE8C45A), delegate { ToggleHeroTab(HeroWindow.TabPower); }, delegate { return HeroTabOpen(HeroWindow.TabPower); }, null);
            add("월드맵", UiIconKind.Quest, 3, unchecked((int)0xFF86C6C0), delegate { _view.MapOpen = true; _mapDrag = false; if (!d.Collapsed) d.Toggle(); }, delegate { return _view.MapOpen; }, null).IconId = DockArt.WorldMapId;
            add("길드 (준비 중)", UiIconKind.Hero, 3, unchecked((int)0xFFC8A5E8), soon("길드"), null, null).IconId = DockArt.GuildId;
            d.QuickMenu = true;
            _ui.Tracker.HeaderIcon = UiIconKind.Quest;
            _ui.Tracker.HeaderIconId = DockArt.Id;
            LoadDockFavorites();
            d.SetCollapsed(true);
        }

        private string DockFavoritesPath { get { return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_settingsPath), "dock_favorites.txt"); } }
        private static string DockKey(UiDockItem item) { return item.Label.Replace(" (준비 중)", ""); }
        private List<int> DefaultDockOrder()
        {
            var order = new List<int> { 0, 1, 3, 5 };
            for (int i = 0; i < _ui.Dock.Items.Count; i++) if (!order.Contains(i)) order.Add(i);
            return order;
        }
        private void ApplyDockOrder(List<int> order)
        {
            UiDock d = _ui.Dock;
            d.MenuOrder.Clear(); d.MenuOrder.AddRange(order);
            d.QuickIndices.Clear(); d.QuickIndices.AddRange(order.GetRange(0, Math.Min(4, order.Count)));
        }
        private void LoadDockFavorites()
        {
            UiDock d = _ui.Dock;
            var order = new List<int>();
            try {
                if (System.IO.File.Exists(DockFavoritesPath))
                    foreach (string key in System.IO.File.ReadAllLines(DockFavoritesPath))
                        for (int i = 0; i < d.Items.Count; i++)
                            if (DockKey(d.Items[i]) == key && !order.Contains(i)) order.Add(i);
            } catch (Exception) { order.Clear(); }
            foreach (int i in DefaultDockOrder()) if (!order.Contains(i)) order.Add(i);
            ApplyDockOrder(order);
        }
        private void EditDockFavorites()
        {
            UiDock d = _ui.Dock;
            var order = new List<int>(d.MenuOrder);
            using (var dialog = new Form())
            using (var list = new ListBox())
            using (var hint = new Label())
            using (var up = new Button())
            using (var down = new Button())
            using (var pin = new Button())
            using (var apply = new Button())
            using (var reset = new Button())
            using (var cancel = new Button())
            {
                dialog.Text = "메뉴 배치 설정";
                dialog.ClientSize = new Size(420, 520);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MaximizeBox = false; dialog.MinimizeBox = false;
                hint.SetBounds(12, 12, 396, 44);
                hint.Text = "1~4번은 상단 고정 메뉴입니다.\n드래그 또는 이동 버튼으로 순서를 변경하세요.";
                list.SetBounds(12, 60, 396, 360); list.AllowDrop = true;
                Action<int> refresh = delegate(int selected) {
                    list.Items.Clear();
                    for (int i = 0; i < order.Count; i++) list.Items.Add((i+1) + (i < 4 ? " [상단]  " : " [전체]  ") + d.Items[order[i]].Label);
                    if (selected >= 0 && selected < order.Count) list.SelectedIndex = selected;
                };
                Action<int,int> move = delegate(int from, int to) {
                    if (from < 0 || from >= order.Count || to < 0 || to >= order.Count || from == to) return;
                    int item = order[from]; order.RemoveAt(from); order.Insert(to, item); refresh(to);
                };
                refresh(0);
                int dragIndex = -1; Point dragStart = Point.Empty;
                list.MouseDown += delegate(object sender, MouseEventArgs e) { dragIndex = e.Button == MouseButtons.Left ? list.IndexFromPoint(e.Location) : -1; dragStart = e.Location; };
                list.MouseMove += delegate(object sender, MouseEventArgs e) {
                    if (e.Button == MouseButtons.Left && dragIndex >= 0 && (Math.Abs(e.X-dragStart.X)>5 || Math.Abs(e.Y-dragStart.Y)>5)) {
                        int from = dragIndex; dragIndex = -1; list.DoDragDrop(from, DragDropEffects.Move);
                    }
                };
                list.DragOver += delegate(object sender, DragEventArgs e) { e.Effect = e.Data.GetDataPresent(typeof(int)) ? DragDropEffects.Move : DragDropEffects.None; };
                list.DragDrop += delegate(object sender, DragEventArgs e) {
                    if (!e.Data.GetDataPresent(typeof(int))) return;
                    int to = list.IndexFromPoint(list.PointToClient(new Point(e.X,e.Y)));
                    if (to < 0) to = order.Count - 1;
                    move((int)e.Data.GetData(typeof(int)), to);
                };
                up.Text = "앞으로"; up.SetBounds(12, 425, 125, 30); up.Click += delegate { move(list.SelectedIndex, list.SelectedIndex-1); };
                down.Text = "뒤로"; down.SetBounds(147, 425, 125, 30); down.Click += delegate { move(list.SelectedIndex, list.SelectedIndex+1); };
                pin.Text = "상단으로"; pin.SetBounds(282, 425, 126, 30); pin.Click += delegate { move(list.SelectedIndex, 0); };
                apply.Text = "저장"; apply.SetBounds(12, 470, 125, 32);
                reset.Text = "기본값"; reset.SetBounds(147, 470, 125, 32);
                cancel.Text = "취소"; cancel.SetBounds(282, 470, 126, 32); cancel.DialogResult = DialogResult.Cancel;
                apply.Click += delegate {
                    var keys = new List<string>(); foreach (int i in order) keys.Add(DockKey(d.Items[i]));
                    try { System.IO.File.WriteAllLines(DockFavoritesPath, keys.ToArray(), System.Text.Encoding.UTF8); }
                    catch (Exception ex) { MessageBox.Show(dialog, "설정을 저장하지 못했습니다: " + ex.Message); return; }
                    ApplyDockOrder(order); d.SetCollapsed(true); dialog.DialogResult = DialogResult.OK;
                };
                reset.Click += delegate { order = DefaultDockOrder(); refresh(0); };
                dialog.Controls.AddRange(new Control[] { hint, list, up, down, pin, apply, reset, cancel });
                dialog.AcceptButton = apply; dialog.CancelButton = cancel; dialog.ShowDialog(this);
            }
            Focus(); Invalidate();
        }

        public long Now { get { return _clock.ElapsedMilliseconds + 1000; } }
        public ViewerSession Session { get { return _session; } }

        private bool _logoutRequested;

        public void StartSession() { StartSession(float.NaN, float.NaN); }

        /// <summary>arrivalX/Y 가 숫자이면 데모 영웅을 그 지점에서 시작한다(존 관문을 넘어온 경우).</summary>
        public void StartSession(float arrivalX, float arrivalY)
        {
            ViewerSession prev = _session;
            if (prev != null) { prev.Leave(); prev.Dispose(); }
            _session = new ViewerSession(_cfg, _data);
            _uiData.SyncData(_data);
            if (!_demoMode && !_logoutRequested) _session.AdoptLogin(prev);          // 계정 로그인 중이면 존을 바꿔도 다시 로그인하지 않는다(로그아웃이면 이어받지 않는다)
            if (_logoutRequested) _session.SuppressAutoLogin();
            if (!_demoMode) { HookLoginPersistence(_session); SeedSavedLogin(_session); }
            _pilot = new AutoPilot(_session);
            _rush = new BossRush(_session); _view.Rush = _rush;
            _npcGuide = new NpcGuide(); _view.NpcGuide = _npcGuide; _npcResumeAuto = false;
            _autoPotion = new AutoPotion(_session);
            _picker = new ItemPicker(_session);
            _demo = null;
            _view.SelectedId = 0;
            _sfxSeen.Clear(); _sfxPrimed = false;
            _session.AutoReconnect = !_demoMode;            // 서버에 붙는 실행만 끊겼을 때 자동으로 다시 접속한다
            _introSeen = -1; _reconnectsSeen = 0; _view.IntroStartMs = -1; _view.MapOpen = false; _view.ChatActive = false; _chat.Visible = false;
            if (_demoMode)
            {
                _demo = new DemoDirector(_session);
                if (!float.IsNaN(arrivalX)) _demo.SetArrival(arrivalX, arrivalY);
                _demo.Start(Now);
            }
            else _session.Start(Now);
            if (_cfg.Auto) _pilot.SetAuto(true);
            _follow = true;
        }

        // ------------------------------------------------------------------ 시작 화면 (로딩바 -> 영웅 선택 -> 시작)

        private void TickStart()
        {
            if (_phase == Phase.Loading)
            {
                // 진행률: 데이터/에셋 읽기가 앞 60%, 그 뒤 UI 스레드에서 해야 하는 준비 두 단계(3D 숲/영웅 GL 초기화, 화면 데우기)가 각 20%.
                // 준비 단계는 UI 스레드를 잠깐 막으므로, 단계 이름을 먼저 화면에 그려 로딩바가 보인 다음에 실행한다.
                bool loadedOk = _loader.Done && _loader.Error == null && _loader.Data != null;
                float target = !_loader.Done ? Math.Min(0.99f, _loader.Progress) * 0.6f : (loadedOk ? 0.6f + 0.2f * _warmStep : 1f);
                _loadShown += (target - _loadShown) * 0.3f;
                if (target - _loadShown < 0.003f) _loadShown = target;
                if (_loader.Done)
                {
                    if (!loadedOk || _warmStep >= 2) { if (_loadShown >= 1f || !loadedOk) FinishLoading(); }
                    else if (!_warmBusy && _loadShown >= target - 0.06f) RunWarmStep();       // 막대가 거의 다 찼으면 다음 단계(막대가 끝까지 차기를 기다리지 않는다)
                }
            }
            else if (_phase == Phase.Select)
            {
                if (!_prewarmed) PrewarmScene();
                if (_probe != null) _probe.Tick(_clock.ElapsedMilliseconds);
                ApplyBgm();
                _bgm.Update();
            }
            Invalidate();
        }

        private bool _prewarmed;
        private int _warmStep;                  // 로딩 뒤 준비 단계: 0 3D 초기화 전, 1 화면 데우기 전, 2 끝
        private bool _warmBusy;
        private string _warmLabel = "";

        /// <summary>로딩 뒤 준비 한 단계를 실행한다. 단계 이름이 보이도록 먼저 한 번 그린 뒤(Refresh) 막히는 일을 한다.</summary>
        private void RunWarmStep()
        {
            _warmBusy = true;
            try
            {
                _data = _loader.Data;
                if (_warmStep == 0)
                {
                    _warmLabel = "3D 화면 준비"; Refresh();
                    RenderDiagnostic("Forest warm begin");
                    Forest.ForestBackdrop.Warm(3000);
                    RenderDiagnostic("Forest warm end; Monster warm begin");
                    Forest.MonsterGl.Warm();
                    RenderDiagnostic("Monster warm end");
                }
                else
                {
                    _warmLabel = "화면 준비"; Refresh();
                    if (!_prewarmed) PrewarmScene();
                }
            }
            catch (Exception ex) { RenderDiagnostic("Warm failed", ex); Console.Error.WriteLine("warm: " + ex.Message); }
            finally { ++_warmStep; _warmBusy = false; }
        }

        /// <summary>영웅 선택 화면에 처음 들어왔을 때 한 번: 버려 둘 데모 장면을 화면 밖에 몇 프레임 그려
        /// JIT 와 첫 스프라이트 읽기, 글자/펜/붓 캐시를 미리 데운다(실제 첫 프레임이 수백 ms 걸리던 것을 선택 화면 뒤로 옮긴다).</summary>
        private void PrewarmScene()
        {
            _prewarmed = true;
            try
            {
                ViewerConfig wc = new ViewerConfig(); wc.DataDir = _cfg.DataDir; wc.HeroId = _cfg.HeroId; wc.ZoneId = _cfg.ZoneId;
                using (ViewerSession s = new ViewerSession(wc, _data))
                {
                    DemoDirector demo = new DemoDirector(s);
                    long now = 100000; demo.Start(now);
                    for (int i = 0; i < 30; ++i) { now += 16; s.Update(now); demo.Update(now); }
                    AutoPilot pilot = new AutoPilot(s);
                    ViewState v = new ViewState(); v.Width = Math.Max(320, Math.Min(1280, _view.Width)); v.Height = Math.Max(200, Math.Min(720, _view.Height)); v.Scale = _view.Scale;
                    Entity me = s.World.Self;
                    if (me != null) { v.CamX = me.X; v.CamY = me.Y; }
                    using (Bitmap bmp = new Bitmap(v.Width, v.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    using (GdiGfx g = GdiGfx.FromImage(bmp))
                        for (int k = 0; k < 3; ++k) _renderer.Draw(g, s, pilot, v, s.World.RenderTime(now + k * 16));
                }
            }
            catch (Exception ex) { Console.Error.WriteLine("prewarm: " + ex.Message); }
        }

        /// <summary>읽기가 끝났을 때: 오류 처리 후 영웅 선택 화면으로(선택을 건너뛰는 옵션이면 바로 시작).</summary>
        private void FinishLoading()
        {
            _phase = Phase.Failed;                  // 아래 대화상자가 떠 있는 동안 타이머가 다시 들어오지 못하게
            if (_loader.Error != null || _loader.Data == null)
            {
                MessageBox.Show("시작 중 오류가 났습니다.\r\n\r\n" + (_loader.Error != null ? _loader.Error.Message : "GameData 를 읽지 못했습니다"), "GameViewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                CloseForm(); return;
            }
            _data = _loader.Data;
            List<string> assetWarn = _loader.AssetWarnings;
            foreach (string w in assetWarn) Console.Error.WriteLine("assets: " + w);
            if (assetWarn.Count > 0)
            {
                int shown = Math.Min(assetWarn.Count, 8);
                string msg = string.Join("\r\n", assetWarn.GetRange(0, shown).ToArray()) + (assetWarn.Count > shown ? "\r\n... 외 " + (assetWarn.Count - shown) + "건" : "");
                MessageBox.Show("이미지 에셋을 읽는 중 문제가 있습니다 (해당 이미지는 코드로 그린 기본 그림으로 대체됩니다).\r\n\r\n" + msg, "GameViewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (_data.Warnings.Count > 0 && _data.Heroes.Count == 0)
            {
                DialogResult r = MessageBox.Show("GameData 를 읽지 못했습니다 (이름/사거리/스킬 정보 없이 실행됩니다).\r\n\r\n폴더: " + _loader.DataDir + "\r\n" + string.Join("\r\n", _data.Warnings.ToArray()) + "\r\n\r\n계속할까요?",
                    "GameViewer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) { CloseForm(); return; }
            }
            List<uint> ids = _data.HeroIds();
            _selIndex = Math.Max(0, ids.IndexOf(_cfg.HeroId));
            SetupServers();
            if ((_cfg.UseAccount && !_demoMode) || _cfg.SkipHeroSelect || ids.Count == 0) BeginGame();       // 계정 모드: 영웅은 캐릭터가 정하고 존은 서버 설정이라 시작 화면의 선택이 필요 없다
            else { _phase = Phase.Select; ApplyBgm(); }
        }

        private void CloseForm() { Form f = FindForm(); if (f != null) f.BeginInvoke(new MethodInvoker(f.Close)); }

        /// <summary>시작 화면을 마치고 게임(접속 또는 데모)을 시작한다.</summary>
        private void BeginGame()
        {
            _phase = Phase.Playing; Cursor = Cursors.Default; _start.EndHeroDrag();
            if (!(_cfg.UseAccount && !_demoMode)) TryEnableGl();            // 계정 모드는 존에 들어갈 때 연다(TickCore). 로그인/캐릭터 선택은 시작 화면 배경 위에 그린다
            _hoverCard = -1; _start.HoverServer = -1; _start.HoverSkillCard = -1;
            if (_probe != null) _probe.Stop();
            StartSession();
        }

        /// <summary>시작 화면에서 고른 영웅으로 시작한다.</summary>
        private void StartWithSelected()
        {
            if (_zoneLoad != null) return;
            List<uint> ids = _data.HeroIds();
            if (ids.Count > 0) _cfg.HeroId = ids[Math.Max(0, Math.Min(ids.Count - 1, _selIndex))];
            BeginGame();
        }

        private void DrawStart(IGfx g)
        {
            DrawStartCore(g);
        }

        /// <summary>계정 모드에서 첫 입장 전(또는 캐릭터 선택으로 돌아온 뒤)인가. 이때는 월드/HUD 대신 시작 화면 배경 위에 계정 화면을 그린다.</summary>
        private bool AccountBackdrop
        {
            get { return _phase == Phase.Playing && !_demoMode && _session != null && _session.AccountMode && (_session.AccountUi || !_session.EverInZone); }
        }

        /// <summary>시작 화면 배경 + (로그인/캐릭터 선택 | 접속/입장 진행 안내).</summary>
        private void DrawAccountFrame(IGfx g)
        {
            _start.DrawAccountBackdrop(g, _view.Width, _view.Height);
            if (_session.AccountUi) _acct.Draw(g, _session, _data, _view.Width, _view.Height, Now);
            else _renderer.DrawConnectionOverlay(g, _session, _view, Now);
        }

        private void DrawStartCore(IGfx g)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if (_zoneLoad != null) { _start.DrawLoading(g, _view.Width, _view.Height, 0f, _zoneDiscard ? "취소 처리 중" : "존 데이터 로딩 중 (ESC 취소)", Now); return; }
            if (_phase == Phase.Select)
            {
                string target = _demoMode ? "데모 모드 - 서버 없이 로컬 시뮬레이션" : "서버 " + _cfg.Host + ":" + _cfg.Port + "   존 " + _cfg.ZoneId;
                _start.Keys = _view.Settings.Keys;
                _start.DrawSelect(g, _view.Width, _view.Height, _data, _selIndex, _hoverCard, target, Now, _cfg.ZoneId);
            }
            else _start.DrawLoading(g, _view.Width, _view.Height, _loadShown, _phase == Phase.Loading ? (_loader.Done ? _warmLabel : _loader.Label) : "", Now);
        }

        private void StartMouseDown(MouseEventArgs e)
        {
            if (_phase != Phase.Select || e.Button != MouseButtons.Left) return;
            int n = _data.HeroIds().Count;
            if (StartScreen.StartRect(_view.Width, _view.Height).Contains(e.X, e.Y)) { StartWithSelected(); return; }
            if (StartScreen.HeroViewHit(_view.Width, _view.Height, e.X, e.Y)) { _start.BeginHeroDrag(e.X); Capture = true; return; }          // 왼쪽 영웅: 끌어서 회전
            int zi = StartScreen.ZoneAt(_view.Width, _view.Height, e.X, e.Y);
            if (zi >= 0) { SelectZone(ZoneTheme.Zones[zi]); return; }
            if (_servers != null)
            {
                int si = StartScreen.ServerAt(_view.Width, _view.Height, _servers.List.Count, e.X, e.Y);
                if (si >= 0) { SelectServer(si); return; }
            }
            int c = StartScreen.CardAt(_view.Width, _view.Height, n, e.X, e.Y);
            if (c < 0) return;
            _selIndex = c;
            if (e.Clicks >= 2) StartWithSelected();
        }

        private void StartMouseMove(MouseEventArgs e)
        {
            if (_phase != Phase.Select) return;
            if ((e.Button & MouseButtons.Left) != 0 && (_start.HeroDragging || StartScreen.HeroViewHit(_view.Width, _view.Height, e.X, e.Y)))
            {
                if (!_start.HeroDragging) { _start.BeginHeroDrag(e.X); Capture = true; }        // 누른 이벤트를 놓쳐도 왼쪽 띠에서 끌면 바로 돈다
                _start.HeroDrag(e.X); return;
            }
            if (_start.HeroDragging) { _start.EndHeroDrag(); Capture = false; }
            Cursor = StartScreen.HeroViewHit(_view.Width, _view.Height, e.X, e.Y) ? Cursors.SizeWE : Cursors.Default;
            int n = _data.HeroIds().Count;
            int zi = StartScreen.ZoneAt(_view.Width, _view.Height, e.X, e.Y);
            _hoverCard = StartScreen.StartRect(_view.Width, _view.Height).Contains(e.X, e.Y) ? -2 : (zi >= 0 ? -3 - zi : StartScreen.CardAt(_view.Width, _view.Height, n, e.X, e.Y));
            _start.HoverServer = _servers != null ? StartScreen.ServerAt(_view.Width, _view.Height, _servers.List.Count, e.X, e.Y) : -1;
            int hc, hk;
            if (StartScreen.SkillIconAt(_view.Width, _view.Height, _data, e.X, e.Y, out hc, out hk)) { _start.HoverSkillCard = hc; _start.HoverSkill = hk; }
            else { _start.HoverSkillCard = -1; _start.HoverSkill = -1; }
        }

        // ------------------------------------------------------------------ 서버 선택 (시작 화면)

        /// <summary>서버 모드에서만 서버 목록을 만들고 각 서버의 접속 상태를 재기 시작한다. 처음 고르는 서버: 명령행으로 준 주소 > 마지막으로 고른 서버 > 설정의 Host:Port.</summary>
        private void SetupServers()
        {
            if (_demoMode) { _servers = null; _start.Servers = null; return; }
            ServerPanel sp = new ServerPanel();
            sp.List = _cfg.ServerEntries();
            int sel = -1;
            if (!_cfg.HostPortExplicit && _view.Settings.LastServer.Length > 0)
                for (int i = 0; i < sp.List.Count; ++i) if (sp.List[i].Name == _view.Settings.LastServer) sel = i;
            if (sel < 0) for (int i = 0; i < sp.List.Count; ++i) if (sp.List[i].Host == _cfg.Host && sp.List[i].Port == _cfg.Port) sel = i;
            sp.Selected = Math.Max(0, sel);
            _cfg.Host = sp.List[sp.Selected].Host; _cfg.Port = sp.List[sp.Selected].Port;
            _probe = new ServerProbe(sp.List);
            sp.Probe = _probe;
            _servers = sp; _start.Servers = sp;
        }

        private void SelectServer(int i)
        {
            if (_servers == null || i < 0 || i >= _servers.List.Count) return;
            _servers.Selected = i;
            _cfg.Host = _servers.List[i].Host; _cfg.Port = _servers.List[i].Port;
            _view.Settings.LastServer = _servers.List[i].Name;
            ApplySettings(true);
            if (_sfx.Enabled) _sfx.Play(SfxKind.UiTick, 0.6f);
        }

        private void StartKey(KeyEventArgs e)
        {
            if (_phase != Phase.Select) return;
            Keys k = e.KeyCode;
            int n = _data.HeroIds().Count;
            if (n > 0)
            {
                if (k == Keys.Left || k == Keys.Up) _selIndex = (_selIndex + n - 1) % n;
                else if (k == Keys.Right || k == Keys.Down) _selIndex = (_selIndex + 1) % n;
                else if (k >= Keys.D1 && k <= Keys.D9 && k - Keys.D1 < n) _selIndex = k - Keys.D1;
                else if (k >= Keys.NumPad1 && k <= Keys.NumPad9 && k - Keys.NumPad1 < n) _selIndex = k - Keys.NumPad1;
            }
            if (k == Keys.S && _servers != null && _servers.List.Count > 1) { SelectServer((_servers.Selected + 1) % Math.Min(StartScreen.ServerRows(ClientSize.Width, ClientSize.Height), _servers.List.Count)); return; }
            if (k == Keys.Tab || k == Keys.Z)
            {
                int cur = Array.IndexOf(ZoneTheme.Zones, _cfg.ZoneId);
                SelectZone(ZoneTheme.Zones[(cur + 1 + ZoneTheme.Zones.Length) % ZoneTheme.Zones.Length]);
            }
            if (k == Keys.Enter || k == Keys.Return || k == Keys.Space) StartWithSelected();
        }

        /// <summary>시작 화면에서 맵(존)을 바꾼다. 존마다 스폰/장애물이 달라 GameData 를 그 존 기준으로 다시 읽는다.</summary>
        // Only ordinary demo zones use the worker. TestZone mutates global theme state in GameData.Load.
        private Task<GameData> _zoneLoad;
        private CancellationTokenSource _zoneCancel;
        private Action<GameData> _zoneCommit;
        private bool _zoneDiscard;
        private bool _zoneGateLoad;

        private bool QueueZoneLoad(uint zoneId, uint terrain, bool gate, Action<GameData> commit)
        {
            if (!_demoMode || zoneId == ZoneTheme.TestZone) return false;
            if (_zoneLoad != null) return true; // one worker at a time, including cancelled work
            string dir = _loader.DataDir;
            var cts = new CancellationTokenSource();
            var token = cts.Token;
            _zoneCancel = cts;
            _zoneCommit = commit;
            _zoneGateLoad = gate;
            _zoneDiscard = false;
            _rightDown = false; _mapDrag = false; _view.DragSlot = -1;
            _zoneLoad = Task.Run(() => {
                token.ThrowIfCancellationRequested();
                GameData data = GameData.Load(dir, zoneId, terrain);
                token.ThrowIfCancellationRequested();
                if (data.Map == null && System.IO.File.Exists(GameData.MapPath(dir, data.Terrain)))
                    throw new InvalidOperationException("Map data could not be loaded.");
                return data;
            }, token);
            Invalidate();
            return true;
        }

        private void CancelZoneLoad()
        {
            if (_zoneLoad == null) return;
            _zoneDiscard = true;
            _zoneCancel.Cancel();
            if (_zoneGateLoad) _gate.Arrived(Now);
        }

        // Called only on the UI thread. Never wait synchronously for an unfinished task.
        private bool PollZoneLoad()
        {
            var task = _zoneLoad;
            if (task == null) return false;
            if (!task.IsCompleted) return true;
            var commit = _zoneCommit;
            bool discard = _zoneDiscard;
            bool gate = _zoneGateLoad;
            _zoneLoad = null; _zoneCommit = null; _zoneGateLoad = false;
            _zoneCancel.Dispose(); _zoneCancel = null;
            try
            {
                GameData data = task.GetAwaiter().GetResult();
                if (!discard)
                {
                    if (data.Heroes.Count == 0 && _data.Heroes.Count > 0)
                        throw new InvalidOperationException("Hero data could not be loaded.");
                    commit(data);
                }
            }
            catch (Exception ex)
            {
                if (!discard)
                {
                    Console.Error.WriteLine(ex);
                    if (_session != null) _session.World.AddLog(Now, 1, "존 로딩 실패: " + ex.Message);
                    else MessageBox.Show(this, "존 로딩 실패: " + ex.Message);
                }
            }
            finally { if (gate) _gate.Arrived(Now); Invalidate(); }
            return false;
        }

        private void SelectZone(uint zoneId)
        {
            if (zoneId == _cfg.ZoneId) return;
            if (QueueZoneLoad(zoneId, 0, false, d => CommitSelectZone(zoneId, d))) return;
            CommitSelectZone(zoneId, GameData.Load(_loader.DataDir, zoneId));
        }

        private void CommitSelectZone(uint zoneId, GameData d)
        {
            if (d.Heroes.Count == 0 && _data.Heroes.Count > 0) return;      // 읽기 실패: 그대로 둔다
            _cfg.ZoneId = zoneId;
            _data = d;
            ZoneTheme.Current = ZoneTheme.For(zoneId);
        }

        private int _tickErrors; private long _camLastMs;

        /// <summary>한 프레임 진행: 패킷 처리 -> AI -> 카메라. 어느 단계에서 예외가 나도 타이머가 죽지 않게 감싸고,
        /// 첫 오류와 이후 10초(600틱)마다 한 번씩만 로그에 남긴다(그리기 오류 처리와 같은 방식).</summary>
        public void Tick()
        {
            if (_disposingCanvas || IsDisposed) return;
            try { TickCore(); }
            catch (Exception ex)
            {
                ++_tickErrors;
                if (_tickErrors == 1) RenderDiagnostic("Tick failed", ex);
                if (_tickErrors == 1 || _tickErrors % 600 == 0)
                {
                    Console.Error.WriteLine(ex);
                    if (_session != null && _session.World != null) _session.World.AddLog(Now, 2, "틱 오류(" + _tickErrors + "회): " + ex.GetType().Name + " " + ex.Message);
                }
                Invalidate();
            }
        }

        private void TickCore()
        {
            if (PollZoneLoad()) { Invalidate(); return; }
            if (_phase != Phase.Playing) { TickStart(); return; }
            long now = Now;
            _ui.Resize(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), _view.Settings.UiScalePercent, _view.Settings.DockScalePercent, _view.Settings.TrackerScalePercent);
            _ui.Update(now);
            _session.Update(now);
            if (_mapExplorerOpen) return; // keep session transport alive, suspend local gameplay automation
            _equipPrompt.Update();
            SyncAccountUi();
            if (_gl == null && !AccountBackdrop) TryEnableGl();
            if (AccountBackdrop) { ApplyBgm(); _bgm.Update(); }
            if (_session.State != SessionState.InZone && _ui.IsOpen(PetWindow.WindowId)) _ui.Close(PetWindow.WindowId);
            if (_session.State != SessionState.InZone && _ui.IsOpen(SkillBookWindow.WindowId)) _ui.Close(SkillBookWindow.WindowId);       // 연결이 끊기면 스킬 창을 닫는다
            if (_demo != null) _demo.Update(now);
            ApplyServerTerrain(now);
            _pilot.Update(now);
            _autoPotion.Update(_view.Settings, now);
            _picker.Update(_view.Settings, now);
            if (_itemResume && _picker.Target == 0 && !_rush.Active) { _itemResume = false; if (_pilot.Mode == PilotMode.Off) _pilot.SetAuto(true); }
            UpdateNpcWalk(now);
            UpdateQuestKill(now);
            SyncBag(now);
            UpdateBossRush(now);
            UpdateNpcGuide(now);
            PlayEffectSounds(now);
            PlayPickupSound();
            PlayCoinSound();
            UpdateGateTravel(now);
            UpdateIntro();
            _session.World.HitStopScale = _view.Settings.FeedbackScale;
            if (_bgmDir.Update(now, _session.State == SessionState.InZone, ZoneTheme.For(_session.ZoneId), BgmDirector.BossAlive(_session.World))) ApplyBgm();
            _bgm.Update();
            _view.BgmLabel = _view.Settings.BgmGain > 0f && _bgmDir.Playing ? _bgm.Now : null;

            if (_follow || _session.World.Self == null)
            {
                float x, y;
                if (_session.SelfPos(now, out x, out y))
                {
                    // 부드럽게 따라가되 너무 멀어지면 즉시 붙는다 (보정/순간이동 대응)
                    float dx = x - _view.CamX, dy = y - _view.CamY;
                    // 프레임 간격이 들쭉날쭉해도 따라가는 속도가 같도록 시간 기반(16.7ms 당 0.18)
                    float dtf = _camLastMs == 0 ? 16.7f : Math.Min(100f, Math.Max(1f, now - _camLastMs));
                    float k = (dx * dx + dy * dy) > 900f ? 1f : 1f - (float)Math.Pow(1.0 - 0.18, dtf / 16.7);
                    _view.CamX += dx * k; _view.CamY += dy * k;
                }
            }
            _camLastMs = now;
            if (_session.World.Find(_view.SelectedId) == null) _view.SelectedId = 0;
            if (Math.Abs(_view.Scale - _targetScale) > 0.01) _view.Scale += (_targetScale - _view.Scale) * 0.25;     // 부드러운 확대/축소
            else _view.Scale = _targetScale;

            Invalidate();
        }

        private ViewerSession _bagSession;
        private int _bagVersion = -1;

        /// <summary>서버가 알려 준 보유 목록/재화를 가방 창 모델에 맞춘다(바뀐 것이 있을 때만). 가방 단추 위치도 알려 준다.</summary>
        private int _bagFlashSeen;

        private void SyncBag(long now)
        {
            WorldModel w = _session.World;
            if (!ReferenceEquals(_bagSession, _session) || _bagVersion != w.ItemsVersion)
            {
                _bagSession = _session; _bagVersion = w.ItemsVersion;
                _uiData.Bag.SetStep(w.BagStep);                // 열린 칸 수를 먼저 맞춘 뒤 아이템을 채운다
                _uiData.Bag.SyncFrom(w.Items);
            }
            foreach (KeyValuePair<uint, uint> kv in w.Wallet)
                if (_uiData.Wallet.Get(kv.Key) != kv.Value) _uiData.Wallet.Set(kv.Key, kv.Value);
            _uiData.SyncMail();
            _uiData.SyncAttendance();
            _uiData.SyncGrowth();
            if (_uiData.Attendance.NoticeSeq != _attNoticeSeen)
            {
                _attNoticeSeen = _uiData.Attendance.NoticeSeq;
                _session.World.AddLog(now, 1, _uiData.Attendance.Notice); _ui.Toast(_uiData.Attendance.Notice, unchecked((int)0xFFFFE896));
                if (!_attAutoShown) { _attAutoShown = true; _ui.Open(AttendanceWindow.WindowId); }          // 서버가 그날 첫 출석을 해 줬다: 받은 보상을 첫 화면에 보인다
            }
            else if (!_attAutoShown && _session.World.AttendanceKnown && _uiData.Attendance.Events.Count > 0 && _uiData.Attendance.Claimable > 0)
            {
                _attAutoShown = true; _ui.Open(AttendanceWindow.WindowId);          // 서버가 아직 못 해 준 출석이 있으면 창을 열어 마저 받는다(창이 열릴 때 요청한다)
            }
            _uiData.SyncQuest();
            UpdateQuestGuide(now);
            float goalTop = Math.Max(HudRenderer.LeftStackBottom, Math.Max(CombatHud.TargetBottom, CombatHud.PartyBottom)) + 10f;          // 왼쪽 위 막대, 정보 카드, 대상 창 바로 아래
            _ui.Tracker.Visible = !_view.MapOpen;          // 월드맵 위로 추적창이 비쳐 보이지 않게 한다
            goalTop /= _ui.TrackerScale;
            float dTop = goalTop - _ui.Tracker.Top;
            _ui.Tracker.Top = Math.Abs(dTop) < 0.5f ? goalTop : _ui.Tracker.Top + dTop * 0.3f;          // 대상이 생기고 사라질 때 부드럽게 옮긴다
            _ui.Tracker.MaxBottom = Math.Max(0, (_view.Height - 210f) / _ui.TrackerScale);
            _ui.Tracker.Visible = !_view.MapOpen && _ui.Tracker.Top + UiTracker.HeaderH <= _ui.Tracker.MaxBottom;          // 아래쪽 자동 전투 단추·채팅 줄은 피한다
            if (_view.BagFlashSeq != _bagFlashSeen) { _bagFlashSeen = _view.BagFlashSeq; _ui.Dock.Flash(BagDockIndex, now, _view.BagFlashArgb); }          // 아이템이 가방 단추에 닿았다
            if (_ui.Dock.Items.Count > 0)
            {
                UiRect r = (_ui.Dock.QuickMenu ? (!_ui.Dock.QuickIndices.Contains(BagDockIndex) && (_ui.Dock.Collapsed || _ui.Dock.Slide > 0f)) : _ui.Dock.Slide >= 1f) ? _ui.Dock.HandleRect(_ui.DockWidth) : _ui.Dock.RectOf(Math.Min(BagDockIndex, _ui.Dock.Items.Count - 1), _ui.DockWidth);          // 완전히 접히면 가방이 손잡이로 날아든다
                _view.BagTarget = new PointF(r.CenterX * _ui.DockScale, r.CenterY * _ui.DockScale);
                _view.DockLeft = _ui.Dock.LeftEdge(_ui.DockWidth) * _ui.DockScale;          // 접기/펴기와 상관없이 펴진 줄의 왼쪽 끝(재화 줄이 흔들리지 않는다)
            }
        }

        /// <summary>재화를 얻으면 코인 소리를 낸다(500 이상을 한 번에 얻으면 더 풍성한 소리).</summary>
        private void PlayCoinSound()
        {
            uint gained;
            if (!_session.World.TakeCoinSound(out gained) || !_sfx.Enabled) return;
            _sfx.Play(gained >= 500 ? SfxKind.CoinBig : SfxKind.CoinGain, 0.85f);
        }

        /// <summary>아이템을 얻으면 등급에 따라 다른 획득음을 낸다(한 틱에 여러 개를 얻으면 가장 높은 등급 하나만).</summary>
        private void PlayPickupSound()
        {
            int grade;
            if (!_session.World.TakePickupSound(out grade) || !_sfx.Enabled) return;
            _sfx.Play(grade >= 3 ? SfxKind.PickupEpic : (grade == 2 ? SfxKind.PickupRare : (grade == 1 ? SfxKind.PickupGood : SfxKind.PickupCommon)), 0.9f);
        }

        /// <summary>이번 틱에 새로 생긴 연출마다 규칙(SfxRules)에 따라 효과음을 낸다. 접속 직후 이미 있던 연출은 소리 없이 넘긴다.</summary>
        private void PlayEffectSounds(long now)
        {
            WorldModel w = _session.World;
            float sx = 0, sy = 0;
            bool hasSelf = _session.SelfPos(now, out sx, out sy);
            if (!hasSelf) { sx = _view.CamX; sy = _view.CamY; }
            foreach (ViewEffect fx in w.Effects)
            {
                if (!_sfxSeen.Add(fx) || !_sfxPrimed || !_sfx.Enabled) continue;
                SfxKind kind; float gain;
                if (SfxRules.TryMap(fx, w, sx, sy, out kind, out gain)) _sfx.Play(kind, gain);
            }
            _sfxPrimed = true;
            // 저체력 심장 박동: 체력이 낮을수록 빨라진다. 죽었거나 안전하면 멈춘다.
            Entity me = w.Self;
            bool alive = me != null && !me.Dead && _session.State == SessionState.InZone;
            if (_heart.Tick(now, alive ? Tension.Level(me.Hp, me.MaxHp) : 0f, alive) && _sfx.Enabled)
                _sfx.Play(SfxKind.Heartbeat, 0.4f + 0.6f * Tension.Level(me.Hp, me.MaxHp));
            if (_sfxSeen.Count > 512)           // 지난 연출 참조가 쌓이지 않게 현재 것만 남긴다
            {
                _sfxSeen.Clear();
                foreach (ViewEffect fx in w.Effects) _sfxSeen.Add(fx);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_disposingCanvas || IsDisposed) return;
            if (!_firstPaintLogged) { _firstPaintLogged = true; RenderDiagnostic("First OnPaint; config=" + GameViewer.Core.Config.EngineConfig.ConfigPath + "; Enable3D=" + GameViewer.Core.Config.EngineConfig.Current.Graphics.Enable3D); }
            _view.Width = Math.Max(1, ClientSize.Width);
            _view.Height = Math.Max(1, ClientSize.Height);
            // 화면 밖 비트맵에 한 프레임을 다 그린 뒤 한 번에 복사한다. 컨트롤의 Graphics 는 프레임 사이에 상태(클리핑/변환)가
            // 남을 수 있어서(특히 Mono/GDI+ 구현 차이) 렌더러가 그 영향을 받지 않게 하고, 깜빡임도 없앤다.
            if (_frame == null || _frame.Width != _view.Width || _frame.Height != _view.Height)
            {
                if (_frame != null) _frame.Dispose();
                _frame = new Bitmap(_view.Width, _view.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            if (_phase != Phase.Playing || AccountBackdrop)
            {
                try { using (GdiGfx g = GdiGfx.FromImage(_frame)) { if (_phase != Phase.Playing) DrawStart(g); else DrawAccountFrame(g); } }
                catch (Exception ex) { if (!_paintFailed) { _paintFailed = true; RenderDiagnostic("Start/account paint failed", ex); Console.Error.WriteLine(ex); } e.Graphics.Clear(Color.Black); e.Graphics.DrawString("Start render failed. See GameViewer/Logs/render-diagnostic.log", SystemFonts.DefaultFont, Brushes.White, 12, 12); return; }
                _view.Cam3D = null;
                if (!PresentGl(false)) e.Graphics.DrawImageUnscaled(_frame, 0, 0);
                return;
            }
            long perfStart = Stopwatch.GetTimestamp();
            long perfAllocStart = GC.GetAllocatedBytesForCurrentThread();
            bool perfOk = false;
            try
            {
                _drawSw.Restart();
                _view.Cam3D = _gl != null && !MapZone ? _zcam : null;          // 맵 파일 존은 2D 로 그린다
#if SKIA
                if (_skia != null)
                {
                    DrawPlayingFrame(_skia.Begin(_view.Width, _view.Height));
                    _skia.CopyTo(_frame);
                }
                else
#endif
                using (GdiGfx g = GdiGfx.FromImage(_frame)) DrawPlayingFrame(g);
                _view.FrameMs = _view.FrameMs * 0.9 + _drawSw.Elapsed.TotalMilliseconds * 0.1;
                perfOk = true;
            }
            catch (Exception ex)
            {
#if SKIA
                if (_skia != null)      // Skia 로 그리다 실패하면(네이티브 라이브러리 문제 등) 이 실행은 GDI+ 로 계속한다
                {
                    _skia.Dispose(); _skia = null;
                    _session.World.AddLog(Now, 2, "Skia 그리기 오류, GDI+ 로 전환합니다: " + ex.Message); Console.Error.WriteLine(ex);
                    e.Graphics.DrawImageUnscaled(_frame, 0, 0);
                    return;
                }
#endif
                // 그리는 중 예외가 나도 창이 멈추거나 빈 화면으로 굳지 않도록 한 번만 로그에 남기고 계속 진행한다
                if (!_paintFailed) { _paintFailed = true; RenderDiagnostic("World paint failed", ex); _session.World.AddLog(Now, 2, "그리기 오류: " + ex.Message); Console.Error.WriteLine(ex); }
            }
            long presentStart = Stopwatch.GetTimestamp();
            if (!PresentGl(true, MapZone)) e.Graphics.DrawImageUnscaled(_frame, 0, 0);
            long perfEnd = Stopwatch.GetTimestamp();
            if (perfOk) SamplePaint((perfEnd-perfStart)*1000.0/Stopwatch.Frequency,
                (perfEnd-presentStart)*1000.0/Stopwatch.Frequency, GC.GetAllocatedBytesForCurrentThread()-perfAllocStart);
            else _perfStarted = false;
        }
        /// <summary>지금 존이 맵 파일(.map.json)로 그려지는가(3D 지면 대신 2D 프레임을 그대로 보여 준다).</summary>
        private bool MapZone { get { return _session != null && _session.Data != null && _session.Data.Map != null; } }
        private Bitmap _frame;
        private bool _paintFailed;
        private static void RenderDiagnostic(string stage, Exception ex = null)
        {
            try
            {
                string dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "GameViewer", "Logs");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "render-diagnostic.log"),
                    DateTime.Now.ToString("O") + " " + stage + (ex == null ? "" : " " + ex.ToString()) + System.Environment.NewLine);
            }
            catch { }
        }
        private bool _firstPaintLogged;

#if SKIA
        private SkiaFrame _skia;            // --renderer skia 일 때만 만든다
#endif

        /// <summary>한 프레임(월드 -> 새 UI 창 -> 관문 페이드)을 g 에 그린다. GDI+ 와 Skia 가 같은 순서를 쓴다.</summary>
        private void DrawPlayingFrame(IGfx g)
        {
            _renderer.Draw(g, _session, _pilot, _view, _session.World.RenderTime(Now));
            if (_session.AccountUi && !_demoMode) _acct.Draw(g, _session, _data, _view.Width, _view.Height, Now);
            _ui.Resize(_view.Width, _view.Height, _view.Settings.UiScalePercent, _view.Settings.DockScalePercent, _view.Settings.TrackerScalePercent);
            if (!UiViaGl)           // GL 로 직접 그리는 중이면 PresentGl 이 UI 를 그린다
            {
                _uic.Begin(g);
                try { _ui.Draw(_uic); } finally { _uic.End(); }
            }
            DrawGateFade(g);
            if (_zoneLoad != null) _start.DrawLoading(g, _view.Width, _view.Height, 0f, _zoneDiscard ? "취소 처리 중" : "존 데이터 로딩 중 (ESC 취소)", Now);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { /* 전체를 직접 그린다 */ }

        // ------------------------------------------------------------------ 마우스

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (_zoneLoad != null) return;
            if (_phase != Phase.Playing) { StartMouseDown(e); return; }
            if (_session.AccountUi && !_demoMode) { AccountMouseDown(e); return; }
            UpdateMouse(e.X, e.Y);
            if (e.Button == MouseButtons.Right && _ui.Dock.QuickMenu && _ui.Dock.HandleAt(e.X / _ui.DockScale, e.Y / _ui.DockScale, _ui.DockWidth) && !_view.MapOpen && !_view.HeroSelectOpen && !_view.ZoneSelectOpen && !_ui.IsOverWindow(e.X, e.Y))
            {
                bool modal = false; foreach (UiWindow w in _ui.Windows) if (w.Modal) modal = true;
                if (!modal) { EditDockFavorites(); return; }
            }
            if (e.Button == MouseButtons.Left && _ui.Dock.QuickMenu && !_ui.Dock.Collapsed && !_ui.Dock.QuickContains(e.X / _ui.DockScale, e.Y / _ui.DockScale, _ui.DockWidth)) _ui.Dock.Toggle();
            long now = Now;
            if (e.Button == MouseButtons.Left && _npcGuide.Npc != null && NpcGuideHud.Rect(_view).Contains(e.X, e.Y)) { GoToGuideNpc(now); return; }      // 안내 배너를 누르면 NPC 에게 간다
            if (e.Button == MouseButtons.Left && RushHud.TeleportShown(_session, _rush) && (RushHud.TeleportRect(_session, _view, Now).Contains(e.X, e.Y) || HudRenderer.CapsuleSlotRect(_view, _session).Contains(e.X, e.Y))) { TeleportScroll.Request(_session, _rush); return; }      // 순간이동 단추: 유저가 누를 때만 요청한다(이동을 멈추지 않고, 도착하면 이동이 스스로 끝난다)
            if (e.Button == MouseButtons.Left && !_view.MapOpen && HudRenderer.CapsuleSlotRect(_view, _session).Contains(e.X, e.Y))      // 이동 중이 아닐 때 캡슐 칸: 목적지를 먼저 고르게 안내한다
            {
                _session.World.AddLog(now, _session.World.ItemCount(TeleportScroll.ItemId) == 0 ? 1 : 0, _session.World.ItemCount(TeleportScroll.ItemId) == 0 ? "순간이동 캡슐이 없습니다" : "NPC나 보스 위치를 눌러 이동하는 중에 캡슐 칸을 누르세요");
                return;
            }
            if (e.Button == MouseButtons.Left && !_view.MapOpen)          // 물약 칸: 자동 사용이 꺼져 있으면 눌러서 바로 쓴다(자동이면 아무 일도 없다)
            {
                int pk = PotionSlotAt(e.X, e.Y);
                if (pk >= 0) { if (!HudRenderer.PotionAuto(_view, pk)) UsePotion(pk == 0, now); return; }
            }
            _questKillId = 0;                                                            // 직접 조작하면 처치 목표 이동은 그만둔다
            bool itemCarry = _itemResume; _itemResume = false;
            _clickResume = _rush.Active && _rush.ResumeAuto;                           // 이동 단계('대기')에서 땅을 다시 찍으면 새 지점으로 이어 간다
            if (_rush.Active) CancelBossRush(now);                                      // 돌진 중 마우스 클릭은 돌진을 멈춘다
            if (_ui.PointerDown(e.X, e.Y, UiBtn(e.Button))) return;
            if (e.Button == MouseButtons.Left && _ui.Dock.QuickContains(e.X / _ui.DockScale, e.Y / _ui.DockScale, _ui.DockWidth)) return;
            if (e.Button == MouseButtons.Left && !_view.MapOpen)          // 정보 카드/대상 창의 닫기 단추
            {
                if (HudRenderer.InfoCloseRect.Contains(e.X, e.Y)) { _view.ShowInfo = false; return; }
                if (CombatHud.TargetCloseRect.Contains(e.X, e.Y)) { _view.SelectedId = 0; return; }
            }
            UiNumberField.BlurAll();                                                    // UI 가 받지 않은 클릭(게임 화면): 숫자 칸 입력을 끝낸다
            if (_view.MapOpen)
            {
                if (e.Button == MouseButtons.Left && WindowsHud.MapCloseRect(_view).Contains(e.X, e.Y)) { _view.MapOpen = false; _mapDrag = false; return; }      // 닫기 단추
                if (e.Button == MouseButtons.Left) { _mapDrag = true; _mapMoved = false; _mapDownX = e.X; _mapDownY = e.Y; }
                return;
            }
            if (e.Button == MouseButtons.Left && _view.LogMode == 1 && ClickLogTab(e.X, e.Y)) return;
            if (_view.HeroSelectOpen)
            {
                if (e.Button == MouseButtons.Left && !ClickHeroSelect(e.X, e.Y)) _view.HeroSelectOpen = false;
                return;
            }
            if (_view.ZoneSelectOpen)
            {
                if (e.Button == MouseButtons.Left && !ClickZoneSelect(e.X, e.Y)) _view.ZoneSelectOpen = false;
                return;
            }
            if (_view.ShowHelp && e.Button == MouseButtons.Left)                                  // 도움말 카드: X 단추나 카드 밖을 누르면 닫고, 카드 안은 눌러도 게임으로 새지 않는다
            {
                if (_view.HelpClose.Contains(e.X, e.Y) || !_view.HelpCard.Contains(e.X, e.Y)) _view.ShowHelp = false;
                return;
            }
            if (e.Button == MouseButtons.Left && _view.HelpChip.Contains(e.X, e.Y)) { _view.ShowHelp = !_view.ShowHelp; return; }      // 오른쪽 위 F1 칩 = 도움말 토글
            if (e.Button == MouseButtons.Left && ClickAutoButton(e.X, e.Y)) return;
            if (e.Button == MouseButtons.Left && ClickMiniMap(e.X, e.Y, now)) return;
            if (e.Button == MouseButtons.Left && _session.State == SessionState.InZone && HudRenderer.CombatPowerRect().Contains(e.X, e.Y)) { ToggleHeroTab(HeroWindow.TabPower); return; }      // 전투력 알약 = 전투력 창(출처별/항목별/강해지는 길)
            if (e.Button == MouseButtons.Left) { int ss = SkillSlotAt(e.X, e.Y); if (ss > 0) { if (CanDragSlot(ss)) _view.DragSlot = ss; else if (_session.World.SkillBookKnown && _session.MySkills[ss - 1] == 0 && ss > ViewerSession.FixedSlots && _session.SlotLockLevel(ss) == 0) _ui.Open(SkillBookWindow.WindowId); return; } }
            _npcWalkId = 0;                                                              // 다른 곳을 누르면 NPC 에게 가던 걸음을 접는다
            if (e.Button == MouseButtons.Left && PickEntity(e.X, e.Y, now) == null)
            {
                NpcRow np = PickNpc(e.X, e.Y);
                if (np != null) { TalkToNpc(np, now); return; }
            }
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                Entity hit = PickEntity(e.X, e.Y, now);
                if (hit != null && hit.Id != _session.World.SelfId)
                {
                    _view.SelectedId = hit.Id;
                    if (hit.IsMonster && !hit.Dead) { _picker.Cancel(); _pilot.ChaseTarget(hit.Id, _pilot.Mode == PilotMode.Auto || (_pilot.Mode == PilotMode.Chase && _pilot.ResumeAuto) || itemCarry || _clickResume); }          // 자동 전투 중에 고른 몬스터와 싸운 뒤에는 자동 전투로 돌아간다
                    else if (hit.IsItem)
                    {
                        _itemResume = _pilot.Mode == PilotMode.Auto || (_pilot.Mode == PilotMode.Chase && _pilot.ResumeAuto) || itemCarry || _clickResume;
                        _pilot.SetAuto(false); _rush.Cancel(); _picker.Request(hit.Id, now);
                    }          // 아이템을 누르면 걸어가서 줍는다
                }
                else
                {
                    _picker.Cancel();
                    if (e.Button == MouseButtons.Left) _view.SelectedId = 0;
                    if (_pilot.Mode == PilotMode.Auto || _clickResume) GoToPoint(_view.MouseWorldX, _view.MouseWorldY, null, now);      // 자동 전투 중이었으면 도착 후 이어 간다(꺼지지 않는다)
                    else { _pilot.SetAuto(false); _rush.Cancel(); _session.MoveTo(_view.MouseWorldX, _view.MouseWorldY, now, true); }
                }
                if (e.Button == MouseButtons.Right && !_rush.Active) _rightDown = true;
            }
            base.OnMouseDown(e);
        }

        /// <summary>미니맵을 클릭하면 그 위치로 이동한다 (자동 전투는 끈다).</summary>
        private bool ClickMiniMap(int sx, int sy, long now)
        {
            RectangleF r = HudRenderer.MiniMapRect(_data, _view);
            RectangleF panel = HudRenderer.MiniMapPanelRect(r);
            if (MapButton.Hit(panel.X, panel.Y, sx, sy)) { _view.MapOpen = true; _mapDrag = false; if (!_ui.Dock.Collapsed) _ui.Dock.Toggle(); return true; }          // 미니맵 모서리의 월드맵 단추(열면 창 버튼 줄은 접힌다. 월드맵을 닫아도 접힌 채 두고, 펴는 건 손잡이/` 키)
            if (!r.Contains(sx, sy)) return panel.Contains(sx, sy);
            if (r.Width <= 0f || r.Height <= 0f) return true;
            float kx = r.Width / (_data.WorldMaxX - _data.WorldMinX), ky = r.Height / (_data.WorldMaxY - _data.WorldMinY);
            ZoneGate mg = ZoneGates.AtScreen(_data.Gates, _data.WorldMinX, _data.WorldMinY, _data.WorldMaxX, _data.WorldMaxY, delegate (float wx0) { return r.X + (wx0 - _data.WorldMinX) * kx; }, delegate (float wy0) { return r.Y + (wy0 - _data.WorldMinY) * ky; }, sx, sy, 7f, 16f);
            if (mg != null) { GoToGate(mg, now); return true; }          // 미니맵의 차원의 문: 그 문의 문지기에게 간다
            float wx = _data.WorldMinX + (sx - r.X) / r.Width * (_data.WorldMaxX - _data.WorldMinX);
            float wy = _data.WorldMinY + (sy - r.Y) / r.Height * (_data.WorldMaxY - _data.WorldMinY);
            GoToMapPoint(wx, wy, "미니맵", now);
            return true;
        }

        private bool MiniMapButtonHit(int x, int y)
        {
            RectangleF panel = HudRenderer.MiniMapPanelRect(HudRenderer.MiniMapRect(_data, _view));
            return MapButton.Hit(panel.X, panel.Y, x, y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_zoneLoad != null || _disposingCanvas) return;
            if (_phase != Phase.Playing) { StartMouseMove(e); return; }
            if (_session.AccountUi && !_demoMode) { AccountMouseMove(e); return; }
            UpdateMouse(e.X, e.Y);
            if (_ui.PointerMove(e.X, e.Y)) { _view.HoverId = 0; _view.HoverNpcId = 0; Cursor = _ui.PointerOnClickable ? Cursors.Hand : Cursors.Default; return; }
            if (_view.MapOpen) { Cursor = Cursors.Default; DragMap(e.X, e.Y); return; }
            Entity hover = PickEntity(e.X, e.Y, Now);
            _view.HoverId = hover != null ? hover.Id : 0;
            NpcRow hn = hover == null ? PickNpc(e.X, e.Y) : null;
            _view.HoverNpcId = hn != null ? hn.Id : 0;
            Cursor = hover != null || hn != null || SkillSlotAt(e.X, e.Y) > 0 || (PotionSlotAt(e.X, e.Y) >= 0 && !HudRenderer.PotionAuto(_view, PotionSlotAt(e.X, e.Y))) || (HudRenderer.MiniMapRect(_data, _view).Contains(e.X, e.Y) || MiniMapButtonHit(e.X, e.Y)) || HudRenderer.InfoCloseRect.Contains(e.X, e.Y) || CombatHud.TargetCloseRect.Contains(e.X, e.Y) || _view.HelpChip.Contains(e.X, e.Y) || OnAutoButton(e.X, e.Y) || OnTeleportButton(e.X, e.Y) ? Cursors.Hand : Cursors.Default;       // 누를 수 있는 것(몬스터/NPC/드랍, 스킬 칸, 미니맵, 도움말 칩, 자동 전투 단추) 위에서는 손 모양
            // 우클릭을 누르고 있을 때만 커서 쪽으로 이동한다(마우스를 그냥 움직일 때 이동 요청이 나가면 서버가 시전을 취소한다).
            if (_rightDown && _pilot.Mode == PilotMode.Off)
            {
                _rush.Cancel();
                _session.MoveTo(_view.MouseWorldX, _view.MouseWorldY, Now, false);
            }
            base.OnMouseMove(e);
        }

        /// <summary>(sx,sy) 아래의 물약 칸(0 체력, 1 마나), 없으면 -1.</summary>
        /// <summary>순간이동 캡슐 칸이나 이동 배너의 순간이동 단추 위인가(누를 수 있는 곳이라 손 모양 커서를 쓴다).</summary>
        private bool OnTeleportButton(int sx, int sy)
        {
            if (_session.State != SessionState.InZone || _session.World.Self == null) return false;
            if (RushHud.TeleportShown(_session, _rush) && RushHud.TeleportRect(_session, _view, Now).Contains(sx, sy)) return true;
            return !_view.MapOpen && HudRenderer.CapsuleSlotRect(_view, _session).Contains(sx, sy);
        }

        private int PotionSlotAt(int sx, int sy)
        {
            if (_session.State != SessionState.InZone || _session.World.Self == null) return -1;
            for (int k = 0; k < 2; ++k) if (HudRenderer.PotionSlotRect(_view, _session, k).Contains(sx, sy)) return k;
            return -1;
        }

        /// <summary>스킬바에서 (sx,sy) 아래에 있는 스킬 칸 번호(1..), 없거나 기본 공격 칸이면 0.</summary>
        private int SkillSlotAt(int sx, int sy)
        {
            int count = _session.MySkills.Count, n = Math.Min(HudRenderer.MaxSkillSlots, count);
            for (int i = 1; i <= n; ++i) if (HudRenderer.SkillSlotRect(_view, count, i).Contains(sx, sy)) return i;
            return 0;
        }

        /// <summary>끌기를 시작할 수 있는 칸인가: 스킬이 있는 칸이고, 서버 현황이 있으면 상점 칸(7·8)만 옮길 수 있다.</summary>
        private bool CanDragSlot(int slot)
        {
            List<uint> sk = _session.MySkills;
            if (slot < 1 || slot > sk.Count || sk[slot - 1] == 0) return false;
            return !_session.World.SkillBookKnown || slot > ViewerSession.FixedSlots;
        }

        private static int UiBtn(MouseButtons b) { return b == MouseButtons.Left ? 0 : (b == MouseButtons.Right ? 1 : 2); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_zoneLoad != null || _disposingCanvas) { _rightDown = false; _mapDrag = false; _view.DragSlot = -1; return; }
            if (_start.HeroDragging) { _start.EndHeroDrag(); Capture = false; return; }
            if (_phase == Phase.Playing && _ui.PointerUp(e.X, e.Y, UiBtn(e.Button))) return;
            if (_view.DragSlot > 0 && e.Button == MouseButtons.Left)
            {
                int to = SkillSlotAt(e.X, e.Y);
                if (to > 0 && to != _view.DragSlot && _session.SwapSkillSlots(_view.DragSlot - 1, to - 1) && _sfx.Enabled) _sfx.Play(SfxKind.UiTick, 0.8f);
                _view.DragSlot = -1;
                return;
            }
            if (e.Button == MouseButtons.Right) _rightDown = false;
            if (_mapDrag && e.Button == MouseButtons.Left)
            {
                _mapDrag = false;
                if (!_mapMoved) ClickMap(e.X, e.Y);
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _ui.PointerMove(-1000, -1000); _view.HasMouse = false; _view.DragSlot = -1; _rightDown = false; base.OnMouseLeave(e); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_zoneLoad != null || _disposingCanvas) return;
            if (_phase == Phase.Select) { if (StartScreen.HeroViewHit(_view.Width, _view.Height, e.X, e.Y)) _start.RotateHero(e.Delta); return; }
            if (_phase != Phase.Playing) return;
            if (_ui.Wheel(e.X, e.Y, e.Delta)) return;
            if (_view.MapOpen)
            {
                MapProjection m = WindowsHud.MapProj(_data, _view);
                if (m.Contains(e.X, e.Y)) { m.ZoomAt(e.X, e.Y, e.Delta > 0 ? 1.25f : 0.8f); _view.MapZoom = m.Zoom; _view.MapCx = m.CenterX; _view.MapCy = m.CenterY; }
                return;
            }
            if (_view.LogMode == 1 && WindowsHud.LogPanel(_view, _session.MySkills.Count).Contains(e.X, e.Y))
            {
                int total = LogFilter.Count(_session.World.Log, _view.LogTabSel);
                _view.LogScroll = Math.Max(0, Math.Min(Math.Max(0, total - WindowsHud.LogPanelLines), _view.LogScroll + (e.Delta > 0 ? 2 : -2)));
                return;
            }
            ZoomBy(e.Delta > 0 ? 1.12 : 1 / 1.12);
            base.OnMouseWheel(e);
        }

        private void ZoomBy(double f)
        {
            _targetScale = Math.Max(5, Math.Min(60, _targetScale * f));
        }

        /// <summary>마우스가 자동 전투 단추 위에 있는가(손 모양 커서용).</summary>
        private bool OnAutoButton(int sx, int sy)
        {
            if (!HudRenderer.AutoButtonShown(_session, _view)) return false;
            float cx, cy; HudRenderer.AutoButtonCenter(_view, _session.MySkills.Count, out cx, out cy);
            return HudFrame.Ready ? HudFrame.AutoHit(_view, sx, sy) : AutoButton.Hit(cx, cy, sx, sy);
        }

        /// <summary>자동 전투 단추를 누르면 켜고 끈다(돌진/추적 중이면 자동 전투로 바꾼다). 단추 위의 클릭은 지면 이동으로 새지 않는다.</summary>
        private bool ClickAutoButton(int sx, int sy)
        {
            if (!HudRenderer.AutoButtonShown(_session, _view)) return false;
            float cx, cy; HudRenderer.AutoButtonCenter(_view, _session.MySkills.Count, out cx, out cy);
            if (!(HudFrame.Ready ? HudFrame.AutoHit(_view, sx, sy) : AutoButton.Hit(cx, cy, sx, sy))) return false;
            AutoButtonState st = AutoButton.State(_pilot.Mode, _rush);
            _picker.Cancel(); _npcWalkId = 0;
            _pilot.SetAuto(AutoButton.PressTurnsOn(st));
            return true;
        }

        private void UpdateMouse(int x, int y)
        {
            _view.HasMouse = true;
            _view.MouseX = x; _view.MouseY = y;
            float mwx, mwy; _view.ToWorld(x, y, out mwx, out mwy);       // 3D 에서는 시선을 지면과 교차시켜 구한다
            _view.MouseWorldX = mwx; _view.MouseWorldY = mwy;
        }

        // ------------------------------------------------------------------ NPC

        private uint _npcWalkId;            // 말을 걸러 걸어가는 NPC(없으면 0)
        private long _npcWalkSinceMs;

        /// <summary>마우스 밑의 NPC(몸통 높이 근처). 없으면 null.</summary>
        private NpcRow PickNpc(int sx, int sy)
        {
            if (_data.Npcs.Count == 0) return null;
            float wx, wy; _view.ToWorld(sx, sy, out wx, out wy);
            bool d3 = _view.Cam3D != null;
            NpcRow best = null; float bd = 2.75f;
            for (int i = 0; i < _data.Npcs.Count; ++i)
            {
                NpcRow n = _data.Npcs[i];
                float hx = wx, hy = wy, cy = n.Y;
                if (d3) _view.Cam3D.UnprojectAt(sx, sy, 2.2f, out hx, out hy); else cy = n.Y - 1.8f;     // 몸통 가운데(발 위)
                float dx = n.X - hx, dy = cy - hy, d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < bd) { bd = d; best = n; }
            }
            return best;
        }

        /// <summary>NPC 를 눌렀다: 가까우면 바로 대화창을 열고, 멀면 NPC 앞까지 걸어간 뒤 연다.</summary>
        private void TalkToNpc(NpcRow np, long now)
        {
            _picker.Cancel(); _pilot.SetAuto(false); _rush.Cancel(); _view.SelectedId = 0;
            Entity self = _session.World.Self;
            float sx = 0, sy = 0; if (self != null) self.PosAt(now, out sx, out sy);
            float d = (float)Math.Sqrt((sx - np.X) * (sx - np.X) + (sy - np.Y) * (sy - np.Y));
            if (self == null || d <= NpcLogic.TalkRange) { if (self != null && self.Moving) _session.StopMoving(now); OpenNpc(np); return; }
            float gx, gy; NpcLogic.StandPoint(np, sx, sy, out gx, out gy);
            _npcWalkId = np.Id; _npcWalkSinceMs = now;
            _session.MoveTo(gx, gy, now, true);
        }

        /// <summary>NPC 에게 걸어가는 중이면 가까워졌을 때 멈추고 대화창을 연다. 길이 막혀 8초 안에 못 가면 포기한다.</summary>
        private void UpdateNpcWalk(long now)
        {
            if (_npcWalkId == 0) return;
            NpcRow np = null;
            for (int i = 0; i < _data.Npcs.Count; ++i) if (_data.Npcs[i].Id == _npcWalkId) np = _data.Npcs[i];
            Entity self = _session.World.Self;
            if (np == null || self == null || self.Dead || now - _npcWalkSinceMs > 8000) { _npcWalkId = 0; return; }
            float sx, sy; self.PosAt(now, out sx, out sy);
            float d = (float)Math.Sqrt((sx - np.X) * (sx - np.X) + (sy - np.Y) * (sy - np.Y));
            if (d > NpcLogic.TalkRange) return;
            _npcWalkId = 0;
            if (self.Moving) _session.StopMoving(now);
            OpenNpc(np);
        }

        /// <summary>NPC 와 대화한다. 대화를 했다고 서버에 알리고(대화 목표), 이 NPC 가 내줄 퀘스트(완료할 수 있는 것/받을 수 있는 것)가 있으면 퀘스트 대화창을, 없으면 본래 대화창을 연다.</summary>
        private uint _focusQuestNpc, _focusQuestId; private long _focusQuestMs;

        private void OpenNpc(NpcRow np)
        {
            if (!np.IsGate) _uiData.QuestBackend.Talk(np.Id);          // 문지기는 표에 없는 NPC 라 서버에 대화를 알리지 않는다
            bool hasTalk = np.IsPromote || np.IsShop || np.IsPetGift || np.Intro.Length > 0;           // 본래 이야기가 있는 NPC
            _uiData.NpcTalk.QuickQuests = true; HadQuickQuests = false;
            if (QuestNpcWindow.HasOffers(_uiData.QuestLog, np.Id))
            {
                QuickQuests(np);                                                  // 받기와 완료는 대화창 없이 바로 한다(본편 퀘스트의 완료만 아래 대화창을 연다)
            }
            if (QuestNpcWindow.HasDialogOffers(_uiData.QuestLog, np.Id))
            {
                _uiData.NpcTalk.Npc = np;
                _uiData.NpcTalk.FocusQuest = _focusQuestNpc == np.Id && Now - _focusQuestMs < 60000 ? _focusQuestId : 0;          // 추적창에서 온 완료는 그 퀘스트부터 보인다
                _focusQuestNpc = 0;
                _uiData.QuestOpenTalk = hasTalk ? (Action)delegate { OpenNpcDialog(np); } : null;
                _ui.Close(NpcDialogWindow.WindowId);
                _ui.Close(QuestNpcWindow.WindowId);
                _ui.Open(QuestNpcWindow.WindowId);
                return;
            }
            _ui.Close(QuestNpcWindow.WindowId);
            if (hasTalk || !HadQuickQuests) OpenNpcDialog(np);                     // 퀘스트만 처리한 NPC(본래 이야기가 없는)는 대화창을 열지 않는다
        }

        private bool HadQuickQuests;

        /// <summary>이 NPC 가 내줄 수 있는 퀘스트 중 대화가 필요 없는 것(받을 수 있는 것, 본편이 아닌 완료)을 바로 받고 완료한다. 결과는 알림으로 보인다.</summary>
        private void QuickQuests(NpcRow np)
        {
            HadQuickQuests = false;
            foreach (UiQuest q in _uiData.QuestLog.OffersOf(np.Id))
            {
                if (QuestQuick.NeedsDialog(q)) continue;
                HadQuickQuests = true;
                string name = q.Name; bool turnIn = q.State == UiQuestState.Ready;
                Action<UiResult> done = delegate (UiResult r)
                {
                    string msg = r != null && r.Message.Length > 0 ? r.Message : (r != null && r.Ok ? (turnIn ? "퀘스트 완료: " : "퀘스트 수락: ") + name : "");
                    if (msg.Length > 0) _ui.Toast(msg, r != null && r.Ok ? UiTheme.Text : UiTheme.Bad);
                };
                if (turnIn) _uiData.QuestBackend.Complete(q.Id, np.Id, done); else _uiData.QuestBackend.Accept(q.Id, np.Id, done);
            }
        }

        /// <summary>본래 대화창을 연다. 이미 열려 있으면 처음부터 다시 연다.</summary>
        private void OpenNpcDialog(NpcRow np)
        {
            UiNpcTalk t = _uiData.NpcTalk;
            ViewerSession s = _session;
            t.Npc = np;
            t.State = delegate { return NpcLogic.State(np, _data, s.World); };
            t.Fill = delegate (string text) { return NpcLogic.Fill(text, np, _data, s.World); };
            if (np.IsGate)
            {
                t.Gift = delegate { TravelViaKeeper(np); return true; };
                t.GiftSeq = delegate { return 0; }; t.GiftResult = delegate { return (byte)0; };
            }
            else if (np.IsPromote)
            {
                t.Gift = delegate { return s.PromoteAtNpc(np.Id); };
                t.GiftSeq = delegate { return s.World.PromoteSeq; };
                t.GiftResult = delegate { return s.World.LastPromote != null ? s.World.LastPromote.Result : (byte)0; };
                t.ResultText = GameViewer.Core.Protocol.ZcRankPromoteRes.Text;
            }
            else
            {
                t.Gift = delegate { return s.GiftFromNpc(np.Id); };
                t.GiftSeq = delegate { return s.World.NpcGiftSeq; };
                t.GiftResult = delegate { return s.World.LastNpcGift != null ? s.World.LastNpcGift.Result : (byte)0; };
                t.ResultText = GameViewer.Core.Protocol.ZcNpcGiftRes.Text;
            }
            t.OpenShop = delegate { _ui.Open(ShopWindow.WindowId); };
            _ui.Close(NpcDialogWindow.WindowId);
            _ui.Open(NpcDialogWindow.WindowId);
        }

        private Entity PickEntity(int sx, int sy, long now)
        {
            float wx, wy; _view.ToWorld(sx, sy, out wx, out wy);
            bool d3 = _view.Cam3D != null;
            Entity best = null; float bd = 99f;
            foreach (KeyValuePair<ulong, Entity> kv in _session.World.Entities)
            {
                Entity e = kv.Value;
                if (e.Id == _session.World.SelfId) continue;
                Look look = CreatureRenderer.LookOf(e);
                float x, y; e.PosAt(now, out x, out y);
                float hx = wx, hy = wy;
                if (d3) _view.Cam3D.UnprojectAt(sx, sy, look.H * 0.5f, out hx, out hy);     // 3D: 몸통 높이의 수평면과 시선이 만나는 곳을 몸통 위치와 비교한다
                else y -= look.H * 0.4f;                         // 2D: 몸통 중심(발 위)
                float hit = Math.Max(1.1f, look.HalfW * 0.6f);  // 큰 몬스터는 클릭 범위도 넓다
                float dx = x - hx, dy = y - hy;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (e.Dead) d += 0.8f;                           // 시체보다 산 것을 우선
                if (d < hit && d < bd) { bd = d; best = e; }
            }
            return best;
        }

        // ------------------------------------------------------------------ 키보드

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down) return true;       // 방향키는 화면 이동/창 조작에 쓰므로 포커스 이동에 빼앗기지 않게
            return k == Keys.Tab || k == Keys.Space || k == Keys.Escape || k == Keys.Enter || (k >= Keys.D1 && k <= Keys.D9) || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_zoneLoad != null) { if (e.KeyCode == Keys.Escape) CancelZoneLoad(); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (_phase != Phase.Playing) { StartKey(e); e.Handled = true; return; }
            if (_session.AccountUi && !_demoMode) { AccountKey(e); e.Handled = true; return; }
            long now = Now;
            Keys k = e.KeyCode;
            if (k == Keys.F8)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                if (_mapExplorerOpen || _gate.Pending != null) return;
                _itemResume = false; _npcResumeAuto = false; _clickResume = false;
                _npcWalkId = 0; _rightDown = false; _mapDrag = false;
                _pilot.SetAuto(false); _picker.Cancel(); _rush.Cancel(); _session.StopMoving(now);
                _mapExplorerOpen = true;
                try { using (var explorer = new MapExplorerForm(_loader.DataDir, _session.ZoneId)) explorer.ShowDialog(this); }
                finally { _mapExplorerOpen = false; Invalidate(); }
                return;
            }
            KeyBindings kb = _view.Settings.Keys;
            if (_rush.Active && !IsRushKey(k, e, kb)) CancelBossRush(now);              // 돌진 중 다른 키는 돌진을 멈춘다
            if (_ui.KeyDown((int)k)) { e.Handled = true; return; }
            if (k == Keys.Escape && _ui.Dock.QuickMenu && !_ui.Dock.Collapsed && !_view.MapOpen && !_view.HeroSelectOpen && !_view.ZoneSelectOpen) { _ui.Dock.Toggle(); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (k == Keys.F10) { _ui.Toggle(SettingsWindow.WindowId); e.Handled = true; return; }
            if (_view.MapOpen) { MapKey(k); e.Handled = true; return; }
            if (_view.HeroSelectOpen) { HeroSelectKey(k); e.Handled = true; return; }
            if (_view.ZoneSelectOpen) { ZoneSelectKey(k); e.Handled = true; return; }
            if (k == Keys.M && e.Control)
            {
                _view.Settings.SfxOn = !_view.Settings.SfxOn; ApplySettings(true);
                _session.World.AddLog(now, 0, _sfx.Failed ? "효과음을 재생할 수 없습니다(오디오 장치 확인)" : (_view.Settings.SfxOn ? "효과음 켜짐" : "효과음 꺼짐"));
                e.Handled = true; return;
            }
            if (k >= Keys.NumPad1 && k <= Keys.NumPad9) { UseSkillSlot(k - Keys.NumPad1, now); e.Handled = true; return; }
            BindAction act;
            if (!e.Control && !e.Alt && kb.TryActionFor((int)k, out act)) { DoAction(act, e, now); e.Handled = true; return; }
            switch (k)
            {
                case Keys.G: if (_demoMode) WalkToNearestGate(now); break;
                case Keys.Oemtilde: _ui.Dock.Toggle(); break;                 // 창 열기 단추 줄 접기/펴기(고정 키 `, 키 설정에는 없다)
                case Keys.F6: CycleTestTerrain(e.Shift, now); break;       // 시험장(존 0) 지형 치트(고정 키, 키 설정에는 없다)
                case Keys.Escape: _itemResume = false; _pilot.SetAuto(false); _view.SelectedId = 0; _session.StopMoving(now); break;
                case Keys.Oemplus: case Keys.Add: ZoomBy(1.15); break;
                case Keys.OemMinus: case Keys.Subtract: ZoomBy(1 / 1.15); break;
                case Keys.Left: PanCamera(-4, 0); break;
                case Keys.Right: PanCamera(4, 0); break;
                case Keys.Up: PanCamera(0, -4); break;
                case Keys.Down: PanCamera(0, 4); break;
            }
            base.OnKeyDown(e);
        }

        // ------------------------------------------------------------------ 시험장 지형 치트 (F6)

        /// <summary>
        /// 시험장(존 0)의 지형을 다음(Shift 면 이전) 지형으로 바꾼다. 서버에 붙었으면 서버에 요청해 장애물/충돌까지 바뀌고
        /// (결과는 ZcTerrainNotify 로 와서 ApplyServerTerrain 이 화면에 반영한다), 데모는 지형을 다시 골라 시험장을 다시 시작한다.
        /// </summary>
        private void CycleTestTerrain(bool back, long now)
        {
            if (_cfg.ZoneId != ZoneTheme.TestZone)
            {
                _session.World.AddLog(now, 1, "지형 치트는 시험장(존 0)에서만 쓸 수 있습니다");
                return;
            }
            _pilot.SetAuto(true);                                      // 지형을 바꾸면 곧바로 자동 전투로 시험한다(지형이 바뀌어도 자동 전투는 유지된다)
            uint[] ts = ZoneTheme.TerrainZones;
            int i = Array.IndexOf(ts, ZoneTheme.TestTerrain);
            if (i < 0) i = 0;
            uint next = ts[(i + (back ? ts.Length - 1 : 1)) % ts.Length];
            if (_demoMode) { ApplyZone(ZoneTheme.TestZone, next); return; }
            if (_session.SendTerrainCheat(next))
            {
                _terrainReqMs = now;
                _session.World.AddLog(now, 0, "지형 변경 요청: " + ZoneTheme.TerrainName(next));
            }
            else _session.World.AddLog(now, 1, "지형 변경 요청을 보내지 못했습니다(존에 입장한 상태에서만 가능)");
        }

        private long _terrainReqMs;     // 지형 변경을 요청한 시각(응답을 기다리는 동안만 0 이 아니다)

        /// <summary>지형 변경 요청에 서버가 2.5초 안에 답하지 않으면 원인을 짚어 알려 준다(치트가 꺼진 서버/오래된 빌드는 요청을 조용히 무시한다).</summary>
        private void CheckTerrainReply(long now)
        {
            if (_terrainReqMs == 0 || now - _terrainReqMs < 2500) return;
            _terrainReqMs = 0;
            _session.World.AddLog(now, 1, "서버가 지형 변경에 답하지 않습니다. 존 0 서버가 최신 빌드로 떠 있는지, 서버 콘솔에 'terrain cheat' 로그가 있는지 확인하세요");
        }

        /// <summary>서버가 알려 준 시험장 지형(치트로 바뀐 값, 입장 때 받은 값 포함)을 GameData 와 화면에 반영한다. 세션은 다시 시작하지 않는다.</summary>
        private void ApplyServerTerrain(long now)
        {
            CheckTerrainReply(now);
            uint terrain = _session.World.ServerTerrain;
            if (terrain == 0) return;
            _session.World.ServerTerrain = 0;
            _terrainReqMs = 0;
            if (_cfg.ZoneId != ZoneTheme.TestZone || terrain == ZoneTheme.TestTerrain) return;
            GameData d = GameData.Load(_loader.DataDir, ZoneTheme.TestZone, terrain);
            if (d.Heroes.Count == 0 && _data.Heroes.Count > 0) return;      // 읽기 실패: 그대로 둔다
            _data = d;
            ZoneTheme.Current = ZoneTheme.For(ZoneTheme.TestZone);
            ApplyBgm();
            _session.World.AddLog(now, 0, "시험장 지형: " + ZoneTheme.TerrainName(terrain));
        }

        /// <summary>키 설정에 묶인 동작을 실행한다.</summary>
        private void DoAction(BindAction a, KeyEventArgs e, long now)
        {
            if (a == BindAction.InfoPanel) { _view.ShowInfo = !_view.ShowInfo; return; }
            if (a == BindAction.PotionHp) { UsePotion(true, now); return; }
            if (a == BindAction.PotionMp) { UsePotion(false, now); return; }
            if ((int)a >= KeyBindings.FirstSkill) { UseSkillSlot((int)a - KeyBindings.FirstSkill, now); return; }
            switch (a)
            {
                case BindAction.BasicAttack: BasicAttack(now); break;
                case BindAction.SelectBoss: SelectBoss(now); break;
                case BindAction.FollowToggle: _follow = !_follow; break;
                case BindAction.CenterCamera: _follow = true; break;
                case BindAction.CycleTarget: CycleTarget(now, e.Shift); break;
                case BindAction.ToggleLog: _view.LogMode = (_view.LogMode + 1) % 3; _view.LogScroll = 0; break;
                case BindAction.Chat: OpenChat(); break;
                case BindAction.HeroSelect: OpenHeroSelect(); break;
                case BindAction.ZoneSelect: OpenZoneSelect(); break;
                case BindAction.Screenshot: SaveScreenshot(); break;
                case BindAction.Reconnect:
                    if (!_demoMode && (_session.State == SessionState.Failed || _session.State == SessionState.Disconnected)) _session.ReconnectNow(now);
                    else StartSession();
                    break;
            }
        }

        // ------------------------------------------------------------------ 설정 / 월드맵 / 로그 창 / 채팅 / 입장 연출

        /// <summary>설정값을 소리/표시에 반영하고, save 면 파일에도 저장한다.</summary>
        private void ApplySettings(bool save)
        {
            ViewSettings st = _view.Settings;
            _sfx.SetGain(st.Gain);
            _sfx.Enabled = st.Gain > 0f;
            _bgm.SetGain(st.BgmGain);
            if (st.BgmGain <= 0f) _bgm.Stop();
            else ApplyBgm();
            _view.BgmLabel = st.BgmGain > 0f ? _bgm.Now : null;
            _start.Keys = st.Keys;
            if (_session != null) _session.World.HitStopScale = st.FeedbackScale;
            if (save) st.Save(_settingsPath);
        }

        /// <summary>지금 상황(시작 화면/존 안)에 맞는 곡을 틀거나 끈다.</summary>
        private void ApplyBgm()
        {
            if (_view.Settings.BgmGain <= 0f) return;
            if (_phase == Phase.Select || AccountBackdrop) { _bgm.Play(ZoneTheme.For(_cfg.ZoneId), false); return; }
            if (_phase == Phase.Playing && _bgmDir.Playing) _bgm.Play(_bgmDir.Kind, _bgmDir.Battle);
            else if (_phase != Phase.Loading) _bgm.Stop();
            _view.BgmLabel = _bgm.Now;
        }


        private void MapKey(Keys k)
        {
            MapProjection m = WindowsHud.MapProj(_data, _view);
            RectangleF a = WindowsHud.MapArea(_view);
            if (k == Keys.Oemplus || k == Keys.Add) { m.ZoomAt(a.X + a.Width / 2, a.Y + a.Height / 2, 1.25f); }
            else if (k == Keys.OemMinus || k == Keys.Subtract) { m.ZoomAt(a.X + a.Width / 2, a.Y + a.Height / 2, 0.8f); }
            else if (k == Keys.Space) { m.Zoom = 1f; float sx, sy; if (_session.SelfPos(Now, out sx, out sy)) { m.CenterX = sx; m.CenterY = sy; } m.Clamp(); }
            else
            {
                float step = 60f / m.Scale * 0.5f;
                if (k == Keys.Left) m.CenterX -= step; else if (k == Keys.Right) m.CenterX += step;
                else if (k == Keys.Up) m.CenterY -= step; else if (k == Keys.Down) m.CenterY += step; else return;
                m.Clamp();
            }
            _view.MapZoom = m.Zoom; _view.MapCx = m.CenterX; _view.MapCy = m.CenterY;
        }

        private void DragMap(int x, int y)
        {
            if (!_mapDrag) return;
            if (!_mapMoved && Math.Abs(x - _mapDownX) + Math.Abs(y - _mapDownY) < 5) return;
            _mapMoved = true;
            MapProjection m = WindowsHud.MapProj(_data, _view);
            m.CenterX -= (x - _mapDownX) / m.Scale; m.CenterY -= (y - _mapDownY) / m.Scale;
            m.Clamp();
            _view.MapCx = m.CenterX; _view.MapCy = m.CenterY;
            _mapDownX = x; _mapDownY = y;
        }

        /// <summary>월드맵을 클릭하면 그 지점으로 이동한다(자동 전투는 끈다).</summary>
        private void ClickMap(int sx, int sy)
        {
            MapProjection m = WindowsHud.MapProj(_data, _view);
            if (!m.Contains(sx, sy)) return;
            // 보스: 목록 줄이나 지도의 ★ 를 누르면 그 위치로 길을 찾아 간다(가는 길에 싸우지 않는다)
            Entity hero = _session.World.Self;
            float hx = 0f, hy = 0f; if (hero != null) hero.PosAt(Now, out hx, out hy);
            List<BossMark> bosses = BossMapLogic.Build(_data, _session.World, Now, hx, hy);
            int row = WindowsHud.BossListRowAt(WindowsHud.MapArea(_view), bosses.Count, sx, sy);
            BossMark bm = row >= 0 ? bosses[row] : BossMapLogic.AtMapPoint(bosses, m, sx, sy);
            if (bm != null) { _view.MapOpen = false; StartBossSpotRush(bm, Now); return; }
            QuestSpot qspot = QuestGuide.AtMapPoint(_view.QuestSpots, m, sx, sy);          // 퀘스트 안내 표시를 누르면 그곳으로 간다
            if (qspot != null) { _view.MapOpen = false; GoToQuestSpot(qspot); return; }
            ZoneGate wg = ZoneGates.AtScreen(_data.Gates, _data.WorldMinX, _data.WorldMinY, _data.WorldMaxX, _data.WorldMaxY, m.ToScreenX, m.ToScreenY, sx, sy, 12f, 26f);
            if (wg != null) { _view.MapOpen = false; GoToGate(wg, Now); return; }          // 월드맵의 차원의 문: 그 문의 문지기에게 간다
            NpcRow np = NpcLogic.AtMapPoint(_data.Npcs, m, sx, sy);        // NPC 표시를 누르면 그 NPC 에게 찾아간다
            if (np != null) { _view.MapOpen = false; StartNpcRush(np, Now); return; }
            float wx = m.ToWorldX(sx), wy = m.ToWorldY(sy);
            if (wx < _data.WorldMinX || wx > _data.WorldMaxX || wy < _data.WorldMinY || wy > _data.WorldMaxY) return;
            GoToMapPoint(wx, wy, "지도의 지점", Now);
            _view.MapOpen = false;
        }

        /// <summary>관문(차원의 문)을 눌렀다: 그 문 앞의 문지기에게 걸어간다(도착하면 대화창이 열리고, 승낙하면 건넌다). 모든 존이 같은 규칙이다.</summary>
        private void GoToGate(ZoneGate g, long now)
        {
            NpcRow keeper = null;
            for (int i = 0; i < _data.Npcs.Count; ++i) if (_data.Npcs[i].IsGate && _data.Npcs[i].TargetZone == g.TargetZone) { keeper = _data.Npcs[i]; break; }
            if (keeper == null) return;
            _view.MapOpen = false;
            _session.World.AddLog(now, 0, "존 " + g.TargetZone + " " + ZoneTheme.NameOf(g.TargetZone) + "(으)로 이동합니다");
            StartNpcRush(keeper, now, "존 " + g.TargetZone + " 이동");
        }

        /// <summary>문지기와 대화를 승낙했다: 건너편 존으로 건넌다. 데모는 관문 도착 지점으로 어두워지며 넘어가고, 서버는 같은 관문 자리에서 그 존으로 다시 입장한다(도착 지점은 서버가 관문으로 정한다).</summary>
        private void TravelViaKeeper(NpcRow keeper)
        {
            long now = Now;
            if (_session.World.Self == null || _session.World.Self.Dead) return;
            uint need = _data.MinLevelOf(keeper.TargetZone);
            if (_view.EnforceZoneLevel && need != 0 && _session.World.MyLevel < need)
            {
                _session.World.AddLog(now, 1, "존 " + keeper.TargetZone + "은(는) 레벨 " + need + " 이상만 들어갈 수 있습니다 (현재 Lv " + _session.World.MyLevel + ")");
                return;
            }
            _session.World.AddLog(now, 0, "존 " + keeper.TargetZone + " " + ZoneTheme.NameOf(keeper.TargetZone) + "(으)로 건넙니다");
            ZoneGate g = null;
            for (int i = 0; i < _data.Gates.Count; ++i) if (_data.Gates[i].TargetZone == keeper.TargetZone) { g = _data.Gates[i]; break; }
            if (_demoMode && _demo != null && g != null)
            {
                _session.StopMoving(now);
                _gate.Force(now, g);
                if (_sfx.Enabled) _sfx.Play(SfxSynth.ZoneSfx(ZoneTheme.For(g.TargetZone)), 0.8f);
            }
            else PickZone(keeper.TargetZone);
        }

        private const string NpcRegionName = "대나무 군락";          // 이름에 이 말이 든 지역(존 1 "대나무 군락", 존 2 "남서쪽 대나무 군락")만 '찍으면 안의 NPC 에게 간다'(다른 지역은 그대로 그 좌표로 간다)

        /// <summary>대나무 군락 안에 서 있는 NPC. name 이 있으면 그 이름이 대나무 군락일 때만, 비면 (x, y) 가 대나무 군락 안일 때만 본다. 없으면 null(지역 이름은 regionName).</summary>
        private NpcRow RegionNpc(string name, float x, float y, out string regionName)
        {
            regionName = "";
            if (_data.Map == null || _session == null) return null;
            foreach (Game.MapCore.MapRegion rg in _data.Map.Regions)
            {
                if (!rg.Name.Contains(NpcRegionName) || (name != null ? rg.Name != name : !rg.Contains(x, y))) continue;
                foreach (NpcRow n in _data.Npcs)
                    if (n.ZoneId == _session.ZoneId && rg.Contains(n.X, n.Y)) { regionName = rg.Name; return n; }
            }
            return null;
        }

        /// <summary>지도에서 찍은 지점으로 간다. 대나무 군락 안을 찍었고 그 안에 NPC 가 있으면 무조건 그 NPC 에게 간다(도착하면 대화). 다른 곳은 그 좌표로 간다.</summary>
        private void GoToMapPoint(float wx, float wy, string name, long now)
        {
            string region;
            NpcRow np = RegionNpc(null, wx, wy, out region);
            if (np != null) { _view.MapOpen = false; StartNpcRush(np, now, region); return; }
            GoToPoint(wx, wy, name, now);
        }

        /// <summary>월드맵/미니맵에서 찍은 지점까지 길을 찾아 간다. 자동 전투 중이었으면 단추가 '대기'로 바뀌고 도착하면 자동 전투를 이어 간다(꺼지지 않는다).</summary>
        private void GoToPoint(float wx, float wy, string name, long now)
        {
            if (!_session.CanAct) return;
            _npcWalkId = 0; _picker.Cancel();
            bool resume = _pilot.Mode == PilotMode.Auto || _clickResume || (_rush.Active && _rush.ResumeAuto);
            _clickResume = false;
            string label = name == null ? "지정 지점" : name;
            _rush.BeginSpot(now, resume, label + " (" + wx.ToString("0") + ", " + wy.ToString("0") + ")", wx, wy, true);
            _pilot.SetAuto(false);
            if (name != null) _session.World.AddLog(now, 0, name + " (" + wx.ToString("0") + ", " + wy.ToString("0") + ") 로 갑니다");
        }

        private bool ClickLogTab(int sx, int sy)
        {
            int skills = _session.MySkills.Count;
            for (int i = 0; i < 4; ++i)
                if (WindowsHud.LogTabRect(_view, skills, i).Contains(sx, sy)) { _view.LogTabSel = (LogTab)i; _view.LogScroll = 0; if (_sfx.Enabled) _sfx.Play(SfxKind.UiTick, 0.5f); return true; }
            return false;
        }

        private void OpenChat()
        {
            if (_session.State != SessionState.InZone) return;
            _view.LogMode = 1; _view.LogTabSel = LogTab.Chat; _view.LogScroll = 0;
            RectangleF r = WindowsHud.ChatInputRect(_view, _session.MySkills.Count);
            _chat.SetBounds((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            _chat.Text = ""; _chat.Visible = true; _view.ChatActive = true;
            _chat.Focus();
        }

        private void CloseChat()
        {
            _view.ChatActive = false; _chat.Visible = false;
            if (!IsDisposed) Focus();
        }

        private void ChatKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseChat(); }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                string t = _chat.Text.Trim();
                if (t.Length > 0 && _session != null) _session.World.AddLog(Now, 0, "[나] " + t, LogCat.Chat, true);
                CloseChat();
            }
        }

        /// <summary>존에 새로 들어오면(처음 입장 또는 재접속) 입장 연출과 효과음을 시작한다.</summary>
        // ------------------------------------------------------------------ 존 관문 통과 (데모 모드)

        private readonly GateTravel _gate = new GateTravel();

        /// <summary>영웅이 관문 안쪽 가장자리에 닿으면 화면을 어둡게 하고, 다 어두워지면 건너편 존(GameData ZoneLink)으로 바꿔 도착 지점에서 다시 시작한다.
        /// 서버 모드는 존 이동을 서버가 정하므로 하지 않는다.</summary>
        private void UpdateGateTravel(long now)
        {
            if (!_demoMode || _demo == null || _session == null) return;
            Entity me = _session.World.Self;
            float x = me != null ? me.X : 0f, y = me != null ? me.Y : 0f;
            GateStep st = _gate.Update(now, _data.Gates, x, y, _data.WorldMinX, _data.WorldMinY, _data.WorldMaxX, _data.WorldMaxY, me != null && !me.Dead);
            if (st == GateStep.Started)
            {
                _session.StopMoving(now);
                if (_sfx.Enabled) _sfx.Play(SfxSynth.ZoneSfx(ZoneTheme.For(_gate.Pending.TargetZone)), 0.8f);
            }
            else if (st == GateStep.Switch) TravelThroughGate(now);
        }

        private void TravelThroughGate(long now)
        {
            ZoneGate g = _gate.Pending;
            if (QueueZoneLoad(g.TargetZone, 0, true, d => CommitGate(g, d))) return;
            CommitGate(g, GameData.Load(_loader.DataDir, g.TargetZone));
        }

        private void CommitGate(ZoneGate g, GameData d)
        {
            long now = Now;
            if (d.Heroes.Count == 0 && _data.Heroes.Count > 0) { _gate.Arrived(now); return; }       // 읽기 실패: 그대로 둔다
            bool auto = _pilot != null && _pilot.Mode == PilotMode.Auto;
            _cfg.ZoneId = g.TargetZone;
            _data = d;
            ZoneTheme.Current = ZoneTheme.For(g.TargetZone);
            StartSession(g.TargetX, g.TargetY);
            if (auto) _pilot.SetAuto(true);
            _gate.Arrived(Now);
            ApplyBgm();
        }

        private void DrawGateFade(IGfx g)
        {
            float t = _gate.Fade(Now);
            if (t <= 0f) return;
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * t), 0, 0, 0))) g.FillRectangle(b, 0, 0, _view.Width, _view.Height);
        }

        /// <summary>G: 가장 가까운 관문으로 걸어간다(데모 모드).</summary>
        private void WalkToNearestGate(long now)
        {
            Entity me = _session.World.Self;
            if (me == null || _data.Gates.Count == 0) { _session.World.AddLog(now, 1, "이 존에는 관문이 없습니다"); return; }
            ZoneGate best = null; float bd = float.MaxValue, bx = 0, by = 0;
            foreach (ZoneGate gt in _data.Gates)
            {
                float cx, cy; ZoneGates.CenterOf(gt, _data.WorldMinX, _data.WorldMinY, _data.WorldMaxX, _data.WorldMaxY, out cx, out cy);
                float dd = (cx - me.X) * (cx - me.X) + (cy - me.Y) * (cy - me.Y);
                if (dd < bd) { bd = dd; best = gt; bx = cx; by = cy; }
            }
            float k = GateTravel.Depth * 0.5f;
            switch (best.Edge) { case 'W': bx += k; break; case 'E': bx -= k; break; case 'N': by += k; break; default: by -= k; break; }
            _pilot.SetAuto(false); _rush.Cancel();
            _session.MoveTo(bx, by, now, true);
            _session.World.AddLog(now, 0, "관문으로 이동: " + ZoneTheme.NameOf(best.TargetZone));
        }

        private void UpdateIntro()
        {
            long since = _session.InZoneSinceMs;
            if (since < 0 || since == _introSeen) return;
            bool again = _introSeen >= 0;
            _introSeen = since;
            _view.IntroStartMs = since; _view.IntroBanner = !again; _view.Regions.Reset();
            _view.MapOpen = false;
            if (again && _session.ReconnectCount > _reconnectsSeen)
            {
                _reconnectsSeen = _session.ReconnectCount;
                if (_sfx.Enabled) _sfx.Play(SfxKind.Reconnect, 1f);
            }
            else if (_sfx.Enabled) _sfx.Play(SfxSynth.ZoneSfx(ZoneTheme.For(_session.ZoneId)), 1f);
        }

        // ------------------------------------------------------------------ 존 변경

        private void OpenZoneSelect()
        {
            int cur = Array.IndexOf(ZoneTheme.Zones, _cfg.ZoneId);
            _view.ZoneSelectIndex = cur < 0 ? 0 : cur;
            _view.ZoneTerrainPick = false;
            _view.ZoneSelectOpen = true;
        }

        private void ZoneSelectKey(Keys k)
        {
            uint[] zs = _view.ZoneTerrainPick ? ZoneTheme.TerrainZones : ZoneTheme.Zones;
            int n = zs.Length;
            if (k == Keys.Escape || (int)k == _view.Settings.Keys.Get(BindAction.ZoneSelect)) { if (_view.ZoneTerrainPick) { _view.ZoneTerrainPick = false; _view.ZoneSelectIndex = ZoneTheme.Zones.Length - 1; } else _view.ZoneSelectOpen = false; return; }
            if (k == Keys.Up) _view.ZoneSelectIndex = (_view.ZoneSelectIndex + n - 1) % n;
            else if (k == Keys.Down) _view.ZoneSelectIndex = (_view.ZoneSelectIndex + 1) % n;
            else if (k >= Keys.D1 && k <= Keys.D9 && k - Keys.D1 < n) _view.ZoneSelectIndex = k - Keys.D1;
            else if (k >= Keys.NumPad1 && k <= Keys.NumPad9 && k - Keys.NumPad1 < n) _view.ZoneSelectIndex = k - Keys.NumPad1;
            else if (k == Keys.Enter || k == Keys.Return) PickZone(zs[Math.Max(0, Math.Min(n - 1, _view.ZoneSelectIndex))]);
        }

        /// <summary>목록에서 고른 값을 처리한다. 데모에서 시험장(0)을 고르면 지형 고르기로 넘어가고, 지형 단계면 그 지형으로 시험장을 다시 시작한다.
        /// 서버에 붙을 때는 지형을 고르지 않는다(서버가 ZoneRule.Terrain 으로 정한 지형을 같은 GameData 에서 읽는다).</summary>
        private void PickZone(uint id)
        {
            if (_view.ZoneTerrainPick)
            {
                _view.ZoneTerrainPick = false;
                ApplyZone(ZoneTheme.TestZone, id);
                return;
            }
            if (id == ZoneTheme.TestZone && _demoMode)       // 서버에 붙을 때 지형은 서버(ZoneRule.Terrain)가 정한다. 데모만 고른다
            {
                _view.ZoneTerrainPick = true;
                _view.ZoneSelectIndex = (int)ZoneTheme.TestTerrain - 1;
                return;
            }
            uint need = _data.MinLevelOf(id);
            if (_view.EnforceZoneLevel && need != 0 && _session.World.MyLevel < need)
            {
                _session.World.AddLog(Now, 1, "존 " + id + "은(는) 레벨 " + need + " 이상만 들어갈 수 있습니다 (현재 Lv " + _session.World.MyLevel + ")");
                return;
            }
            ApplyZone(id);
        }

        /// <summary>고른 존으로 바꿔 다시 시작한다. 존마다 스폰/장애물이 달라 GameData 를 그 존 기준으로 다시 읽는다.
        /// 서버 모드는 Gateway 에 그 존으로 다시 입장을 요청한다(같은 존이면 다시 접속하지 않는다).</summary>
        private void ApplyZone(uint zoneId, uint terrain = 0)
        {
            _view.ZoneSelectOpen = false;
            if (zoneId == _cfg.ZoneId && _session.State == SessionState.InZone && terrain == 0) return;
            if (QueueZoneLoad(zoneId, terrain, false, d => CommitZone(zoneId, d))) return;
            CommitZone(zoneId, GameData.Load(_loader.DataDir, zoneId, terrain));
        }

        private void CommitZone(uint zoneId, GameData d)
        {
            if (d.Heroes.Count == 0 && _data.Heroes.Count > 0) { _session.World.AddLog(Now, 1, "존 " + zoneId + " 데이터를 읽지 못했습니다"); return; }
            bool auto = _pilot != null && _pilot.Mode == PilotMode.Auto;
            _cfg.ZoneId = zoneId;
            _data = d;
            ZoneTheme.Current = ZoneTheme.For(zoneId);
            StartSession();
            if (auto) _pilot.SetAuto(true);
            ApplyBgm();
        }

        private bool ClickZoneSelect(int sx, int sy)
        {
            uint[] zs = _view.ZoneTerrainPick ? ZoneTheme.TerrainZones : ZoneTheme.Zones;
            for (int i = 0; i < zs.Length; ++i)
                if (HudRenderer.ZoneRowRect(_view, zs.Length, i).Contains(sx, sy)) { _view.ZoneSelectIndex = i; PickZone(zs[i]); return true; }
            return false;
        }

        // ------------------------------------------------------------------ 영웅 선택

        private void OpenHeroSelect()
        {
            if (_session.AccountMode && !_demoMode) { _session.ReturnToCharSelect(Now); return; }        // 계정 로그인에서는 영웅이 캐릭터에 묶여 있다: 캐릭터 선택으로 돌아간다
            List<uint> ids = _data.HeroIds();
            if (ids.Count == 0) { _session.World.AddLog(Now, 1, "영웅 데이터가 없습니다"); return; }
            int cur = ids.IndexOf(_session.HeroId);
            _view.HeroSelectIndex = cur < 0 ? 0 : cur;
            _view.HeroSelectOpen = true;
        }

        private void HeroSelectKey(Keys k)
        {
            List<uint> ids = _data.HeroIds();
            int n = ids.Count;
            if (k == Keys.Escape || (int)k == _view.Settings.Keys.Get(BindAction.HeroSelect)) { _view.HeroSelectOpen = false; return; }
            if (n == 0) return;
            if (k == Keys.Up) _view.HeroSelectIndex = (_view.HeroSelectIndex + n - 1) % n;
            else if (k == Keys.Down) _view.HeroSelectIndex = (_view.HeroSelectIndex + 1) % n;
            else if (k >= Keys.D1 && k <= Keys.D9 && k - Keys.D1 < n) _view.HeroSelectIndex = k - Keys.D1;
            else if (k >= Keys.NumPad1 && k <= Keys.NumPad9 && k - Keys.NumPad1 < n) _view.HeroSelectIndex = k - Keys.NumPad1;
            else if (k == Keys.Enter || k == Keys.Return) ApplyHero(ids[Math.Max(0, Math.Min(n - 1, _view.HeroSelectIndex))]);
        }

        /// <summary>선택한 영웅으로 세션을 다시 시작한다. (서버 모드는 같은 영웅이면 다시 접속하지 않는다)</summary>
        private void ApplyHero(uint heroId)
        {
            _view.HeroSelectOpen = false;
            if (heroId == _session.HeroId && _session.State == SessionState.InZone) return;
            _cfg.HeroId = heroId;
            StartSession();
        }

        private bool ClickHeroSelect(int sx, int sy)
        {
            List<uint> ids = _data.HeroIds();
            for (int i = 0; i < ids.Count; ++i)
                if (HudRenderer.HeroRowRect(_view, ids.Count, i).Contains(sx, sy)) { _view.HeroSelectIndex = i; ApplyHero(ids[i]); return true; }
            return false;
        }

        /// <summary>시야 안의 살아 있는 보스 중 가장 가까운 것을 고른다. 서버는 시야(AOI) 밖 엔티티를 알려주지 않으므로 없을 수 있다.</summary>
        private Entity FindBoss(long now)
        {
            float sx, sy;
            if (!_session.SelfPos(now, out sx, out sy)) return null;
            Entity best = null; float bd = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in _session.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsBoss || e.Dead) continue;
                float x, y; e.PosAt(now, out x, out y);
                float d = (x - sx) * (x - sx) + (y - sy) * (y - sy);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        /// <summary>
        /// B: 보스에게 돌진한다. 가는 길에 몬스터를 만나도 싸우지 않고(자동 전투는 잠시 꺼진다) 장애물을 돌아 곧장 간다.
        /// 시야에 보스가 없으면 가장 가까운 보스 출현 위치로 가다가 보스가 보이면 그쪽으로 바꾼다. 다른 키나 마우스 클릭이 들어오면 멈춘다(CancelBossRush).
        /// </summary>
        private void SelectBoss(long now)
        {
            if (!_session.CanAct) return;
            bool wasOn = _rush.Active;
            _rush.Begin(now, _pilot.Mode == PilotMode.Auto);
            _pilot.SetAuto(false);
            Entity best = FindBoss(now);
            if (best != null) _view.SelectedId = best.Id;
            if (!wasOn) _session.World.AddLog(now, 0, best != null ? "보스에게 돌진합니다 (" + (best.Boss != null ? best.Boss.Name : "보스") + ") - 다른 키나 클릭으로 멈춥니다" : "보스 출현 위치로 돌진합니다 - 다른 키나 클릭으로 멈춥니다");
        }

        private int _seenTeleport;

        private void UpdateBossRush(long now)
        {
            if (_session.World.TeleportSeq != _seenTeleport)                 // 순간이동 결과: 실패만 알린다(성공은 위치 보정으로 곧 도착 처리된다)
            {
                _seenTeleport = _session.World.TeleportSeq;
                ZcTeleportRes tr = _session.World.LastTeleport;
                if (tr != null && tr.Result != TeleportResult.Ok) _session.World.AddLog(now, 1, TeleportResult.Text(tr.Result));
            }
            RushStep st = _rush.Update(now);
            if (_rush.BossId != 0 && _rush.Active) _view.SelectedId = _rush.BossId;
            switch (st)
            {
                case RushStep.Arrived when _rush.Npc != null:
                    _session.World.AddLog(now, 0, _rush.Npc.Name + "에게 도착했습니다");
                    _npcResumeAuto = _rush.ResumeAuto;
                    OpenNpc(_rush.Npc);
                    break;
                case RushStep.Arrived when _rush.HasSpot:
                    if (!_rush.BossName.StartsWith("지정 지점")) _session.World.AddLog(now, 0, "도착: " + _rush.BossName);
                    if (_rush.ResumeAuto) _pilot.SetAuto(true);
                    break;
                case RushStep.Arrived:
                    _view.SelectedId = _rush.BossId;
                    _session.World.AddLog(now, 0, "보스 도착: " + _rush.BossName);
                    if (_rush.ResumeAuto) _pilot.ChaseTarget(_rush.BossId);          // 자동 전투 중이었으면 그대로 보스와 싸운다
                    break;
                case RushStep.NoBoss when _rush.Npc == null:
                    _session.World.AddLog(now, 1, "보스를 찾지 못했습니다 (이 존에 보스가 없거나 아직 재출현 대기 중)");
                    if (_rush.ResumeAuto) _pilot.SetAuto(true);
                    break;
                case RushStep.Danger:
                    _session.World.AddLog(now, 1, _rush.Npc != null ? "체력이 위험한데 체력 물약이 없어 이동을 멈춥니다" : "체력이 위험한데 체력 물약이 없어 돌진을 멈춥니다");
                    if (_rush.ResumeAuto) _pilot.SetAuto(true);
                    break;
                case RushStep.TimedOut:
                    _session.World.AddLog(now, 1, _rush.Npc != null ? "NPC 에게 닿지 못해 이동을 멈춥니다" : (_rush.IsPlace ? "목적지까지 이동할 수 없어 자동 이동을 멈춥니다" : "보스에게 닿지 못해 돌진을 멈춥니다"));
                    break;
            }
        }

        /// <summary>돌진을 멈추지 않는 키: 보스 키 자신(누르고 있어 반복되어도), 수식 키(Shift/Ctrl/Alt), 물약 키.</summary>
        private static bool IsRushKey(Keys k, KeyEventArgs e, KeyBindings kb)
        {
            if (k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LShiftKey || k == Keys.RShiftKey || k == Keys.LControlKey || k == Keys.RControlKey || k == Keys.LMenu || k == Keys.RMenu) return true;
            BindAction act;
            if (!e.Control && !e.Alt && kb.TryActionFor((int)k, out act)) return act == BindAction.SelectBoss || act == BindAction.PotionHp || act == BindAction.PotionMp;
            return false;
        }

        /// <summary>돌진 중에 들어온 입력으로 멈춘다. 멈춘 자리에 선다.</summary>
        private void CancelBossRush(long now)
        {
            if (!_rush.Active) return;
            _rush.Cancel();
            _session.StopMoving(now);
            if (_rush.Npc != null) _session.World.AddLog(now, 0, "NPC 에게 가던 걸음을 멈췄습니다");
            else if (!_rush.IsPlace) _session.World.AddLog(now, 0, "보스 돌진을 멈췄습니다");          // 땅을 다시 찍어 새 곳으로 가는 것은 알리지 않는다
        }

        /// <summary>판다를 받을 수 있게 되면 안내를 띄운다. 안내 때문에 자동 전투로 돌아가는 일은 대화창이 닫힐 때 처리한다.</summary>
        private void UpdateNpcGuide(long now)
        {
            _npcGuide.Update(now, _data, _session.World, _session.State == SessionState.InZone && _session.CanAct && !_demoMode);
            if (_npcResumeAuto && !_ui.IsOpen(NpcDialogWindow.WindowId) && !_ui.IsOpen(QuestNpcWindow.WindowId)) { _npcResumeAuto = false; _pilot.SetAuto(true); }
        }

        /// <summary>영웅 창의 그 탭이 지금 열려 있는가(독 단추의 눌림 표시).</summary>
        private bool HeroTabOpen(int tab)
        {
            HeroWindow w = _ui.Find(HeroWindow.WindowId) as HeroWindow;
            return w != null && w.Tab == tab;
        }

        /// <summary>영웅 창의 탭을 연다: 그 탭이 이미 열려 있으면 창을 닫고, 아니면 창을 열어(이미 열려 있으면 그대로) 그 탭으로 바꾼다.</summary>
        private void ToggleHeroTab(int tab)
        {
            if (HeroTabOpen(tab)) { _ui.Close(HeroWindow.WindowId); return; }
            HeroWindow w = (_ui.Find(HeroWindow.WindowId) ?? _ui.Open(HeroWindow.WindowId)) as HeroWindow;
            if (w != null) w.ShowTab(tab);
        }

        /// <summary>퀘스트 안내: 월드맵에 표시할 지점을 맞추고, 아직 알리지 않은 도움말(Tip)이 있으면 하나 알린다.</summary>
        private void UpdateQuestGuide(long now)
        {
            if (!ReferenceEquals(_questSpotsSession, _session)) { _questSpotsSession = _session; _questSpotsDirty = true; }
            if (_questSpotsDirty)
            {
                _questSpotsDirty = false;
                _view.QuestSpots = _session.State == SessionState.InZone ? QuestGuide.All(_uiData.QuestLog, _session.ZoneId, _session.Data) : null;
            }
            if (_demoMode || _session.State != SessionState.InZone || !_session.CanAct) return;
            string tip = _questTips.Next(_uiData.QuestLog, now, _view.Settings.Keys);
            if (tip != null)
            {
                _ui.Hint(tip);
                _session.World.AddLog(now, 0, "도움말: " + tip);
            }
            if (_questTips.Dirty) { _questTips.Dirty = false; _view.Settings.Save(_settingsPath); }
        }

        /// <summary>퀘스트 안내 지점으로 간다: NPC 면 그 NPC 앞까지(도착하면 대화창이 열린다), 아니면 그 좌표로.</summary>
        private void GoToQuestSpot(QuestSpot spot)
        {
            if (spot == null) return;
            if (spot.NpcId != 0)
            {
                NpcRow np = _data.FindNpc(spot.NpcId);
                if (np != null) { StartNpcRush(np, Now, spot.State == UiQuestState.Ready ? "퀘스트 완료" : spot.State == UiQuestState.Open ? "퀘스트 수락" : "퀘스트 목표"); return; }
            }
            GoToPoint(spot.X, spot.Y, spot.QuestName, Now);
        }

        /// <summary>완료할 수 있는 퀘스트의 완료 NPC 에게 간다: 가까우면 바로, 멀면 자동으로 걸어가 도착하면 그 퀘스트의 완료(보상) 대화를 연다. 이 존에 그 NPC 가 없으면 false.</summary>
        private bool GoTurnIn(uint questId)
        {
            UiQuest q = _uiData.QuestLog.Find(questId);
            if (q == null || q.State != UiQuestState.Ready || q.TurnInNpcId == 0 || _session == null || _session.State != SessionState.InZone) return false;
            NpcRow np = _data.FindNpc(q.TurnInNpcId);
            if (np == null || np.ZoneId != _session.ZoneId) return false;
            _focusQuestNpc = np.Id; _focusQuestId = q.Id; _focusQuestMs = Now;
            StartNpcRush(np, Now, "퀘스트 완료");
            return true;
        }

        /// <summary>진행 중인 퀘스트의 다음 목표로 간다: 안 채운 첫 목표의 NPC 앞(도착하면 대화)이나 지점까지 자동으로 간다. 갈 곳이 없는 목표(어디서든 처치 등)면 false.</summary>
        private bool GoObjective(uint questId, int only = -1)
        {
            UiQuest q = _uiData.QuestLog.Find(questId);
            if (q == null || q.State != UiQuestState.Active || _session == null || _session.State != SessionState.InZone || !_session.CanAct) return false;
            for (int oi = 0; oi < q.Objectives.Count; ++oi)                      // 안 채운 첫 목표(only 가 있으면 그 목표)를 바로 한다: 창 열기/구입은 그 창을, 대화/진급/판다 받기는 그 NPC 에게
            {
                UiQuestObjective o = q.Objectives[oi];
                if (o.Done || (only >= 0 && oi != only)) continue;
                switch (o.Kind)
                {
                    case "Kill": return GoKillObjective(o);                   // 처치 목표: 가장 가까운 그 몬스터에게 다가가 공격한다(근처에 없으면 아래에서 목표 지점으로 간다)
                    case "EnterRegion":
                        {
                            string region; NpcRow rn = RegionNpc(o.Target, 0, 0, out region);          // 지역 안에 NPC 가 있으면 그 NPC 에게(지역 안으로 들어가며 만난다)
                            if (rn != null) { StartNpcRush(rn, Now, region); return true; }
                            break;
                        }
                    case "OpenWindow": return OpenForQuest(o.Target);
                    case "BuyItem": case "BuySkill": return OpenForQuest(ShopWindow.WindowId);
                    case "UseItem": return OpenForQuest(InventoryWindow.WindowId);
                    case "WearEquip": case "WearAccessory": return OpenForQuest(HeroWindow.WindowId);
                    case "Promote": return GoKindNpc(delegate (NpcRow n) { return n.IsPromote; });
                    case "GetPet": return GoKindNpc(delegate (NpcRow n) { return n.IsPetGift; });
                }
                NpcRow np = o.TalkNpcId != 0 ? _data.FindNpc(o.TalkNpcId) : null;
                if (np != null && np.ZoneId == _session.ZoneId) { StartNpcRush(np, Now, "퀘스트 목표"); return true; }
                break;
            }
            QuestSpot spot = QuestGuide.SpotOf(q, _session.ZoneId, _data);
            if (spot == null) return false;
            GoToQuestSpot(spot);
            return true;
        }

        private uint _questKillId; private long _questKillMs, _questKillCheckMs;

        /// <summary>처치 목표: 지금 보이는 가장 가까운 그 몬스터에게 다가간다. 안 보이면 그 몬스터의 가장 가까운 출현 지점으로 가면서, 가는 도중 보이는 순간 바로 다가가 공격한다(UpdateQuestKill).</summary>
        private bool GoKillObjective(UiQuestObjective o)
        {
            if (ChaseQuestMonster(o.TargetId)) { _questKillId = 0; return true; }
            Entity self = _session.World.Self;
            float sx = 0, sy = 0; if (self != null) self.PosAt(Now, out sx, out sy);
            SpawnRow best = null; float bd = float.MaxValue;
            for (int i = 0; i < _data.Spawns.Count; ++i)
            {
                SpawnRow sp = _data.Spawns[i];
                if (sp.MonsterId != o.TargetId) continue;
                float d = (sp.X - sx) * (sp.X - sx) + (sp.Y - sy) * (sp.Y - sy);
                if (d < bd) { bd = d; best = sp; }
            }
            if (best == null) return false;                                               // 이 존에 출현 지점이 없으면 목표 지점(퀘스트 표의 좌표)으로 가는 쪽에 맡긴다
            _questKillId = o.TargetId; _questKillMs = Now;
            GoToPoint(best.X, best.Y, o.Text, Now);
            return true;
        }

        /// <summary>처치 목표를 하러 가는 중이면 0.3초마다 그 몬스터가 보이는지 보고, 보이면 멈추고 다가가 공격한다. 90초가 지나거나 직접 조작하면 그만둔다.</summary>
        private void UpdateQuestKill(long now)
        {
            if (_questKillId == 0) return;
            Entity self = _session != null ? _session.World.Self : null;
            if (self == null || self.Dead || now - _questKillMs > 90000) { _questKillId = 0; return; }
            if (now - _questKillCheckMs < 300) return;
            _questKillCheckMs = now;
            if (ChaseQuestMonster(_questKillId)) _questKillId = 0;
        }

        /// <summary>몬스터 종류(monsterId) 중 지금 보이는 가장 가까운 산 것을 골라 다가간다(마우스로 누른 것과 같다). 없으면 false.</summary>
        private bool ChaseQuestMonster(uint monsterId)
        {
            Entity self = _session.World.Self;
            if (self == null || monsterId == 0) return false;
            long now = Now; float sx, sy; self.PosAt(now, out sx, out sy);
            Entity best = null; float bd = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in _session.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsMonster || e.Dead || e.TemplateId != monsterId) continue;
                float ex, ey; e.PosAt(now, out ex, out ey);
                float d = (ex - sx) * (ex - sx) + (ey - sy) * (ey - sy);
                if (d < bd) { bd = d; best = e; }
            }
            if (best == null) return false;
            bool resume = _pilot.Mode == PilotMode.Auto || (_pilot.Mode == PilotMode.Chase && _pilot.ResumeAuto) || _clickResume;
            _clickResume = false; _picker.Cancel(); _rush.Cancel(); _view.SelectedId = best.Id;
            _pilot.ChaseTarget(best.Id, resume);
            return true;
        }

        /// <summary>창을 연다(창 열기 목표는 창이 열릴 때 서버에 알리므로, 이미 열려 있으면 닫았다 다시 연다). 알 수 없는 창이면 false.</summary>
        private bool OpenForQuest(string windowId)
        {
            if (string.IsNullOrEmpty(windowId)) return false;
            if (_ui.IsOpen(windowId)) _ui.Close(windowId);
            return _ui.Open(windowId) != null;
        }

        /// <summary>이 존에서 조건에 맞는 NPC(진급 심사관, 판다를 주는 NPC)에게 간다. 없으면 false.</summary>
        private bool GoKindNpc(Predicate<NpcRow> pick)
        {
            foreach (NpcRow n in _data.Npcs)
                if (n.ZoneId == _session.ZoneId && pick(n)) { StartNpcRush(n, Now, "퀘스트 목표"); return true; }
            return false;
        }

        /// <summary>안내 배너를 눌렀다: 가까우면 바로 대화창을, 멀면 보스 돌진처럼 장애물을 돌아 NPC 앞까지 자동으로 간다.</summary>
        private void GoToGuideNpc(long now)
        {
            NpcRow np = _npcGuide.Npc;
            _npcGuide.Dismiss();
            StartNpcRush(np, now);
        }

        /// <summary>월드맵에서 고른 보스 위치까지 자동으로 간다. 도착하면 멈춘다(자동 전투였으면 이어 간다).</summary>
        private void StartBossSpotRush(BossMark bm, long now)
        {
            if (bm == null || !_session.CanAct) return;
            _npcWalkId = 0; _picker.Cancel();
            bool resume = _pilot.Mode == PilotMode.Auto;
            _rush.BeginSpot(Now, resume, bm.Name, bm.X, bm.Y);
            _pilot.SetAuto(false);
            _session.World.AddLog(Now, 0, bm.Name + " 위치로 갑니다 - 다른 키나 클릭으로 멈춥니다" + CapsuleHint());
        }

        /// <summary>NPC 앞까지 자동으로 간다(안내 배너와 월드맵의 NPC 표시가 같이 쓴다). 도착하면 대화창이 열린다.</summary>
        private void StartNpcRush(NpcRow np, long now, string caption = "")
        {
            if (np == null || !_session.CanAct) return;
            _npcWalkId = 0; _picker.Cancel();
            bool resume = _pilot.Mode == PilotMode.Auto;
            _rush.BeginNpc(Now, resume, np, caption);
            _pilot.SetAuto(false);
            _session.World.AddLog(Now, 0, np.Name + "에게 갑니다 - 다른 키나 클릭으로 멈춥니다" + CapsuleHint());
        }

        /// <summary>이동 안내 로그 뒤에 붙일 말. 캡슐이 있으면 칸을 눌러 뛸 수 있다고 알린다(자동으로 쓰지 않는다).</summary>
        private string CapsuleHint() => _session.World.ItemCount(TeleportScroll.ItemId) > 0 ? " (순간이동 캡슐 칸을 누르면 바로 이동)" : "";

        /// <summary>현재 화면을 PNG 로 저장한다 (실행 폴더의 screenshots).</summary>
        private void SaveScreenshot()
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "screenshots");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "shot_" + _cfg.CharId + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
                using (Bitmap bmp = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)))
                {
                    using (GdiGfx g = GdiGfx.FromImage(bmp)) _renderer.Draw(g, _session, _pilot, _view, Now);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                _session.World.AddLog(Now, 0, "스크린샷 저장: " + path);
            }
            catch (Exception ex) { _session.World.AddLog(Now, 2, "스크린샷 실패: " + ex.Message); }
        }

        private void PanCamera(float dx, float dy) { _follow = false; _view.CamX += dx; _view.CamY += dy; }

        private void BasicAttack(long now)
        {
            Entity t = _session.World.Find(_view.SelectedId);
            if (t == null || t.Dead) t = NearestEnemy(now);
            if (t == null) return;
            _view.SelectedId = t.Id;
            _pilot.ChaseTarget(t.Id);       // 사거리 밖이면 접근 후 공격 (스킬도 함께 사용)
        }

        /// <summary>물약 단축키. 쓸 아이템은 PotionBar 가 고르고, 수량/재사용 대기/효과는 서버가 검증한다(결과는 로그에 나온다).</summary>
        private void UsePotion(bool hp, long now)
        {
            uint id = PotionBar.Pick(_session.World, hp, _view.Settings.PotionPolicy, PotionBar.Ratio(_session.World, hp));
            if (_session.World.ItemCount(id) == 0) { _view.PotionDeniedMs[hp ? 0 : 1] = now; _session.World.AddLog(now, 1, (hp ? "체력" : "마나") + " 물약이 없습니다"); return; }
            if (_session.World.ItemCooldownLeftMs(id, now) > 0) { _view.PotionDeniedMs[hp ? 0 : 1] = now; return; }
            _session.UseItem(id);
        }

        private void UseSkillSlot(int index, long now)
        {
            List<uint> skills = _session.MySkills;
            if (index < 0 || index >= skills.Count) return;
            SkillRow sk = _data.Skill(skills[index]);
            if (sk == null) { if (_session.World.SkillBookKnown) _session.World.AddLog(now, 1, _session.SlotLockLevel(index + 1) > 0 ? "아직 열리지 않은 칸입니다 (Lv " + _session.SlotLockLevel(index + 1) + ")" : "비어 있는 칸입니다"); return; }
            SkillAimResult a = SkillAim.Resolve(sk, _session.World, _session.World.Find(_view.SelectedId), _view.HasMouse, _view.MouseWorldX, _view.MouseWorldY, now);
            if (!a.Ok)
            {
                _session.World.AddLog(now, 1, a.WhyNot);
                if (a.Target != null && a.Target.IsMonster && !a.Target.Dead) { _view.SelectedId = a.Target.Id; _pilot.ChaseTarget(a.Target.Id); }     // 사거리 밖이면 다가간다
                return;
            }
            if (a.Target != null && a.Target.IsMonster) _view.SelectedId = a.Target.Id;
            _session.UseSkill(sk.Id, a.TargetId, a.X, a.Y, now);
        }

        private Entity NearestEnemy(long now)
        {
            float sx, sy;
            if (!_session.SelfPos(now, out sx, out sy)) return null;
            Entity best = null; float bd = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in _session.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsMonster || e.Dead) continue;
                float x, y; e.PosAt(now, out x, out y);
                float d = (x - sx) * (x - sx) + (y - sy) * (y - sy);
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        private void CycleTarget(long now, bool reverse)
        {
            float sx, sy;
            if (!_session.SelfPos(now, out sx, out sy)) return;
            List<KeyValuePair<float, Entity>> list = new List<KeyValuePair<float, Entity>>();
            foreach (KeyValuePair<ulong, Entity> kv in _session.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsMonster || e.Dead) continue;
                float x, y; e.PosAt(now, out x, out y);
                list.Add(new KeyValuePair<float, Entity>((x - sx) * (x - sx) + (y - sy) * (y - sy), e));
            }
            if (list.Count == 0) return;
            list.Sort(delegate (KeyValuePair<float, Entity> a, KeyValuePair<float, Entity> b) { return a.Key.CompareTo(b.Key); });
            int cur = -1;
            for (int i = 0; i < list.Count; ++i) if (list[i].Value.Id == _view.SelectedId) cur = i;
            int next = reverse ? (cur <= 0 ? list.Count - 1 : cur - 1) : (cur + 1) % list.Count;
            _view.SelectedId = list[next].Value.Id;
            if (_pilot.Mode == PilotMode.Chase) _pilot.ChaseTarget(_view.SelectedId);
        }

        private Form _hookedForm;
        private bool _disposingCanvas;
        private void FormDeactivated(object sender, EventArgs e) { if (!_disposingCanvas) _bgm.Pause(); }
        private void FormActivated(object sender, EventArgs e) { if (!_disposingCanvas) _bgm.Resume(); }
        private void UnhookForm()
        {
            if (_hookedForm == null) return;
            _hookedForm.Deactivate -= FormDeactivated;
            _hookedForm.Activated -= FormActivated;
            _hookedForm = null;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_gl != null) { _gl.Dispose(); _gl = null; }
            base.OnHandleDestroyed(e);
        }

        /// <summary>3D 존 화면을 켠다. 실패하면 조용히 예전 GDI+ 2D 로 계속한다(창은 건드리지 않은 채).</summary>
        private bool _glFailed;

        /// <summary>창을 OpenGL 로 직접 출력하게 연다. 로딩/영웅 선택 화면은 GDI+ 로 그리는 2D 화면인데, 창이 GL 출력 상태이면 프레임마다 GL 로 올려 표시하는 비용 때문에
        /// (내장 그래픽에서) 크게 버벅였다. 그래서 존 안(Playing)에 들어갈 때 연다.</summary>
        private void TryEnableGl()
        {
            if (_gl != null || _glFailed || !Forest.ZoneGl.Enabled || _cfg.Renderer == "skia" || !IsHandleCreated) return;
            string err;
            Forest.ZoneGl z;
            try { z = Forest.ZoneGl.TryCreate(Handle, out err); }
            catch (Exception ex) { z = null; err = ex.Message; }
            if (z == null) { _glFailed = true; Console.Error.WriteLine("3D 존 화면을 쓸 수 없어 2D 로 진행합니다: " + err); return; }
            _gl = z;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false); DoubleBuffered = false;      // GL 이 직접 그리므로 WinForms 의 이중 버퍼 복사가 덮어쓰지 않게
            var camera = GameViewer.Core.Config.EngineConfig.Current.Camera;
            if (camera.Pitch is float pv) _zcam.ElevationRad = pv * (float)Math.PI / 180f;
            if (camera.Fov is float fv) _zcam.FovYRad = fv * (float)Math.PI / 180f;
            Console.Error.WriteLine("존 화면: OpenGL 직접 출력 (" + z.Info + ")");
        }

        /// <summary>GDI+ 로 그린 프레임을 GL 창에 올린다(3D 이면 지면을 원근으로 먼저 그린다). GL 을 쓰지 않으면 false.</summary>
        private static readonly bool GlUiAllowed = GameViewer.Core.Config.EngineConfig.Current.Graphics.EnableGlUi;
        /// <summary>새 UI 창(가방/상점/우편/환경설정/도크/툴팁)을 OpenGL 캔버스로 그리는가. GL 을 못 쓰거나 GL UI 가 실패하면 false(GDI 로 그린다).</summary>
        private bool UiViaGl { get { return _gl != null && GlUiAllowed && !_gl.UiFailed && _phase == Phase.Playing; } }

        private bool PresentGl(bool world, bool flat = false)
        {
            if (_gl == null) return false;
            Color c = world ? _renderer.LastClear : Color.Black;
            bool ground3d = world && !flat;          // flat: 2D 프레임을 그대로(지면 3D 없이) 올리고 UI 만 GL 로 그린다
            try { return _gl.Present(_view.Width, _view.Height, ground3d ? _zcam : null, ground3d ? _renderer.GroundTex : null, _frame, c.R / 255f, c.G / 255f, c.B / 255f, world && UiViaGl ? (Action<IUiCanvas>)_ui.Draw : null, _view.Settings.Quality == GfxQuality.High ? 2 : _view.Settings.Quality == GfxQuality.Medium ? 1 : 0); }
            catch (Exception ex)
            {
                Console.Error.WriteLine("GL 표시 오류: " + ex);
                _glFailed = true;
                var failed = _gl; _gl = null;
                try { failed?.Dispose(); } catch (Exception cleanup) { Console.Error.WriteLine(cleanup); }
                _view.Cam3D = null;
                Invalidate(); // next frame rebuilds the full GDI scene and UI
                return false;
            }
        }

        /// <summary>창이 비활성(다른 창으로 전환)이 되면 배경음악을 멈추고, 돌아오면 이어서 튼다.</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_gl != null) { _gl.Dispose(); _gl = null; }           // 창 핸들이 다시 만들어졌다(전체 화면 전환 등): 새 창에 GL 을 다시 연결한다
            _glFailed = false;
            if (_phase == Phase.Playing && !AccountBackdrop) TryEnableGl();               // 로딩/영웅 선택 중이면 존에 들어갈 때(BeginGame) 연다. 계정 화면은 입장 후에 연다
            Form f = FindForm();
            if (!_disposingCanvas && f != _hookedForm)
            {
                UnhookForm();
                _hookedForm = f;
                if (f != null) { f.Deactivate += FormDeactivated; f.Activated += FormActivated; }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposingCanvas)
            {
                _disposingCanvas = true;
                UnhookForm();
                if (_zoneLoad != null)
                {
                    CancelZoneLoad();
                    var pending = _zoneLoad;
                    var cancellation = _zoneCancel;
                    _zoneLoad = null; _zoneCancel = null; _zoneCommit = null;
                    _ = pending.ContinueWith(t => { _ = t.Exception; cancellation.Dispose(); }, TaskScheduler.Default);
                }
                if (_probe != null) _probe.Stop();
                _bgm.Dispose();
                if (_session != null) { _session.Leave(); _session.Dispose(); }
                if (_frame != null) _frame.Dispose();
                if (_gl != null) { _gl.Dispose(); _gl = null; }
                _uic.Dispose();
#if SKIA
                if (_skia != null) _skia.Dispose();
#endif
                _sfx.Dispose();
                _chat.Dispose();
                _start.Dispose();
                _renderer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
