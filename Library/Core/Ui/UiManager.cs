//***************************************************************************
// UiManager.cs : 창 목록, 포커스/앞뒤 순서, 입력 전달, 창 끌기, 아이템 끌어 놓기, 툴팁, 알림(토스트)을 맡는다.
// 게임 입력(GameCanvas)은 먼저 이 관리자에게 넘기고, true 를 돌려받으면 게임은 그 입력을 쓰지 않는다.
//   PointerDown/Up/Wheel: 창 위에서 일어났으면 true.   PointerMove: 포인터가 창 위에 있으면 true.
//   KeyDown: 맨 위 창이 처리했거나(Esc 로 닫기 포함) 모달 창이 있으면 true.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace Core.Ui
{
    public struct UiPoint { public float X, Y; public UiPoint(float x, float y) { X = x; Y = y; } }

    public sealed class UiManager
    {
        public const long TipDelayMs = 280;
        public const long OpenAnimMs = 110;
        public const long ToastMs = 2600;
        public const int MaxToasts = 4;

        public float Width = 1280, Height = 720;
        public float Scale { get; private set; } = 1f;
        public float DockScale { get; private set; } = 1f;
        public float TrackerScale { get; private set; } = 1f;
        public float DockWidth => Width * Scale / DockScale;
        public float TrackerWidth => Width * Scale / TrackerScale;
        public readonly UiContext Ctx = new UiContext();
        /// <summary>창 id 별로 기억한 위치(창을 끌어 옮긴 뒤 다시 열면 그 자리에 열린다). 설정 파일에 저장해 둘 수 있다.</summary>
        public readonly Dictionary<string, UiPoint> WindowPositions = new Dictionary<string, UiPoint>();
        public event Action<UiWindow, bool> WindowToggled;       // (창, 열림 여부) - 효과음 등을 붙인다

        private readonly List<UiWindow> _wins = new List<UiWindow>();             // 뒤 -> 앞
        private readonly Dictionary<string, Func<UiWindow>> _factories = new Dictionary<string, Func<UiWindow>>();
        private UiWidget _capture;
        private UiWindow _dragWin;
        private float _dragDx, _dragDy;
        private UiDragPayload _drag;
        private object _tipKey;
        private long _tipSince;
        private UiTooltip _tip;
        private UiWidget _tipWidget;
        private readonly List<ToastItem> _toasts = new List<ToastItem>();

        private sealed class ToastItem { public string Text; public int Argb; public long Start; }

        public UiDragPayload Drag { get { return _drag; } }
        public bool AnyOpen { get { return _wins.Count > 0; } }
        public int OpenCount { get { return _wins.Count; } }
        private readonly IList<UiWindow> _windows;
        public UiManager() { _windows = _wins.AsReadOnly(); }
        public IList<UiWindow> Windows { get { return _windows; } }

        public void Resize(float w, float h, int uiScalePercent = 100, int dockPercent = 115, int trackerPercent = 100)
        {
            if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0 || h <= 0) return;
            float scale = Math.Clamp(Math.Min(w / 1920f, h / 1080f), 0.65f, 2f);
            DockScale = Math.Min(scale * Math.Clamp(dockPercent, 100, 150) / 100f, Math.Min(w / 760f, h / 680f));
            TrackerScale = Math.Min(scale * Math.Clamp(trackerPercent, 100, 150) / 100f, Math.Min(w / 760f, h / 680f));
            scale *= Math.Clamp(uiScalePercent, 100, 150) / 100f;
            // Keep standard tall/wide windows accessible even on small displays.
            scale = Math.Min(scale, Math.Min(w / 760f, h / 680f));
            float width = w / scale, height = h / scale;
            if (Width == width && Height == height && Scale == scale) return;
            float px = Ctx.PointerX * Scale, py = Ctx.PointerY * Scale;
            float oldWidth = Width, oldHeight = Height;
            Scale = scale; Width = width; Height = height;
            Ctx.PointerX = px / Scale; Ctx.PointerY = py / Scale;
            for (int i = 0; i < _wins.Count; ++i)
            {
                UiWindow win = _wins[i];
                UiRect r = win.Bounds;
                if (win != _dragWin)
                {
                    float x = Reposition(r.X, r.W, oldWidth, Width, win.Modal);
                    float y = Reposition(r.Y, r.H, oldHeight, Height, win.Modal);
                    win.Bounds = new UiRect(x, y, r.W, r.H);
                }
                Clamp(win);
            }
            if (_dragWin != null)
            {
                _dragDx = Ctx.PointerX - _dragWin.Bounds.X;
                _dragDy = Ctx.PointerY - _dragWin.Bounds.Y;
            }
        }

        // ------------------------------------------------------------------ 창 열고 닫기

        public void Register(string id, Func<UiWindow> factory) { _factories[id] = factory; }

        public UiWindow Find(string id)
        {
            for (int i = 0; i < _wins.Count; ++i) if (_wins[i].Id == id) return _wins[i];
            return null;
        }

        public bool IsOpen(string id) { return Find(id) != null; }

        /// <summary>등록된 창을 연다. 이미 열려 있으면 맨 앞으로 올린다.</summary>
        public UiWindow Open(string id)
        {
            UiWindow w = Find(id);
            if (w != null) { BringToFront(w); return w; }
            Func<UiWindow> f;
            if (!_factories.TryGetValue(id, out f)) return null;
            return Show(f());
        }

        /// <summary>만들어 둔 창을 연다(대화상자 등).</summary>
        public UiWindow Show(UiWindow w)
        {
            UiWindow old = Find(w.Id);
            if (old != null) Close(old);
            w.SetManager(this);
            w.OpenedMs = Ctx.NowMs;
            UiPoint p;
            if (WindowPositions.TryGetValue(w.Id, out p) && !w.Modal) w.Bounds = new UiRect(p.X, p.Y, w.Bounds.W, w.Bounds.H);
            else
            {
                float off = Math.Min(5, _wins.Count) * 26;                // 겹쳐 열릴 때 조금씩 비켜 놓는다
                w.Bounds = new UiRect((Width - w.Bounds.W) / 2 + (w.Modal ? 0 : off - 40), (Height - w.Bounds.H) / 2 + (w.Modal ? 0 : off - 40), w.Bounds.W, w.Bounds.H);
            }
            Clamp(w);
            _wins.Add(w);
            w.OnOpen();
            if (WindowToggled != null) WindowToggled(w, true);
            return w;
        }

        public void Close(string id) { UiWindow w = Find(id); if (w != null) Close(w); }

        public void Close(UiWindow w)
        {
            if (!_wins.Remove(w)) return;
            if (_capture != null && IsInside(_capture, w)) { _capture = null; Ctx.Pressed = null; }
            if (_dragWin == w) _dragWin = null;
            if (_drag != null && IsInside(_drag.Source, w)) _drag = null;
            if (Ctx.Hover != null && IsInside(Ctx.Hover, w)) Ctx.Hover = null;
            if (!w.Modal) WindowPositions[w.Id] = new UiPoint(w.Bounds.X, w.Bounds.Y);
            try { w.OnClose(); }
            finally { if (!_wins.Contains(w)) w.SetManager(null); }
            if (WindowToggled != null) WindowToggled(w, false);
        }

        /// <summary>열려 있으면 닫고, 닫혀 있으면 연다. 닫은 경우 false.</summary>
        public bool Toggle(string id)
        {
            UiWindow w = Find(id);
            if (w != null) { Close(w); return false; }
            return Open(id) != null;
        }

        public void CloseAll() { var snapshot = _wins.ToArray(); for (int i = snapshot.Length - 1; i >= 0; --i) Close(snapshot[i]); }

        public void BringToFront(UiWindow w)
        {
            int i = _wins.IndexOf(w);
            if (i < 0 || i == _wins.Count - 1) return;
            _wins.RemoveAt(i); _wins.Add(w);
        }

        private static bool IsInside(UiWidget w, UiWindow win)
        {
            for (UiWidget p = w; p != null; p = p.Parent) if (p == win) return true;
            return false;
        }

        private static float Reposition(float pos, float size, float oldExtent, float newExtent, bool center)
        {
            float room = newExtent - size;
            if (center || room <= 0) return Math.Max(0, room / 2);
            float oldRoom = oldExtent - size;
            float fraction = oldRoom > 0 && float.IsFinite(pos) ? Math.Clamp(pos / oldRoom, 0f, 1f) : 0.5f;
            return room * fraction;
        }

        private void Clamp(UiWindow w)
        {
            float x = w.Bounds.X, y = w.Bounds.Y;
            // Keep the entire window visible whenever it fits. Oversized windows
            // retain horizontal panning and access to their title bar.
            if (!float.IsFinite(x)) x = 0;
            if (!float.IsFinite(y)) y = 0;
            x = w.Bounds.W <= Width ? Math.Clamp(x, 0, Width - w.Bounds.W)
                : Math.Clamp(x, Width - w.Bounds.W, 0);
            y = w.Bounds.H <= Height ? Math.Clamp(y, 0, Height - w.Bounds.H)
                : Math.Clamp(y, Height - w.Bounds.H, 0);
            w.Bounds = new UiRect(x, y, w.Bounds.W, w.Bounds.H);
        }

        /// <summary>이 좌표가 열린 창 위인가(게임 월드를 가리키는지 판단할 때).</summary>
        public bool IsOverWindow(float x, float y) { return WindowAt(x / Scale, y / Scale) != null; }

        private UiWindow Modal()
        {
            for (int i = _wins.Count - 1; i >= 0; --i) if (_wins[i].Modal) return _wins[i];
            return null;
        }

        private UiWindow WindowAt(float x, float y)
        {
            for (int i = _wins.Count - 1; i >= 0; --i) if (_wins[i].AbsBounds.Contains(x, y)) return _wins[i];
            return null;
        }

        // ------------------------------------------------------------------ 입력

        /// <summary>화면 한쪽의 창 열기 단추 줄(클릭으로 창을 연다).</summary>
        public readonly UiDock Dock = new UiDock();

        /// <summary>화면 오른쪽에 늘 떠 있는 추적창(진행 중인 퀘스트 등). 앱이 줄을 채운다.</summary>
        public readonly UiTracker Tracker = new UiTracker();

        public bool PointerDown(float x, float y, int button)
        {
            x /= Scale; y /= Scale;
            Ctx.PointerX = x; Ctx.PointerY = y;
            UiWindow modal = Modal();
            UiWindow top = WindowAt(x, y);
            if (modal != null && top != modal) return true;                   // 모달 밖 클릭은 삼킨다
            if (top == null)
            {
                if (Dock.HandleAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth)) { if (button == 0) Dock.HandleDown = true; return true; }
                int d = button == 0 ? Dock.IndexAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth) : -1;
                if (d >= 0) { Dock.Down = d; if (Dock.OnPress != null) Dock.OnPress(d); return true; }
                if (Dock.IndexAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth) >= 0) return true;
                if (modal == null && Tracker.Contains(x * Scale / TrackerScale, y * Scale / TrackerScale, TrackerWidth))
                {
                    if (button == 0) Tracker.Down = Tracker.HitAt(x * Scale / TrackerScale, y * Scale / TrackerScale, TrackerWidth);
                    return true;                                                    // 추적창 위의 클릭은 게임으로 새지 않는다
                }
                return false;
            }
            BringToFront(top);
            UiWidget target = top.HitTest(x, y) ?? top;
            for (UiWidget w = target; w != null; w = w.Parent)
            {
                if (!w.Enabled) continue;
                if (w.OnPointerDown(x, y, button))
                {
                    _capture = w; Ctx.Pressed = w;
                    if (w == top && top.Draggable && !top.Modal && button == 0 && top.TitleRect.Contains(x, y))
                    {
                        _dragWin = top; _dragDx = x - top.Bounds.X; _dragDy = y - top.Bounds.Y;
                    }
                    break;
                }
            }
            return true;
        }
        /// <summary>마우스 아래가 누를 수 있는 것(독 단추, 단추/탭/칸/목록 같은 위젯)인가. 마지막 PointerMove 기준. 화면이 손 모양 커서를 고르는 데 쓴다.</summary>
        public bool PointerOnClickable { get { return Dock.Hover >= 0 || Dock.HandleHover || Tracker.HoverClickable || (Ctx.Hover != null && Ctx.Hover.Visible && Ctx.Hover.WantsHand); } }


        public bool PointerMove(float x, float y)
        {
            x /= Scale; y /= Scale;
            Ctx.PointerX = x; Ctx.PointerY = y;
            if (_dragWin != null)
            {
                _dragWin.Bounds = new UiRect(x - _dragDx, y - _dragDy, _dragWin.Bounds.W, _dragWin.Bounds.H);
                Clamp(_dragWin);
                return true;
            }
            if (_capture != null) _capture.OnPointerMove(x, y);
            UiWindow modal = Modal();
            UiWindow top = WindowAt(x, y);
            if (modal != null && top != modal) top = null;
            Ctx.Hover = top == null ? null : (top.HitTest(x, y) ?? top);
            Dock.Hover = top == null && modal == null && _drag == null ? Dock.IndexAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth) : -1;
            Dock.HandleHover = top == null && modal == null && _drag == null && Dock.HandleAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth);
            Dock.NoteHover(Ctx.NowMs);
            Tracker.HoverLine = top == null && modal == null && _drag == null && Dock.Hover < 0 ? Tracker.HitAt(x * Scale / TrackerScale, y * Scale / TrackerScale, TrackerWidth) : -2;
            return top != null || _drag != null || _capture != null || Dock.Hover >= 0 || Dock.HandleHover || Dock.HandleDown || Dock.Down >= 0 || Tracker.HoverLine != -2 || Tracker.Down != -2;
        }

        public bool PointerUp(float x, float y, int button)
        {
            x /= Scale; y /= Scale;
            Ctx.PointerX = x; Ctx.PointerY = y;
            if (_dragWin != null)
            {
                UiWindow w = _dragWin; _dragWin = null; _capture = null; Ctx.Pressed = null;
                WindowPositions[w.Id] = new UiPoint(w.Bounds.X, w.Bounds.Y);
                return true;
            }
            if (Tracker.Down != -2)
            {
                int t = Tracker.Down; Tracker.Down = -2;
                if (Modal() == null && WindowAt(x, y) == null && Tracker.HitAt(x * Scale / TrackerScale, y * Scale / TrackerScale, TrackerWidth) == t) Tracker.Click(t);          // 누른 곳에서 떼야 눌린 것이다
                return true;
            }
            if (Dock.HandleDown)
            {
                Dock.HandleDown = false;
                if (Modal() == null && WindowAt(x, y) == null && Dock.HandleAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth)) Dock.Toggle();
                return true;
            }
            if (Dock.Down >= 0)
            {
                int d = Dock.Down; Dock.Down = -1;
                if (Modal() == null && WindowAt(x, y) == null && Dock.IndexAt(x * Scale / DockScale, y * Scale / DockScale, DockWidth) == d && Dock.Items[d].Click != null) { Dock.NoteClick(d, Ctx.NowMs); Dock.Items[d].Click(); }
                return true;
            }
            UiWidget cap = _capture;
            if (_drag != null)
            {
                UiDragPayload p = _drag; _drag = null;
                bool dropped = false;
                UiWindow top = WindowAt(x, y);
                UiWindow modal = Modal();
                if (top != null && (modal == null || top == modal))
                {
                    for (UiWidget w = top.HitTest(x, y) ?? top; w != null && !dropped; w = w.Parent)
                    {
                        IUiDropTarget t = w as IUiDropTarget;
                        if (t != null && w.Enabled && t.CanDrop(p, x, y)) { t.Drop(p, x, y); dropped = true; }
                    }
                }
                _capture = null; Ctx.Pressed = null;
                if (p.Source != null) p.Source.OnDragEnd(p, dropped, x, y);
                return true;
            }
            if (cap != null)
            {
                _capture = null; Ctx.Pressed = null;
                cap.OnPointerUp(x, y, button);
                return true;
            }
            return WindowAt(x, y) != null || Modal() != null;
        }

        public bool Wheel(float x, float y, int delta)
        {
            x /= Scale; y /= Scale;
            UiWindow modal = Modal();
            UiWindow top = WindowAt(x, y);
            if (modal != null && top != modal) return true;
            if (top == null) return false;
            for (UiWidget w = top.HitTest(x, y) ?? top; w != null; w = w.Parent)
                if (w.Enabled && w.OnWheel(x, y, delta)) break;
            return true;
        }

        public bool KeyDown(int vk)
        {
            if (_wins.Count == 0) return false;
            UiWindow top = _wins[_wins.Count - 1];
            UiWindow modal = Modal();
            if (modal != null) top = modal;
            if (_drag != null && vk == 27) { CancelDrag(); return true; }
            // 포커스된 창의 자식(탭 등)에게도 키를 보인다
            if (OfferKey(top, vk)) return true;
            if (vk == 27 && top.Closable) { Close(top); return true; }
            return modal != null;
        }

        private bool OfferKey(UiWidget w, int vk)
        {
            if (!w.Enabled || !w.Visible) return false;
            IList<UiWidget> kids = w.Children;
            for (int i = kids.Count - 1; i >= 0; --i) if (OfferKey(kids[i], vk)) return true;
            return w.OnKeyDown(vk);
        }

        // ------------------------------------------------------------------ 끌어 놓기

        public void BeginDrag(UiWidget source, UiDragPayload p)
        {
            _drag = p;
        }

        public void CancelDrag()
        {
            if (_drag == null) return;
            UiDragPayload p = _drag; _drag = null; _capture = null; Ctx.Pressed = null;
            if (p.Source != null) p.Source.OnDragEnd(p, true, Ctx.PointerX, Ctx.PointerY);       // 취소는 "밖에 놓음"이 아니다
        }

        // ------------------------------------------------------------------ 갱신/그리기

        public void Toast(string text, int argb = UiTheme.Text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (_toasts.Count > 0)
            {
                ToastItem last = _toasts[_toasts.Count - 1];
                if (last.Text == text && last.Argb == argb && Ctx.NowMs - last.Start < 500)
                    return;
            }
            if (_toasts.Count >= MaxToasts) _toasts.RemoveAt(0);
            _toasts.Add(new ToastItem { Text = text, Argb = argb, Start = Ctx.NowMs });
        }

        public int ToastCount { get { return _toasts.Count; } }

        // ------------------------------------------------------------------ 도움말 카드
        // 한 줄 알림(Toast)에는 길어서 글이 잘리는 도움말을 화면 위 가운데에 여러 줄 카드로 보인다. 새 도움말은 이전 것을 대신한다.
        public const long HintBaseMs = 7000, HintPerCharMs = 70, HintFadeMs = 400;
        private string _hint = ""; private long _hintStart, _hintMs;

        /// <summary>도움말 카드를 띄운다(글이 길수록 오래 보인다). 빈 글이면 지운다.</summary>
        public void Hint(string text)
        {
            _hint = text ?? ""; _hintStart = Ctx.NowMs;
            _hintMs = HintBaseMs + HintPerCharMs * _hint.Length;
        }

        public bool HintShown { get { return _hint.Length > 0; } }
        public string HintText { get { return _hint; } }


        public void Update(long nowMs)
        {
            Ctx.NowMs = nowMs;
            for (int i = 0; i < _wins.Count; ++i) _wins[i].UpdateTree(Ctx);
            for (int i = _toasts.Count - 1; i >= 0; --i) if (nowMs - _toasts[i].Start > ToastMs) _toasts.RemoveAt(i);
            if (_hint.Length > 0 && nowMs - _hintStart > _hintMs) _hint = "";

            UiWidget h = Ctx.Hover;
            object key = null;
            if (h != null && _drag == null && _capture == null && _dragWin == null) key = h.TooltipKey(Ctx.PointerX, Ctx.PointerY);
            object full = key == null ? null : new KeyValuePair<UiWidget, object>(h, key);
            if (!Equals(full, _tipKey) || (h != _tipWidget))
            {
                _tipKey = full; _tipSince = nowMs; _tip = null; _tipWidget = h;
            }
            if (key != null && _tip == null && nowMs - _tipSince >= TipDelayMs) _tip = h.BuildTooltip(key);
            if (key == null) _tip = null;
        }

        public UiTooltip CurrentTooltip { get { return _tip; } }

        public void Draw(IUiCanvas c)
        {
            if (Scale == 1f) { DrawLogical(c); return; }
            c.PushScale(Scale, 0, 0);
            try { DrawLogical(c); }
            finally { c.PopScale(); }
        }

        private void DrawLogical(IUiCanvas c)
        {
            long now = Ctx.NowMs;
            c.PushScale(DockScale / Scale, 0, 0);
            try { Dock.Draw(c, DockWidth, now); } finally { c.PopScale(); }
            c.PushScale(TrackerScale / Scale, 0, 0);
            try { Tracker.Draw(c, TrackerWidth); } finally { c.PopScale(); }
            Ctx.FrontWindow = _wins.Count == 0 ? null : _wins[_wins.Count - 1];
            for (int i = 0; i < _wins.Count; ++i)
            {
                UiWindow w = _wins[i];
                if (w.Modal) c.Fill(new UiRect(0, 0, Width, Height), UiTheme.Backdrop);
                float t = Math.Min(1f, (now - w.OpenedMs) / (float)OpenAnimMs);
                bool anim = t < 1f;
                if (anim)
                {
                    float e = 1 - (1 - t) * (1 - t);
                    UiRect r = w.AbsBounds;
                    c.PushScale(0.94f + 0.06f * e, r.CenterX, r.CenterY);
                }
                try { w.Draw(c, Ctx); }
                finally { if (anim) c.PopScale(); }
            }
            DrawDragGhost(c);
            DrawTooltip(c);
            DrawHint(c);
            DrawToasts(c);
        }

        private void DrawDragGhost(IUiCanvas c)
        {
            if (_drag == null) return;
            UiRect r = new UiRect(Ctx.PointerX - 22, Ctx.PointerY - 22, 44, 44);
            UiDraw.SlotFrame(c, r.Inflate(2), true, _drag.Grade, 6);
            c.Icon(_drag.Icon, _drag.ItemId, r.Inset(5, 5, 5, 5), _drag.Grade);
        }

        private void DrawTooltip(IUiCanvas c)
        {
            UiTooltip tip = _tip;
            if (tip == null || tip.Lines.Count == 0) return;
            const float pad = 12;
            if (Width <= 2 * pad + 8 || Height <= 2 * pad + 8) return;
            float maxW = Math.Min(330, Width - 2 * pad - 8);
            float w = 0, h = 0;
            float[] hs = new float[tip.Lines.Count];
            for (int i = 0; i < tip.Lines.Count; ++i)
            {
                UiTipLine l = tip.Lines[i];
                float lw, lh;
                c.Measure(l.Text, new UiTextStyle(l.Size * 1.15f, l.Argb, UiAlign.Left, i == 0, l.Wrap), maxW, out lw, out lh);
                if (lw > maxW) lw = maxW;
                w = Math.Max(w, lw); hs[i] = lh + 4; h += hs[i];
            }
            w += pad * 2; h = Math.Min(Height - 8, h + pad * 2 - 2);
            float x = Ctx.PointerX + 18, y = Ctx.PointerY + 20;
            if (x + w > Width - 4) x = Ctx.PointerX - w - 12;
            if (y + h > Height - 4) y = Ctx.PointerY - h - 12;
            x = Math.Clamp(x, 4, Width - w - 4); y = Math.Clamp(y, 4, Height - h - 4);
            UiRect r = new UiRect(x, y, w, h);
            c.Fill(r.Offset(3, 4), unchecked((int)0x60000000), 8);
            c.Gradient(r, UiTheme.SurfaceRaised, UiTheme.SurfaceInset, 8);
            c.Stroke(r, UiTheme.BorderMetal, 1.2f, 8);
            c.PushClip(r.Inset(pad, pad, pad, pad));
            float cy = y + pad;
            for (int i = 0; i < tip.Lines.Count; ++i)
            {
                UiTipLine l = tip.Lines[i];
                c.Text(l.Text, new UiRect(x + pad, cy, w - pad * 2 + 2, hs[i]), new UiTextStyle(l.Size * 1.15f, l.Argb, UiAlign.Left, i == 0, l.Wrap));
                cy += hs[i];
            }
            c.PopClip();
        }

        private void DrawHint(IUiCanvas c)
        {
            if (_hint.Length == 0 || Width < 48 || Height < 80) return;
            long age = Ctx.NowMs - _hintStart;
            float a = age < 200 ? age / 200f : (age > _hintMs - HintFadeMs ? Math.Max(0f, (_hintMs - age) / (float)HintFadeMs) : 1f);
            float textW = Math.Min(460f, Math.Max(1f, Width - 40f));
            System.Collections.Generic.List<string> lines = UiTextMetrics.Wrap(_hint, 13, textW);
            float lh = UiTextMetrics.LineHeight(13), h = Math.Min(Height - 78, 34 + lines.Count * lh + 12), w = textW + 32;
            UiRect r = new UiRect((Width - w) / 2, 74 - (1 - a) * 6, w, h);
            c.Fill(r.Offset(0, 2), UiTheme.WithAlpha(unchecked((int)0x000000), (int)(90 * a)), 10);
            c.Gradient(r, UiTheme.WithAlpha(UiTheme.SurfaceRaised, (int)(235 * a)), UiTheme.WithAlpha(UiTheme.SurfaceInset, (int)(235 * a)), 10);
            c.Stroke(r, UiTheme.WithAlpha(UiTheme.Gold, (int)(200 * a)), 1.2f, 10);
            c.Text("도움말", new UiRect(r.X + 16, r.Y + 8, 120, 20), new UiTextStyle(12, UiTheme.WithAlpha(UiTheme.Gold, (int)(255 * a)), UiAlign.Left, true));
            c.PushClip(r);
            for (int i = 0; i < lines.Count && 32 + (i + 1) * lh <= h; ++i)
                c.Text(lines[i], new UiRect(r.X + 16, r.Y + 32 + i * lh, textW, lh), new UiTextStyle(13, UiTheme.WithAlpha(UiTheme.Text, (int)(255 * a))));
            c.PopClip();
        }

        private void DrawToasts(IUiCanvas c)
        {
            if (Width < 48 || Height < 40) return;
            float y = Math.Max(8, Height - 150);
            for (int i = _toasts.Count - 1; i >= 0; --i)
            {
                ToastItem t = _toasts[i];
                long age = Ctx.NowMs - t.Start;
                float a = age < 150 ? age / 150f : (age > ToastMs - 400 ? Math.Max(0, (ToastMs - age) / 400f) : 1f);
                int al = (int)(255 * a);
                float tw = Math.Min(Width - 8, UiTextMetrics.Width(t.Text, 14) + 40);
                if (y < 8) break;
                int accent = t.Argb == UiTheme.Bad ? UiTheme.Bad :
                    (t.Argb == UiTheme.Good || t.Argb == UiTheme.SuccessSoft ? UiTheme.SuccessSoft : UiTheme.Gold);
                UiRect r = new UiRect((Width - tw) / 2, y - (1 - a) * 6, tw, 30);
                c.Fill(r.Offset(0, 2), UiTheme.WithAlpha(unchecked((int)0x000000), (int)(90 * a)), 15);
                c.Gradient(r, UiTheme.WithAlpha(UiTheme.SurfaceRaised, (int)(235 * a)), UiTheme.WithAlpha(UiTheme.SurfaceInset, (int)(235 * a)), 15);
                c.Stroke(r, UiTheme.WithAlpha(accent, (int)(200 * a)), 1.4f, 15);
                c.PushClip(r.Inset(8, 0, 8, 0));
                c.Text(t.Text, r, new UiTextStyle(14, UiTheme.WithAlpha(t.Argb, al), UiAlign.Center, true));
                c.PopClip();
                y -= 36;
            }
        }
    }
}
