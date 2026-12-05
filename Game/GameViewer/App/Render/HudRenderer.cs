//***************************************************************************
// HudRenderer.cs : 화면 위에 덮는 정보(상태/체력/스킬바/미니맵/로그/도움말).
//***************************************************************************
using System;
using GameViewer.App.Forest;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Model3D;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;
using Core.Ui;
using Core.Net;

namespace GameViewer.App.Render
{
    public sealed class HudRenderer
    {
        private readonly Resources _res;
        private readonly StringFormat _fmtLeft = new StringFormat();
        private readonly CombatHud _combat;
        private readonly LiveHud _live;
        private readonly WindowsHud _win;
        private readonly TipBox _tip;
        private readonly MiniMapView _mini;
        private readonly AutoButtonHud _auto;
        public HudRenderer(Resources res) { _res = res; _combat = new CombatHud(res); _live = new LiveHud(res); _win = new WindowsHud(res); _tip = new TipBox(res); _mini = new MiniMapView(res); _auto = new AutoButtonHud(res); }

        // 화면 위: 왼쪽 위에 경험치 막대(그 아래 정보 창), 오른쪽 위에 재화.
        // 화면 아래: 가운데 스킬 독(기본 공격 + 스킬 칸), 그 양옆에 체력 구슬(왼쪽)과 MP 구슬(오른쪽). 미니맵은 오른쪽 아래.
        private const float ExpBarX = 10f, ExpBarY = 10f, ExpBarH = 26f;
        /// <summary>경험치바와 그 아래 알림창(정보 패널)이 같이 쓰는 폭.</summary>
        public const float InfoW = 400f;                  // 정보 창 너비
        public const float ExpBarW = InfoW * 0.75f;       // 영웅/판다 경험치바 너비(정보 창의 4분의 3)
        private const float WalletRowH = ExpBarH, WalletColGap = 8f;      // 골드 알약 높이는 경험치바와 같다
        /// <summary>맨 윗줄: 왼쪽에 경험치바, 그 바로 오른쪽에 재화 알약(가로 한 줄)과 도움말 칩, 오른쪽 끝에 창 열기 단추 줄(UiDock).</summary>
        private const float Row2Y = ExpBarY + ExpBarH + 5f, Row2H = 22f, CombatPowerW = 148f, PetBarY = Row2Y + 6f;      // 둘째 줄(판다 경험치 막대, 그 아래 정보 창). 전투력 알약은 첫 줄 재화 알약 오른쪽
        public const float DockTop = ExpBarY, WalletTop = ExpBarY, WalletX = ExpBarX + ExpBarW + 14f;
        /// <summary>보스 체력바를 맨 윗줄(경험치바/재화 줄)보다 이만큼 아래에 둔다.</summary>
        public static float BossDrop { get { return HudTopFrame.Ready ? Math.Max(44f, HudTopFrame.LastBottom + 8f - 60f) : 44f; } }       // 윗줄 틀이 있으면 그 아래로
        /// <summary>왼쪽 위 틀 그림(HudTopFrame)으로 윗줄을 그리는가(전투 중이고 그림이 있을 때).</summary>
        /// <summary>틀 안의 숫자용 굵은 글씨: 틀 배율에 맞춘 크기에서 시작해 홈 폭에 들어갈 때까지 0.5pt 씩 줄인다.</summary>
        private Font FitBold(IGfx g, string txt, float width, ViewState v)
        {
            float pt = Math.Clamp(HudTopFrame.Scale(v) * 26f, 8f, 18f);
            Font f = LevelFont(pt);
            while (g.MeasureString(txt, f).Width > width && f.Size > 6f) f = LevelFont(f.Size - 0.5f);
            return f;
        }
        private static bool TopFrameOn(ViewerSession s) { return HudTopFrame.Ready && s.State == SessionState.InZone && s.World.Self != null; }
        private float _walletEndX = WalletX;                              // 마지막으로 그린 재화 알약의 오른쪽 끝(도움말 칩이 그 옆에 붙는다)

        /// <summary>보스 체력바가 놓일 가로 구간: 화면 가로 중앙을 중심으로, 왼쪽 경험치바/정보 창과 오른쪽 재화 표시에 닿지 않는 만큼.</summary>
        public static void BossArea(ViewState v, out float left, out float right)
        {
            float cx = v.Width / 2f;
            float half = Math.Max(150f, Math.Min(cx - (10f + InfoW + 24f), v.Width - 36f - cx));      // 재화는 윗줄로 올라가 보스바와 y 가 겹치지 않는다
            left = cx - half; right = cx + half;
        }
        private const float Slot = 56f, SlotGap = 6f, BasicGap = 12f, OrbR = 44f;

        /// <summary>스킬 칸 한 변의 길이(틀 그림이 있으면 그 구멍에 맞춘 값).</summary>
        /// <summary>화면에 놓이는 스킬 칸 수(기본 공격 칸은 따로). 틀 그림은 칸이 9개(기본 공격 + 스킬 8)라서 그 안에서만 보인다.</summary>
        public static int MaxSkillSlots { get { return HudFrame.Ready ? HudFrame.SkillHoleCount - 1 : 9; } }

        public static float SlotSize(ViewState v) { return HudFrame.Ready ? HudFrame.SkillSlot(v, 0).Width : Slot; }

        private static float StripWidth(int n) { return (n + 1) * Slot + n * SlotGap + (n > 0 ? BasicGap - SlotGap : 0f); }

        /// <summary>스킬바 칸 i (0 = 기본 공격, 1.. = 스킬)의 화면 영역. 기본 공격 칸만 조금 떨어져 있다. 그리기와 툴팁·끌기 판정이 같은 값을 쓴다.</summary>
        public static RectangleF SkillSlotRect(ViewState v, int skillCount, int i)
        {
            if (HudFrame.Ready) return HudFrame.SkillSlot(v, i);                    // 틀 그림의 칸 10개(0 = 기본 공격)
            int n = Math.Min(MaxSkillSlots, skillCount);
            float x0 = (float)Math.Floor((v.Width - StripWidth(n)) / 2);
            return new RectangleF(x0 + i * (Slot + SlotGap) + (i > 0 ? BasicGap - SlotGap : 0f), v.Height - 80, Slot, Slot);
        }

        /// <summary>자동 전투 단추의 가운데(체력 구슬 왼쪽 옆, 구슬과 같은 높이). 그리기와 누름 판정이 같은 값을 쓴다.</summary>
        public static void AutoButtonCenter(ViewState v, int skillCount, out float cx, out float cy)
        {
            if (HudFrame.Ready) { float ar; HudFrame.Auto(v, out cx, out cy, out ar); return; }
            RectangleF first = SkillSlotRect(v, skillCount, 0);
            GameViewer.Core.Logic.AutoButton.Center(first.Left - 12f - 2f * OrbR + 16f, first.Top + Slot / 2f, out cx, out cy);
        }

        /// <summary>자동 전투 단추를 보이고 누를 수 있는 때(전투 중이고 월드맵/영웅 선택/존 변경 창이 닫혀 있다).</summary>
        public static bool AutoButtonShown(ViewerSession s, ViewState v)
        {
            return s.State == SessionState.InZone && s.World.Self != null && !v.MapOpen && !v.HeroSelectOpen && !v.ZoneSelectOpen;
        }

        /// <summary>하단 독(자동 전투 단추 왼쪽 끝)의 x. 왼쪽 아래 로그 창이 이 앞까지만 쓴다.</summary>
        public static float DockLeft(ViewState v, int skillCount) { if (HudFrame.Ready) return HudFrame.LeftEdge(v) - 6f; return SkillSlotRect(v, skillCount, 0).Left - 12f - 2f * OrbR + 16f - GameViewer.Core.Logic.AutoButton.Span - 6f; }

        /// <summary>사각형 네 모서리에 금빛 꺾쇠 장식을 그린다.</summary>
        public static void Corners(IGfx g, Resources res, RectangleF r, float len, Color c)
        {
            Pen p = res.Pen(c, 2f);
            g.DrawLines(p, new PointF[] { new PointF(r.X, r.Y + len), new PointF(r.X, r.Y), new PointF(r.X + len, r.Y) });
            g.DrawLines(p, new PointF[] { new PointF(r.Right - len, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, r.Y + len) });
            g.DrawLines(p, new PointF[] { new PointF(r.X, r.Bottom - len), new PointF(r.X, r.Bottom), new PointF(r.X + len, r.Bottom) });
            g.DrawLines(p, new PointF[] { new PointF(r.Right - len, r.Bottom), new PointF(r.Right, r.Bottom), new PointF(r.Right, r.Bottom - len) });
        }

        /// <summary>미니맵 영역(화면 좌표, 오른쪽 아래). 클릭 이동에도 쓴다.</summary>
        public const float MiniMapHeader = 34f;
        public const float MiniMapFooter = 0f;

        public static RectangleF MiniMapRect(GameData d, ViewState v)
        {
            float size = Math.Max(1f, Math.Min(180f, Math.Min(v.Width - 24f, Math.Min(v.Height * 0.30f, v.Height - MiniMapHeader - MiniMapFooter - 24f))));
            float ww = d.WorldMaxX - d.WorldMinX, wh = d.WorldMaxY - d.WorldMinY;
            float k = size / Math.Max(1f, Math.Max(ww, wh));
            return new RectangleF((float)Math.Floor(v.Width - ww * k - 12f), (float)Math.Floor(v.Height - wh * k - 12f - MiniMapFooter), ww * k, wh * k);
        }

        public static RectangleF MiniMapPanelRect(RectangleF map)
        {
            float width = Math.Max(120f, map.Width);
            return new RectangleF(map.Right - width, map.Y - MiniMapHeader - 5f, width, map.Height + MiniMapHeader + 5f + MiniMapFooter);
        }

        /// <summary>접속/로그인/입장 진행 안내만 그린다(월드 없이 시작 배경 위에 얹을 때).</summary>
        public void DrawConnectionOverlay(IGfx g, ViewerSession s, ViewState v, long now) { _live.DrawConnection(g, s, v, now); }

        public void Draw(IGfx g, ViewerSession s, AutoPilot pilot, ViewState v, long now)
        {
            _mouseX = v.MouseX; _mouseY = v.MouseY;
            HudTopFrame.Active = HudTopFrame.Ready && s.State == SessionState.InZone && s.World.Self != null;
            DrawInfoPanel(g, s, pilot, v, now);
            DrawMiniMap(g, s, v, now);
            if (s.State == SessionState.InZone && s.World.Self != null)
            {
                if (HudFrame.Ready) HudFrame.Draw(g, _res, v);                      // 틀 그림이 있으면 그것을 먼저 깔고 구슬/칸 내용을 구멍 자리에 그린다
                DrawSelfBar(g, s, v, now);
                DrawSkillBar(g, s, v, now);
                DrawPotions(g, s, v, now);
                if (AutoButtonShown(s, v)) _auto.Draw(g, s, v, pilot, now);
                DrawSlotDrag(g, s, v);
            }
            if (s.State == SessionState.InZone && s.World.Self != null) { if (HudTopFrame.Ready) HudTopFrame.Draw(g, v); DrawExpBar(g, s, v, now); DrawPetBar(g, s, v, now); SpawnCoins(s, now); DrawWallet(g, s, v, now); DrawCombatPower(g, s, v, now); DrawCoins(g, s, v, now); }
            _combat.Draw(g, s, v, now);
            if (s.State == SessionState.InZone) _live.DrawCombo(g, s, v, now);
           
            if (v.LogMode == 0) DrawLog(g, s, v, now);
            else if (v.LogMode == 1) _win.DrawLogPanel(g, s, v, now);
           
            if (s.State == SessionState.InZone) { DrawPickupToasts(g, s, v, now); DrawBagFlies(g, v, now); }
            DrawHelpHint(g, s, v);
            if (v.ShowHelp) DrawHelp(g, v);
           
            if (v.HeroSelectOpen) DrawHeroSelect(g, s, v);
            if (v.ZoneSelectOpen) DrawZoneSelect(g, s, v);
            if (v.MapOpen && s.State == SessionState.InZone) _win.DrawWorldMap(g, s, v, now);
            if (s.State == SessionState.InZone && s.World.Self != null) { DrawSkillTip(g, s, v, now); DrawPotionTip(g, s, v, now); }
            _live.DrawConnection(g, s, v, now);
            _live.DrawIntro(g, s, v, now);
            _live.DrawRegionBanner(g, s, v, now);
        }

        // ------------------------------------------------------------------ 영웅 선택 창 (H)

        private const float HeroRowH = 74f, HeroPanelW = 520f;

        /// <summary>3D 숲이 켜져 있으면 목록을 오른쪽으로 비켜 서서 왼쪽에 영웅이 서 있게 하고, 아니면 예전처럼 가운데에 둔다.</summary>
        private static float HeroPanelX(ViewState v)
        {
            if (!ForestBackdrop.Enabled || !ForestBackdrop.IsReady) return (v.Width - HeroPanelW) / 2;
            return Math.Max(8f, v.Width - HeroPanelW - 36f);
        }

        /// <summary>
        /// 영웅 선택 중이면 이번 그리기의 3D 숲 위에 고른 영웅을 세우도록 부탁해 둔다(ForestBackdrop.Draw 보다 먼저 부른다).
        /// 영웅 템플릿 1~4 가 전사/궁수/마법사/창기사이다. 그 밖의 번호는 영웅 없이 숲만 보인다.
        /// </summary>
        private static void RequestHeroBackdrop(ViewerSession s, ViewState v)
        {
            if (!v.HeroSelectOpen || !ForestBackdrop.IsReady) return;
            List<uint> ids = s.Data.HeroIds();
            if (ids.Count == 0) return;
            uint id = ids[Math.Max(0, Math.Min(ids.Count - 1, v.HeroSelectIndex))];
            if (id < 1 || id > 4) return;
            float cx = HeroPanelX(v) * 0.5f;                                   // 목록 왼쪽 빈 공간의 가운데
            ForestBackdrop.ShowHero((int)id - 1, cx / Math.Max(1, v.Width) * 2f - 1f);
        }

        /// <summary>영웅 선택 창의 줄 i 의 화면 영역. 마우스 클릭 판정에도 쓴다.</summary>
        public static RectangleF HeroRowRect(ViewState v, int count, int i)
        {
            float h = 64 + count * HeroRowH + 34;
            float x = HeroPanelX(v), y = Math.Max(10, (v.Height - h) / 2);
            return new RectangleF(x + 12, y + 52 + i * HeroRowH, HeroPanelW - 24, HeroRowH - 6);
        }

        private const float ZoneRowH = 30f, ZonePanelW = 380f;

        /// <summary>존 변경 창의 줄 i 의 화면 영역. 마우스 클릭 판정에도 쓴다.</summary>
        public static RectangleF ZoneRowRect(ViewState v, int count, int i)
        {
            float h = 60 + count * ZoneRowH + 34;
            float x = (v.Width - ZonePanelW) / 2, y = Math.Max(10, (v.Height - h) / 2);
            return new RectangleF(x + 12, y + 48 + i * ZoneRowH, ZonePanelW - 24, ZoneRowH - 4);
        }

        private void DrawZoneSelect(IGfx g, ViewerSession s, ViewState v)
        {
            uint[] zones = v.ZoneTerrainPick ? ZoneTheme.TerrainZones : ZoneTheme.Zones;
            g.FillRectangle(_res.Brush(150, 0, 0, 0), 0, 0, v.Width, v.Height);
            float h = 60 + zones.Length * ZoneRowH + 34;
            float x = (v.Width - ZonePanelW) / 2, y = Math.Max(10, (v.Height - h) / 2);
            Card(g, _res, x, y, ZonePanelW, h, 240);
            _res.OutlinedText(g, v.ZoneTerrainPick ? "시험장 지형 선택" : "존 변경", _res.Big, Color.FromArgb(255, 226, 130), x + 18, y + 24, _leftMid);
            int sel = Math.Max(0, Math.Min(zones.Length - 1, v.ZoneSelectIndex));
            for (int i = 0; i < zones.Length; ++i)
            {
                RectangleF rc = ZoneRowRect(v, zones.Length, i);
                bool cur = v.ZoneTerrainPick ? (s.ZoneId == ZoneTheme.TestZone && zones[i] == ZoneTheme.TestTerrain) : zones[i] == s.ZoneId;
                Row(g, _res, rc, i == sel || (v.MouseX >= 0 && rc.Contains(v.MouseX, v.MouseY)));
                g.DrawString(v.ZoneTerrainPick ? "지형 " + zones[i] : "존 " + zones[i], _res.Bold, _res.Brush(Color.FromArgb(255, 245, 210)), new RectangleF(rc.X + 12, rc.Y, 80, rc.Height), _leftMid);
                g.DrawString((v.ZoneTerrainPick ? ZoneTheme.TerrainName(zones[i]) : ZoneTheme.NameOf(zones[i])), _res.Normal, _res.Brush(Color.FromArgb(222, 232, 222)), new RectangleF(rc.X + 96, rc.Y, rc.Width - 190, rc.Height), _leftMid);
                uint need = v.ZoneTerrainPick ? 0u : s.Data.MinLevelOf(zones[i]);
                if (need != 0 && !cur)
                {
                    bool locked = v.EnforceZoneLevel && s.World.MyLevel < need;
                    g.DrawString("Lv " + need + (locked ? " 필요" : " 이상"), _res.Small, _res.Brush(locked ? Color.FromArgb(255, 150, 140) : Color.FromArgb(170, 180, 170)), new RectangleF(rc.Right - 110, rc.Y, 98, rc.Height), _rightMid);
                }
                if (cur) g.DrawString("현재", _res.Small, _res.Brush(Color.FromArgb(150, 240, 160)), new RectangleF(rc.Right - 80, rc.Y, 68, rc.Height), _rightMid);
            }
            g.DrawString("↑↓ / 1~9 선택     Enter 또는 클릭: " + (v.ZoneTerrainPick ? "그 지형으로 시험장 입장" : "그 존으로 이동") + "     " + KeyBindings.KeyName(v.Settings.Keys.Get(BindAction.ZoneSelect)) + " / Esc: 닫기", _res.Small, _res.Brush(Color.FromArgb(200, 210, 200)), x + 16, y + h - 24);
        }

        private void DrawHeroSelect(IGfx g, ViewerSession s, ViewState v)
        {
            List<uint> ids = s.Data.HeroIds();
            // 배경 우선순위: 3D 숲(영웅이 서 있다) > 사용자가 둔 Assets/backdrop 이미지 > 어둡게만
            RequestHeroBackdrop(s, v);
            bool lit = ForestBackdrop.Draw(g, v.Width, v.Height) == ForestResult.Drawn || Backdrop.Draw(g, v.Width, v.Height);
            g.FillRectangle(_res.Brush(lit ? 40 : 150, 0, 0, 0), 0, 0, v.Width, v.Height);                                      // 배경이 있으면 살짝만 어둡게
            float h = 64 + ids.Count * HeroRowH + 34;
            float x = HeroPanelX(v), y = Math.Max(10, (v.Height - h) / 2);
            Card(g, _res, x, y, HeroPanelW, h, 240);
            _res.OutlinedText(g, "영웅 선택", _res.Big, Color.FromArgb(255, 226, 130), x + 18, y + 26, _leftMid);
            if (ids.Count == 0)
            {
                g.DrawString("GameData 에 Hero 시트가 없습니다", _res.Normal, _res.Brush(Color.FromArgb(255, 160, 150)), x + 16, y + 56);
                return;
            }
            int sel = Math.Max(0, Math.Min(ids.Count - 1, v.HeroSelectIndex));
            for (int i = 0; i < ids.Count; ++i)
            {
                HeroRow r = s.Data.Hero(ids[i]);
                RectangleF rc = HeroRowRect(v, ids.Count, i);
                bool cur = ids[i] == s.HeroId;
                Row(g, _res, rc, i == sel || (v.MouseX >= 0 && rc.Contains(v.MouseX, v.MouseY)));
                Color accent = WorldRenderer.HeroColor(ids[i]);
                g.FillEllipse(_res.Brush(accent), rc.X + 10, rc.Y + 12, 36, 36);
                g.DrawEllipse(_res.Pen(200, 255, 255, 255, 1.4f), rc.X + 10, rc.Y + 12, 36, 36);
                g.DrawString((i + 1).ToString(), _res.Bold, _res.Brush(Color.White), new RectangleF(rc.X + 10, rc.Y + 12, 36, 36), _res.Center);
                g.DrawString(r.Name, _res.Bold, _res.Brush(Color.FromArgb(255, 245, 210)), rc.X + 56, rc.Y + 4);
                if (cur) g.DrawString("현재", _res.Small, _res.Brush(Color.FromArgb(150, 240, 160)), new RectangleF(rc.Right - 70, rc.Y + 4, 60, 18), _rightMid);
                g.DrawString("체력 " + r.MaxHp + "  공격 " + r.Attack + "  방어 " + r.Defense + "  사거리 " + r.AttackRange.ToString("0.#") + "  속도 " + r.Speed.ToString("0.#"),
                    _res.Small, _res.Brush(Color.FromArgb(215, 225, 215)), rc.X + 56, rc.Y + 26);
                List<uint> sk = s.Data.SkillsOf(ids[i]);
                string names = "";
                for (int k = 0; k < sk.Count && k < 6; ++k) names += (k > 0 ? ", " : "") + s.Data.SkillName(sk[k]);
                g.DrawString(sk.Count > 0 ? "스킬: " + names : "스킬 없음", _res.Small, _res.Brush(Color.FromArgb(180, 200, 255)), rc.X + 56, rc.Y + 44);
            }
            g.DrawString("↑↓ / 1~9 선택     Enter 또는 클릭: 이 영웅으로 다시 접속     H / Esc: 닫기", _res.Small, _res.Brush(Color.FromArgb(200, 210, 200)), x + 16, y + h - 24);
        }

        /// <summary>전투 화면 패널의 공통 모양: 어두운 청색 그라데이션 + 금빛 테두리 + 모서리 꺾쇠. 정보 창, 도움말, 존/영웅 선택, 로그 창이 모두 이것을 쓴다.</summary>
        public static void Card(IGfx g, Resources res, float x, float y, float w, float h, int alpha = 215)
        {
            using (GraphicsPath shadow = P.RoundPath(x + 2f, y + 3f, w, h, 9f)) g.FillPath(res.Brush(70, 0, 0, 0), shadow);
            using (GraphicsPath pp = P.RoundPath(x, y, w, h, 8f))
            {
                using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x, y - 1, w, h + 2), Color.FromArgb(alpha, 24, 32, 50), Color.FromArgb(alpha, 8, 11, 20), 90f))
                    g.FillPath(bg, pp);
                g.DrawPath(res.Pen(170, 214, 186, 110, 1.2f), pp);
            }
            Corners(g, res, new RectangleF(x + 2f, y + 2f, w - 4f, h - 4f), 8f, Color.FromArgb(230, 240, 206, 120));
        }

        /// <summary>목록 줄 하나: 둥근 바탕, 선택된 줄은 금빛 테두리와 밝은 바탕.</summary>
        public static void Row(IGfx g, Resources res, RectangleF r, bool selected)
        {
            using (GraphicsPath rp = P.RoundPath(r.X, r.Y, r.Width, r.Height, 6f))
            {
                g.FillPath(res.Brush(selected ? Color.FromArgb(120, 96, 140, 110) : Color.FromArgb(60, 255, 255, 255)), rp);
                g.DrawPath(res.Pen(selected ? Color.FromArgb(235, 240, 206, 120) : Color.FromArgb(70, 200, 220, 190), selected ? 1.4f : 1f), rp);
            }
        }

        /// <summary>단축키 칩(금빛 작은 단추 모양)을 (x, y) 에 그리고 오른쪽 끝 x 를 돌려준다. 높이는 h.</summary>
        private float KeyChip(IGfx g, string key, float x, float y, float h, bool soft = false)
        {
            float w = Math.Max(h, g.MeasureString(key, _res.Bold).Width + 12f);
            using (GraphicsPath kb = P.RoundPath(x, y, w, h, 6f))
            {
                using (LinearGradientBrush kg = GfxBrush.Linear(new RectangleF(x, y - 1, w, h + 2), soft ? Color.FromArgb(255, 120, 138, 164) : Color.FromArgb(255, 246, 214, 130), soft ? Color.FromArgb(255, 58, 70, 92) : Color.FromArgb(255, 176, 128, 44), 90f))
                    g.FillPath(kg, kb);
                g.DrawPath(_res.Pen(220, soft ? 190 : 255, soft ? 206 : 240, soft ? 228 : 190, 1f), kb);
            }
            g.DrawString(key, _res.Bold, _res.Brush(soft ? Color.FromArgb(246, 250, 255) : Color.FromArgb(40, 26, 8)), new RectangleF(x, y, w, h), _res.Center);
            return x + w;
        }

        /// <summary>왼쪽 위 정보 줄(경험치 막대, 판다 막대, 정보 카드)이 끝나는 y. 그 아래에 추적창 같은 것을 둔다.</summary>
        public static float LeftStackBottom { get; private set; } = PetBarY + ExpBarH;
        /// <summary>정보 카드의 닫기 단추 영역(카드가 없으면 빈 영역). 누름 판정은 GameCanvas 가 한다.</summary>
        public static RectangleF InfoCloseRect { get; private set; }

        private void DrawInfoPanel(IGfx g, ViewerSession s, AutoPilot pilot, ViewState v, long now)
        {
            LeftStackBottom = TopFrameOn(s) ? HudTopFrame.Bottom(v) : PetBarY + ExpBarH; InfoCloseRect = RectangleF.Empty;
            if (!v.ShowInfo) return;
            WorldModel w = s.World;
            int players = 0, monsters = 0, dead = 0;
            foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
            {
                if (kv.Value.IsMonster) ++monsters; else ++players;
                if (kv.Value.Dead) ++dead;
            }
            float x = 10, y = TopFrameOn(s) ? HudTopFrame.Bottom(v) + 8f : PetBarY + ExpBarH + 12f;          // 판다 경험치 막대(틀) 아래(원판 그림자까지 비운다)
            List<string> lines = new List<string>();
            lines.Add(s.StatusText);
            if (w.Self != null)
            {
                float px, py; w.Self.PosAt(now, out px, out py);
                lines.Add("영웅 " + s.Data.HeroName(s.HeroId) + "  전투력 " + (w.MyCombatPower > 0 ? w.MyCombatPower.ToString("N0") : "-") + "  위치 (" + px.ToString("0.0") + ", " + py.ToString("0.0") + ")");
            }
            lines.Add("시야 내 플레이어 " + players + " / 몬스터 " + monsters + (dead > 0 ? " (시체 " + dead + ")" : ""));
            lines.Add("처치 " + w.KillsBySelf + "  사망 " + w.SelfDeaths + "  준 피해 " + w.DamageDealtBySelf + "  받은 피해 " + w.DamageTakenBySelf);
            lines.Add("자동 전투: " + (pilot.Mode == PilotMode.Auto ? "ON" : (pilot.Mode == PilotMode.Chase ? "추적" : "OFF")) + (pilot.Note.Length > 0 ? "  [" + pilot.Note + "]" : ""));
            if (v.Settings.ShowFps)
                lines.Add("FPS " + v.Fps.ToString("0") + (v.FrameMs > 0 ? " (그리기 " + v.FrameMs.ToString("0.0") + "ms)" : "") + "  수신 " + (s.Net.BytesIn / 1024) + "KB  패킷 " + w.PacketCount + (w.UnknownPacketCount + w.MalformedPacketCount > 0 ? "  (미상 " + w.UnknownPacketCount + "/불량 " + w.MalformedPacketCount + ")" : ""));
            if (v.Settings.ShowFps)
            {
                if (v.MapPerfActive)
                    lines.Add("맵 후보 " + v.MapCandidateCount + " / 표시 " + v.MapVisibleCount + "  검색 " + v.MapCollectMs.ToString("0.000") + "ms");
                if (v.PerfTiming != null) lines.Add(v.PerfTiming);
                if (v.PerfMemory != null) lines.Add(v.PerfMemory);
                if (v.PerfReadback != null) lines.Add(v.PerfReadback);
                if (v.PerfScene != null) lines.Add(v.PerfScene);
                PingMeter pm = w.Ping;
                string[] qn = { "좋음", "보통", "나쁨" };
                lines.Add(pm.HasSample
                    ? "핑 " + pm.LastMs + "ms  (평균 " + pm.AvgMs + " / 최대 " + pm.MaxMs + ")  " + qn[pm.Quality] + (pm.Lost > 0 ? "  손실 " + pm.Lost : "")
                    : "핑 측정 중..." + (pm.Lost > 0 ? "  손실 " + pm.Lost : ""));
            }

            float h = 10 + lines.Count * 17 + 4, wd = Math.Max(1f, Math.Min(InfoW, v.Width - 20f));
            Card(g, _res, x, y, wd, h);
            LeftStackBottom = y + h;
            InfoCloseRect = new RectangleF(x + wd - 24f, y + 5f, 17f, 17f);
            float ty = y + 5;
            for (int i = 0; i < lines.Count; ++i)
            {
                Color c = i == 0 ? Color.FromArgb(255, 226, 130) : Color.FromArgb(228, 236, 232);
                if (lines[i].StartsWith("자동 전투: ON", StringComparison.Ordinal)) c = Color.FromArgb(150, 240, 160);
                RectangleF lr = new RectangleF(x + 16, ty, wd - 24 - (i == 0 ? 26 : 0), 17);          // 첫 줄은 닫기 단추를 피한다
                g.DrawString(lines[i], _res.Normal, _res.Brush(Color.FromArgb(150, 0, 0, 0)), new RectangleF(lr.X + 1, lr.Y + 1, lr.Width, lr.Height), _trim);
                g.DrawString(lines[i], _res.Normal, _res.Brush(c), lr, _trim);
                if (i == 0)
                {
                    g.FillPolygon(_res.Brush(240, 255, 226, 130), new PointF[] { new PointF(x + 8, ty + 8), new PointF(x + 12, ty + 4), new PointF(x + 16 - 0.5f, ty + 8), new PointF(x + 12, ty + 12) });
                    using (LinearGradientBrush dv = GfxBrush.Linear(new RectangleF(x + 10, ty + 19, wd - 20, 2f), Color.FromArgb(200, 240, 206, 120), Color.FromArgb(0, 240, 206, 120), 0f))
                        g.FillRectangle(dv, x + 10, ty + 20, wd - 20, 1.5f);
                    ty += 4;
                }
                ty += 17;
            }
            Ui.CloseButton(g, _res, InfoCloseRect, v.HasMouse && InfoCloseRect.Contains(v.MouseX, v.MouseY), Color.FromArgb(222, 188, 112));
        }

        private float _helpHintBottom = 40f;
        private readonly StringFormat _trim = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        private bool _hasMp;
        private int _mp;

        /// <summary>하단 독의 양옆 구슬(체력/MP), 시전 막대, 상태 효과 줄, 사망 안내.</summary>
        private void DrawSelfBar(IGfx g, ViewerSession s, ViewState v, long now)
        {
            Entity e = s.World.Self;
            WorldModel wm = s.World;
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            RectangleF first = SkillSlotRect(v, count, 0), last = SkillSlotRect(v, count, n);
            float left = first.Left, right = last.Right, mid = (left + right) / 2f, top = first.Top, cy = top + SlotSize(v) / 2f;
            float above = HudFrame.Ready ? Math.Min(top, HudFrame.Top(v)) : top;                // 시전 막대/상태 줄은 틀이 있으면 틀 위에 놓는다
            float ratio = e.MaxHp > 0 ? Math.Max(0f, Math.Min(1f, e.Hp / (float)e.MaxHp)) : 0f;
            float ghost = e.MaxHp > 0 ? Math.Max(ratio, Math.Min(1f, e.GhostHp / (float)e.MaxHp)) : ratio;

            if (e.Casting && e.CastTimeMs > 0 && !e.Dead)
            {
                float cp = Math.Max(0f, Math.Min(1f, (now - e.CastStartMs) / (float)e.CastTimeMs));
                float cw = Math.Max(220f, (right - left) * 0.8f), cx = mid - cw / 2f, cby = above - 34f;
                Ui.HpBar(g, _res, cx, cby, cw, 12, cp, cp, Color.FromArgb(214, 170, 255), Color.FromArgb(112, 60, 190), true);
                _res.OutlinedText(g, s.Data.SkillName(e.CastSkillId), _res.Small, Color.White, mid, cby - 12f, _res.Center);
            }
            if (e.Dead) _res.OutlinedText(g, "사망 - 부활 대기", _res.Bold, Color.FromArgb(255, 150, 140), mid, above - 22f, _res.Center);
            _live.DrawStatusRow(g, s.Data, e, left, above - 84f, 26f, 9, now, false);

            Color ct, cb;
            if (e.Dead) { ct = Color.FromArgb(120, 120, 124); cb = Color.FromArgb(50, 50, 56); }
            else Ui.HpColors(ratio, out ct, out cb);
            float hpX = left - 12f - OrbR + 16f, mpX = right + 12f + OrbR - 16f, hpY = cy, mpY = cy, hpR = OrbR, mpR = OrbR;
            if (HudFrame.Ready)                                                                  // 틀 그림의 구슬 구멍. 구슬 안쪽 반지름이 구멍과 같도록 테두리 두께(5)만큼 더한다
            {
                float orr; HudFrame.Orb(v, true, out hpX, out hpY, out orr); hpR = orr + 5f;
                HudFrame.Orb(v, false, out mpX, out mpY, out orr); mpR = orr + 5f;
            }
            int pend = PendingHeal.Of(wm, now);
            float pratio = e.MaxHp > 0 ? Math.Min(1f, ratio + pend / (float)e.MaxHp) : ratio;
            DrawOrb(g, hpX, hpY, hpR, ratio, ghost, ct, cb, "HP", e.Dead ? "0" : e.Hp.ToString("N0"), !e.Dead && ratio < 0.3f, now, pratio, OrbSurge(0, ratio, wm, now));
            if (pend > 0) _res.OutlinedText(g, "+" + pend, _res.Small, Color.FromArgb(150, 255, 160), hpX, hpY - hpR - 9f, _res.Center);
            if (wm.MyMaxMp > 0)
            {
                float mr = Math.Max(0f, Math.Min(1f, wm.MyMp / (float)wm.MyMaxMp));
                DrawOrb(g, mpX, mpY, mpR, mr, mr, Color.FromArgb(126, 196, 255), Color.FromArgb(34, 74, 214), "MP", wm.MyMp.ToString("N0"), false, now, 0f, OrbSurge(1, mr, wm, now));
            }
        }

        /// <summary>
        /// 라이브 게임식 구슬: 금속 테두리 안에 액체가 비율만큼 차 있고 윗면이 출렁인다. ghost(> ratio)는 방금 줄어든 만큼을 희게 잠깐 보여 준다.
        /// danger 면 바깥 테두리가 붉게 맥동한다.
        /// </summary>
        /// <summary>물약을 쓴 직후의 출렁임 세기. 쓰기 시작한 순간의 비율을 기억해 두어 "찬 만큼"을 초록으로 훑어 보여 준다.</summary>
        private float OrbSurge(int k, float ratio, WorldModel wm, long now)
        {
            float sg = PotionFx.Surge(now - wm.PotionUseMs[k]);
            if (sg > 0f && !_orbSurging[k]) _orbBase[k] = ratio;
            _orbSurging[k] = sg > 0f;
            return sg;
        }

        private void DrawOrb(IGfx g, float cx, float cy, float r, float ratio, float ghost, Color top, Color bot, string tag, string value, bool danger, long now, float pending = 0f, float surge = 0f, float gainFrom = -1f)
        {
            if (surge > 0f && gainFrom < 0f) gainFrom = _orbBase[tag == "HP" ? 0 : 1];
            float ri = r - 5f;
            ratio = Math.Max(0f, Math.Min(1f, ratio));
            ghost = Math.Max(ratio, Math.Min(1f, ghost));
            pending = Math.Max(0f, Math.Min(1f, pending));
            if (danger)
            {
                int a = 50 + (int)(90 * (0.5 + 0.5 * Math.Sin(now / 160.0)));
                g.DrawEllipse(_res.Pen(a, 255, 60, 50, 6f), cx - r - 3, cy - r - 3, (r + 3) * 2, (r + 3) * 2);
            }
            if (!HudFrame.Ready) BarArt.OrbRing(g, _res, cx, cy, r);                              // 틀 그림이 있으면 틀의 링이 그 역할을 한다
            g.FillEllipse(_res.Brush(255, 8, 10, 16), cx - ri, cy - ri, ri * 2, ri * 2);
            GfxState st = g.Save();
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddEllipse(cx - ri, cy - ri, ri * 2, ri * 2);
                g.SetClip(clip, CombineMode.Intersect);
            }
            float bottom = cy + ri, hh = ri * 2f;
            if (ghost > ratio)
            {
                float gy = bottom - hh * ghost;
                g.FillRectangle(_res.Brush(120, 255, 255, 255), cx - ri, gy, ri * 2, bottom - gy);
            }
            if (pending > ratio)                                                    // 회복 예정: 현재 체력 위로 초록빛이 숨 쉰다
            {
                float py = bottom - hh * pending;
                g.FillRectangle(_res.Brush((int)(70 + 50 * (0.5 + 0.5 * Math.Sin(now / 240.0))), 110, 255, 150), cx - ri, py, ri * 2, bottom - py);
            }
            if (ratio > 0f)
            {
                float ly = bottom - hh * ratio;
                RectangleF lr = new RectangleF(cx - ri, ly - 3f, ri * 2, bottom - ly + 3f);
                using (LinearGradientBrush lb = GfxBrush.Linear(new RectangleF(lr.X, lr.Y, lr.Width, lr.Height + 1f), top, bot, 90f))
                    g.FillRectangle(lb, lr);
                PointF[] wave = new PointF[13];
                float amp = 2.2f + 5.5f * surge;                                              // 마신 직후엔 물결이 크게 출렁인다
                for (int i = 0; i < wave.Length; ++i)
                    wave[i] = new PointF(cx - ri + ri * 2f * i / (wave.Length - 1), ly + (float)Math.Sin(now / (260.0 - 120.0 * surge) + i * 0.9) * amp);
                // A restrained second reflection gives the liquid depth without changing its level.
                if (ratio < 0.995f)
                {
                    g.DrawLines(_res.Pen(65, 8, 20, 25, 3f), wave);
                    g.DrawLines(_res.Pen(165, 230, 255, 250, 1.2f), wave);
                }
                float shine = Math.Min(ri * 0.7f, bottom - ly);
                if (shine > 2f)
                {
                    using (LinearGradientBrush glow = GfxBrush.Linear(new RectangleF(cx - ri, bottom - shine, ri * 2f, shine), Color.FromArgb(0, top), Color.FromArgb(90, top), LinearGradientMode.Vertical))
                        g.FillRectangle(glow, cx - ri, bottom - shine, ri * 2f, shine);
                }
                BarArt.Bubbles(g, _res, cx, ri, ly, bottom, now);
                if (surge > 0f)
                {
                    if (gainFrom >= 0f && gainFrom < ratio)                                   // 찬 만큼을 초록 띠가 훑고 지나간다
                    {
                        float gy0 = bottom - hh * ratio, gy1 = bottom - hh * gainFrom;
                        g.FillRectangle(_res.Brush((int)(120 * surge), 120, 255, 160), cx - ri, gy0, ri * 2, gy1 - gy0);
                    }
                    float sweep = bottom - (bottom - ly) * (1f - surge) * 1.0f;               // 빛줄기가 바닥에서 수면까지 올라간다
                    g.FillRectangle(_res.Brush((int)(140 * surge), 255, 255, 240), cx - ri, Math.Max(ly, sweep - 5f), ri * 2, 5f);
                    for (int i = 0; i < 7; ++i)                                               // 거품이 더 많이 솟는다
                    {
                        double ph = (now / 700.0 + i * 0.29) % 1.0;
                        float by = bottom - (float)ph * (bottom - ly), bx = cx - ri * 0.6f + ri * 1.2f * (float)((i * 0.43) % 1.0);
                        g.DrawEllipse(_res.Pen((int)(170 * surge), 255, 255, 255, 1.2f), bx - 2f, by - 2f, 4f, 4f);
                    }
                }
            }
            g.Restore(st);
            BarArt.OrbGlass(g, _res, cx, cy, ri);
            if (ri > 8f)
            {
                float inset = ri * 0.09f;
                float d = (ri - inset) * 2f;
                g.DrawArc(_res.Pen(100, 220, 240, 255, 1f), cx - ri + inset, cy - ri + inset, d, d, 205f, 75f);
                g.DrawArc(_res.Pen(110, top.R, top.G, top.B, 1.5f), cx - ri + inset, cy - ri + inset, d, d, 35f, 110f);
            }
            // Keep the liquid animation, but isolate combat readouts from moving highlights.
            if (ri >= 29f)
            {
                float w = ri * 1.72f;
                Font valueFont = LevelFont(Math.Clamp(ri * 0.34f, 9f, 22f));
                while (valueFont.Size > 6f && (g.MeasureString(value, valueFont).Width > w - 4f || g.MeasureString(value, valueFont).Height > ri * 0.55f))
                    valueFont = LevelFont(valueFont.Size - 0.5f);
                float line = Math.Max(14f, ri * 0.39f);
                using (GraphicsPath plate = P.RoundPath(cx - w / 2f, cy - line * 1.5f, w, line * 3f, 8f))
                    g.FillPath(_res.Brush(145, 8, 14, 22), plate);
                _res.OutlinedText(g, tag, _res.Small, Color.FromArgb(245, 222, 178), cx, cy - line, _res.Center);
                _res.OutlinedText(g, value, valueFont, Color.White, cx, cy, _res.Center);
                _res.OutlinedText(g, Math.Round(ratio * 100f).ToString("0") + "%", _res.Small, Color.FromArgb(225, 235, 245), cx, cy + line, _res.Center);
            }
            else
            {
                _res.OutlinedText(g, tag, _res.Small, Color.White, cx, cy - 8f, _res.Center);
                _res.OutlinedText(g, value, _res.Bold, Color.White, cx, cy + 8f, _res.Center);
            }
        }

        /// <summary>
        /// 경험치 막대: 왼쪽 위 모서리의 고정 크기 막대(MMORPG의 플레이어 프레임 자리).
        /// 왼쪽에 레벨, 가운데에 현재/필요 경험치와 퍼센트(10% 눈금). 최대 레벨이면 금색 MAX, 레벨 표가 없는 서버(MyExpToNext 0)면 비워 둔다.
        /// 레벨 업 직후에는 막대가 잠깐 번쩍인다.
        /// </summary>
        /// <summary>경험치바 아래 전투력 알약(눌러서 영웅 정보 창을 연다). 클릭 판정에 쓰는 영역.</summary>
        private bool HasMouseIn(RectangleF r) { return _mouseX >= 0f && r.Contains(_mouseX, _mouseY); }
        private float _mouseX = -1f, _mouseY = -1f;                        // 마지막으로 그린 화면에서 마우스 위치(윗줄 알약의 호버 표시용)
        private static RectangleF _cpRect;       // 마지막으로 그린 전투력 알약 자리(재화 알약 바로 오른쪽이라 재화 수에 따라 움직인다)
        public static RectangleF CombatPowerRect() { return _cpRect; }       // 재화 알약 바로 오른쪽(경험치바와 같은 첫 줄)

        /// <summary>
        /// 맨 윗줄 알약(재화, 전투력, 도움말)의 공통 판: 오른쪽 위 창 단추(UiDock)와 같은 금속 판 양식. 바닥 그림자 두 겹 + 위는 밝고 아래는 어두운 몸통 +
        /// 아래쪽 포인트 색 빛 + 위쪽 유리 광택 + 안쪽 홈 + 포인트 색 테두리. glow 는 아래쪽 빛의 세기(0..1), hot 이면 한 단계 밝다.
        /// </summary>
        private void DrawPlate(IGfx g, RectangleF r, float rad, Color accent, float glow, bool hot)
        {
            using (GraphicsPath s2 = P.RoundPath(r.X, r.Y + 3f, r.Width, r.Height, rad)) g.FillPath(_res.Brush(64, 0, 0, 0), s2);
            using (GraphicsPath s1 = P.RoundPath(r.X, r.Y + 1.6f, r.Width, r.Height, rad)) g.FillPath(_res.Brush(112, 0, 0, 0), s1);
            using (GraphicsPath body = P.RoundPath(r.X, r.Y, r.Width, r.Height, rad))
            {
                using (LinearGradientBrush bb = GfxBrush.Linear(new RectangleF(r.X, r.Y - 1f, r.Width, r.Height + 2f), hot ? Color.FromArgb(240, 76, 88, 110) : Color.FromArgb(240, 58, 68, 88), Color.FromArgb(240, 22, 27, 38), 90f))
                    g.FillPath(bb, body);
                GfxState st = g.Save();
                g.SetClip(body, CombineMode.Intersect);
                float hy = r.Y + r.Height * 0.5f;
                using (LinearGradientBrush lg = GfxBrush.Linear(new RectangleF(r.X, hy, r.Width, r.Height * 0.5f + 1f), Color.FromArgb(0, accent), Color.FromArgb((int)(78 * glow), accent), 90f))
                    g.FillRectangle(lg, r.X, hy, r.Width, r.Height * 0.5f);
                using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(r.X, r.Y, r.Width, r.Height * 0.46f + 1f), Color.FromArgb(58, 255, 255, 255), Color.FromArgb(4, 255, 255, 255), 90f))
                    g.FillRectangle(gl, r.X, r.Y, r.Width, r.Height * 0.46f);
                g.Restore(st);
                using (GraphicsPath g1 = P.RoundPath(r.X + 1.6f, r.Y + 1.6f, r.Width - 3.2f, r.Height - 3.2f, Math.Max(2f, rad - 1.6f))) g.DrawPath(_res.Pen(80, 0, 0, 0, 1f), g1);
                using (GraphicsPath g2 = P.RoundPath(r.X + 2.8f, r.Y + 2.8f, r.Width - 5.6f, r.Height - 5.6f, Math.Max(2f, rad - 2.8f))) g.DrawPath(_res.Pen(30, 255, 255, 255, 1f), g2);
                g.DrawPath(_res.Pen(Color.FromArgb(hot ? 255 : 225, accent), 1.5f), body);
            }
        }

        /// <summary>전투력 알약. 값이 오른 직후(레벨 업, 스킬 구매)에는 1.4초 동안 금색으로 반짝인다.</summary>
        private void DrawCombatPower(IGfx g, ViewerSession s, ViewState v, long now)
        {
            if (TopFrameOn(s)) { DrawCombatPowerFrame(g, s, v, now); return; }
            _cpRect = new RectangleF(_walletEndX + 10f, WalletTop, CombatPowerW, WalletRowH);       // 재화 줄 맨 끝(경험치바와 같은 줄)
            RectangleF r = _cpRect;
            uint cp = s.World.MyCombatPower;
            bool flash = s.World.CombatPowerRaisedMs > 0 && now - s.World.CombatPowerRaisedMs < 1400;
            bool cpHot = HasMouseIn(r);
            DrawPlate(g, r, 9f, flash ? Color.FromArgb(255, 214, 110) : Color.FromArgb(214, 170, 80), flash ? 1f : 0.75f, cpHot);
            float scx = r.X + 15f, scy = r.Y + r.Height / 2f;                                                 // 칼 문양: 칼날 + 날밑 + 손잡이
            Color blade = flash ? Color.FromArgb(255, 255, 236, 170) : Color.FromArgb(255, 238, 206, 120);
            g.DrawLine(_res.Pen(210, 20, 12, 0, 5f), scx - 5f, scy + 5f, scx + 5.5f, scy - 5.5f);
            g.DrawLine(_res.Pen(blade, 3f), scx - 4f, scy + 4f, scx + 5f, scy - 5f);
            g.DrawLine(_res.Pen(210, 20, 12, 0, 4.4f), scx - 5.5f, scy + 0.5f, scx - 0.5f, scy + 5.5f);
            g.DrawLine(_res.Pen(Color.FromArgb(255, 200, 150, 60), 2.4f), scx - 5f, scy + 1f, scx - 1f, scy + 5f);
            g.FillEllipse(_res.Brush(blade), scx - 7.4f, scy + 4.4f, 3.4f, 3.4f);
            g.DrawString("전투력", _res.Small, _res.Brush(Color.FromArgb(196, 206, 212)), new RectangleF(r.X + 28f, r.Y, 46f, r.Height), _leftMid);
            uint shown = s.World.DisplayedCombatPower(now);
            string cpText = cp > 0 ? shown.ToString("N0") : "-";
            Font cpFont = LevelFont(10f);
            while (cpFont.Size > 6f && g.MeasureString(cpText, cpFont).Width > r.Width - 86f) cpFont = LevelFont(cpFont.Size - 0.5f);
            if (g.MeasureString(cpText, cpFont).Width > r.Width - 86f)
                cpText = (shown / 1000000.0).ToString("0.##") + "M";
            _res.OutlinedText(g, cpText, cpFont, flash ? Color.FromArgb(255, 244, 176) : Color.FromArgb(255, 230, 160), r.Right - 12f, r.Y + r.Height / 2f, _rightMid);

            // 변화량: 알약 바로 아래에 ▲ +N / ▼ -N 이 떠올랐다가(처음 0.25초) 사라진다(마지막 0.6초)
            int delta = s.World.CombatPowerDeltaShown(now);
            if (delta != 0)
            {
                long age = now - s.World.CombatPowerDeltaMs;
                float fadeIn = Math.Min(1f, age / 250f), fadeOut = age > WorldModel.CpDeltaShowMs - 600 ? Math.Max(0f, (WorldModel.CpDeltaShowMs - age) / 600f) : 1f;
                int a = (int)(255 * Math.Min(fadeIn, fadeOut)) & 0xF0;     // 브러시 캐시가 불어나지 않게 16 단계로 끊는다
                float rise = (1f - fadeIn) * 6f;
                string text = (delta > 0 ? "▲ +" : "▼ -") + Math.Abs((long)delta).ToString("N0");
                g.DrawString(text, _res.Bold, delta > 0 ? _res.Brush(a, 150, 235, 160) : _res.Brush(a, 255, 126, 110), new RectangleF(r.X, r.Bottom + 2f + rise, r.Width, 18f), _rightMid);
            }
        }

        /// <summary>틀(HudTopFrame)의 전투력 알약: 칼 문양은 그림에 박혀 있어서 숫자와 변화량만 적는다. 값이 오른 직후에는 1.4초 동안 금색으로 반짝인다.</summary>
        private void DrawCombatPowerFrame(IGfx g, ViewerSession s, ViewState v, long now)
        {
            _cpRect = HudTopFrame.CombatHit(v);
            RectangleF tr = HudTopFrame.Text(v, 3);
            uint cp = s.World.MyCombatPower;
            bool flash = s.World.CombatPowerRaisedMs > 0 && now - s.World.CombatPowerRaisedMs < 1400;
            if (flash)
            {
                float icx, icy, ir; HudTopFrame.Icon(v, 3, out icx, out icy, out ir);
                float fl = 0.5f + 0.5f * (float)Math.Sin(now * 0.012);
                g.FillEllipse(_res.Brush((int)(60 + 60 * fl), 255, 214, 110), icx - ir - 2f, icy - ir - 2f, 2 * ir + 4f, 2 * ir + 4f);
            }
            Bitmap cpIcon = HudTopFrame.CombatIcon;
            if (cpIcon != null)                                                                                // 전투력 문장 그림(칼 두 자루 + 방패): 알약 높이에 맞춰, 가로세로 비율을 지킨다
            {
                float ix, iy, ir2; HudTopFrame.Icon(v, 3, out ix, out iy, out ir2);
                float bw = ir2 * 2.0f, bh = bw * cpIcon.Height / cpIcon.Width;
                System.Drawing.Drawing2D.InterpolationMode oim = g.InterpolationMode;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(cpIcon, new RectangleF(ix - bw / 2f, iy - bh / 2f, bw, bh));
                g.InterpolationMode = oim;
            }
            else
            {                                                                                                  // 칼 문양(아이콘은 틀 그림에 없어서 코드가 그린다): 칼날 + 날밑 + 손잡이
                float scx, scy, sr; HudTopFrame.Icon(v, 3, out scx, out scy, out sr);
                float k = sr / 13f;
                Color blade = flash ? Color.FromArgb(255, 255, 236, 170) : Color.FromArgb(255, 238, 206, 120);
                g.DrawLine(_res.Pen(210, 20, 12, 0, 5f * k), scx - 5f * k, scy + 5f * k, scx + 5.5f * k, scy - 5.5f * k);
                g.DrawLine(_res.Pen(blade, 3f * k), scx - 4f * k, scy + 4f * k, scx + 5f * k, scy - 5f * k);
                g.DrawLine(_res.Pen(210, 20, 12, 0, 4.4f * k), scx - 5.5f * k, scy + 0.5f * k, scx - 0.5f * k, scy + 5.5f * k);
                g.DrawLine(_res.Pen(Color.FromArgb(255, 200, 150, 60), 2.4f * k), scx - 5f * k, scy + 1f * k, scx - 1f * k, scy + 5f * k);
                g.FillEllipse(_res.Brush(blade), scx - 7.4f * k, scy + 4.4f * k, 3.4f * k, 3.4f * k);
            }
            if (HasMouseIn(_cpRect))
                using (GraphicsPath hp = P.RoundPath(tr.X - 4f, tr.Y + 2f, tr.Width + 8f, tr.Height - 4f, (tr.Height - 4f) / 2f)) g.FillPath(_res.Brush(34, 255, 236, 170), hp);
            uint shown = s.World.DisplayedCombatPower(now);
            string txt = cp > 0 ? shown.ToString("N0") : "-";
            _res.OutlinedText(g, txt, FitBold(g, txt, tr.Width - 8f, v), flash ? Color.FromArgb(255, 244, 176) : Color.FromArgb(255, 220, 122), tr.Right - 6f, tr.Y + tr.Height / 2f, _rightMid);
            int delta = s.World.CombatPowerDeltaShown(now);
            if (delta != 0)
            {
                long age = now - s.World.CombatPowerDeltaMs;
                float fadeIn = Math.Min(1f, age / 250f), fadeOut = age > WorldModel.CpDeltaShowMs - 600 ? Math.Max(0f, (WorldModel.CpDeltaShowMs - age) / 600f) : 1f;
                int a = (int)(255 * Math.Min(fadeIn, fadeOut)) & 0xF0;     // 브러시 캐시가 불어나지 않게 16 단계로 끊는다
                float rise = (1f - fadeIn) * 6f;
                string text = (delta > 0 ? "▲ +" : "▼ -") + Math.Abs((long)delta).ToString("N0");
                _res.OutlinedText(g, text, _res.Bold, delta > 0 ? Color.FromArgb(a, 150, 235, 160) : Color.FromArgb(a, 255, 126, 110), tr.Right - 8f, HudTopFrame.PillBottom(v) + 10f + rise, _rightMid);
            }
        }

        /// <summary>
        /// 장착한 판다의 경험치 막대: 경험치바 아래 둘째 줄(경험치바와 같은 너비). 판다 레벨과 현재/필요 경험치, 최대 레벨이면 금색 MAX.
        /// 먹이를 먹어 경험치가 오르면 잠깐 밝아지고, 레벨이 오르면 번쩍인다. 장착한 판다가 없거나 현황을 모르면 그리지 않는다.
        /// </summary>
        private void DrawPetBar(IGfx g, ViewerSession s, ViewState v, long now)
        {
            WorldModel wm = s.World;
            ZcPetNotify book = wm.MyPets;
            int idx = book == null ? -1 : book.EquippedIndex;
            if (idx < 0) { if (TopFrameOn(s)) DrawFrameExp(g, v, now, true, 0, 0f, false, -1, -1, Color.Empty, Color.Empty, Color.Empty, null, null, false); return; }
            uint exp = book.Exps[idx], need = book.ExpToNexts[idx];
            bool max = need == 0;
            float er = max ? 1f : Math.Min(1f, exp / (float)need);
            long up = now - wm.PetLevelUpMs, gain = now - wm.PetGainMs;
            string text = max ? "MAX" : exp.ToString("N0") + " / " + need.ToString("N0") + "   " + (er * 100f).ToString("0.00") + "%";
            if (TopFrameOn(s))
            {
                DrawFrameExp(g, v, now, true, book.Levels[idx], er, max, up, gain, Color.FromArgb(176, 244, 196), Color.FromArgb(30, 142, 96), Color.FromArgb(255, 226, 200), text,
                    delegate (RectangleF cr)
                    {
                        Bitmap pa = PetIcons.GetPortrait(book.Tiers[idx]);
                        if (pa != null) g.DrawImage(pa, cr); else new DockIcons(g).Draw(UiIconKind.Pet, cr, 0, 0);
                    }, true);
                return;
            }
            // 영웅 경험치바와 같은 모양/길이/시작 위치. 레벨 원판만 조금 작고, 색은 초록
            DrawStyledExpBar(g, now, ExpBarX, PetBarY, ExpBarW, ExpBarH, 15f, book.Levels[idx], er, max, up, gain,
                Color.FromArgb(176, 244, 196), Color.FromArgb(30, 142, 96), Color.FromArgb(8, 14, 14), Color.FromArgb(24, 36, 34), Color.FromArgb(255, 226, 200), text, 1200,
                delegate (RectangleF cr)
                {
                    Bitmap art = PetIcons.GetPortrait(book.Tiers[idx]);
                    if (art != null) g.DrawImage(art, cr);
                    else new DockIcons(g).Draw(UiIconKind.Pet, cr, 0, 0);
                });
        }

        /// <summary>영웅 2D 초상(HeroIcons)을 r 안에 채운다. 아직 없으면 false(손으로 그린 상반신으로 대신한다).</summary>
        private bool DrawHeroBust3D(IGfx g, ViewerSession s, ViewState v, long now, RectangleF r)
        {
            System.Drawing.Bitmap icon = HeroIcons.Get(s.HeroId, now);
            if (icon == null) return false;
            g.DrawImage(icon, r, new RectangleF(0, 0, icon.Width, icon.Height), GraphicsUnit.Pixel);
            return true;
        }

        private void DrawExpBar(IGfx g, ViewerSession s, ViewState v, long now)
        {
            WorldModel wm = s.World;
            bool max = wm.MyMaxLevel;
            float er = max ? 1f : wm.MyExpToNext > 0 ? Math.Min(1f, wm.MyExp / (float)wm.MyExpToNext) : 0f;
            string pct = max ? "MAX" : wm.MyExpToNext > 0 ? wm.MyExp.ToString("N0") + " / " + wm.MyExpToNext.ToString("N0") + "   " + (er * 100f).ToString("0.00") + "%" : "-";
            if (TopFrameOn(s))
            {
                DrawFrameExp(g, v, now, false, wm.MyLevel, er, max, now - wm.LevelUpMs, -1, Color.FromArgb(150, 226, 255), Color.FromArgb(28, 104, 226), Color.FromArgb(255, 214, 160), pct,
                    delegate (RectangleF cr) { if (!DrawHeroBust3D(g, s, v, now, cr)) new DockIcons(g).HeroBust(cr, s.HeroId); }, true);
                return;
            }
            DrawStyledExpBar(g, now, ExpBarX, ExpBarY, ExpBarW, ExpBarH, 20f, wm.MyLevel, er, max, now - wm.LevelUpMs, -1,
                Color.FromArgb(150, 226, 255), Color.FromArgb(28, 104, 226), Color.FromArgb(8, 10, 18), Color.FromArgb(28, 32, 46), Color.FromArgb(255, 214, 160), pct, 0,
                delegate (RectangleF cr) { if (!DrawHeroBust3D(g, s, v, now, cr)) new DockIcons(g).HeroBust(cr, s.HeroId); });
        }

        /// <summary>
        /// 영웅/판다 경험치바가 함께 쓰는 그림: 왼쪽에 레벨 원판(반지름 badgeR), 오른쪽에 바닥 그림자 + 유리 배경 + 채움(광택/그늘/반짝임 띠) + 10% 눈금 + 금테.
        /// 막대는 항상 x + 20 에서 x + w - 20 까지이고 양 끝을 같은 크기의 원판이 반쯤 덮는다(원판 크기와 상관없이 두 막대의 길이가 같다). since: 레벨 업 뒤 흐른 시간(번쩍임 1.4초),
        /// gain: 경험치를 얻은 뒤 흐른 시간(0.6초 밝아짐, 음수면 없음). 채움 색은 ct(위)~cb(아래), 최대 레벨이면 금색.
        /// </summary>
        private void DrawStyledExpBar(IGfx g, long now, float x, float y, float w, float h, float badgeR, uint level, float er, bool max, long since, long gain,
            Color ct, Color cb, Color bgTop, Color bgBot, Color tagColor, string text, long shinePhaseMs, Action<RectangleF> portrait = null)
        {
            float bx = x + 20f, bw = w - 40f, cy = y + h / 2f;          // 막대는 두 원판의 중심 사이(양 끝을 원판이 반쯤 덮는다)
            bool flash = since >= 0 && since < 1400;
            if (max) { ct = Color.FromArgb(255, 244, 160); cb = Color.FromArgb(226, 150, 30); }

            // 바닥 그림자 + 막대 틀
            using (GraphicsPath shadow = P.RoundPath(bx - 1, y + 3, bw + 2, h, 8))
                g.FillPath(_res.Brush(90, 0, 0, 0), shadow);
            using (GraphicsPath frame = P.RoundPath(bx, y, bw, h, 8))
            {
                using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(bx, y - 1, bw, h + 2), Color.FromArgb(238, bgTop.R, bgTop.G, bgTop.B), Color.FromArgb(238, bgBot.R, bgBot.G, bgBot.B), 90f))
                    g.FillPath(bg, frame);
                GfxState st = g.Save();
                g.SetClip(frame, CombineMode.Intersect);
                if (er > 0f)
                {
                    RectangleF fill = new RectangleF(bx, y, bw * er, h);
                    using (LinearGradientBrush gb = GfxBrush.Linear(new RectangleF(fill.X, fill.Y - 1, Math.Max(1f, fill.Width), fill.Height + 2), ct, cb, 90f))
                        g.FillRectangle(gb, fill);
                    using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(fill.X, fill.Y, Math.Max(1f, fill.Width), h * 0.55f), Color.FromArgb(150, 255, 255, 255), Color.FromArgb(8, 255, 255, 255), 90f))
                        g.FillRectangle(gl, fill.X, fill.Y + 1, fill.Width, h * 0.55f);                                  // 윗면 광택(부드럽게 사라진다)
                    using (LinearGradientBrush sd = GfxBrush.Linear(new RectangleF(fill.X, fill.Y + h * 0.55f, Math.Max(1f, fill.Width), h * 0.45f + 1f), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(95, 0, 0, 0), 90f))
                        g.FillRectangle(sd, fill.X, fill.Y + h * 0.55f, fill.Width, h * 0.45f);                          // 아랫면 그늘
                    g.FillRectangle(_res.Brush(150, 255, 255, 255), fill.X, fill.Y + 1.5f, fill.Width, 1f);              // 윗면의 얇은 밝은 선
                    g.FillRectangle(_res.Brush(90, Col.Light(ct, 0.2f).R, Col.Light(ct, 0.2f).G, Col.Light(ct, 0.2f).B), fill.X, fill.Y + h * 0.5f, fill.Width, 1f);       // 중간선(유리관 느낌)
                    if (gain >= 0 && gain < 600) g.FillRectangle(_res.Brush((int)(110 * (1f - gain / 600f)), 255, 255, 255), fill.X, fill.Y, fill.Width, h);       // 경험치를 얻은 직후
                    // 지나가는 반짝임 띠(2.4초 주기)
                    float sx = fill.X - 60f + (float)(((now + shinePhaseMs) % 2400) / 2400.0) * (fill.Width + 120f);
                    using (LinearGradientBrush sh = GfxBrush.Linear(new RectangleF(sx - 30f, y, 60f, h), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                    {
                        System.Drawing.Drawing2D.ColorBlend cbld = new System.Drawing.Drawing2D.ColorBlend(3);
                        cbld.Colors = new Color[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) };
                        cbld.Positions = new float[] { 0f, 0.5f, 1f };
                        sh.InterpolationColors = cbld;
                        g.SetClip(new RectangleF(fill.X, fill.Y, fill.Width, fill.Height), CombineMode.Intersect);
                        g.FillRectangle(sh, sx - 30f, y, 60f, h);
                    }
                    if (fill.Width > 18f)                                                                                  // 채움 끝: 빛이 모이는 끝자락
                        using (LinearGradientBrush tip = GfxBrush.Linear(new RectangleF(fill.Right - 18f, y, 18f, h), Color.FromArgb(0, ct), Color.FromArgb(150, Col.Light(ct, 0.55f)), LinearGradientMode.Horizontal))
                            g.FillRectangle(tip, fill.Right - 18f, y, 18f, h);
                    g.FillRectangle(_res.Brush(200, 255, 255, 255), fill.Right - 2f, fill.Y + 1, 2f, h - 2f);              // 채움 끝의 밝은 선
                }
                g.Restore(st);
                st = g.Save();
                g.SetClip(frame, CombineMode.Intersect);
                using (LinearGradientBrush topSh = GfxBrush.Linear(new RectangleF(bx, y, bw, 7f), Color.FromArgb(90, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), LinearGradientMode.Vertical))
                    g.FillRectangle(topSh, bx, y, bw, 7f);                                                       // 위쪽 안쪽 그늘(움푹 들어간 느낌)
                if (flash) g.FillRectangle(_res.Brush((int)(170 * (1f - since / 1400f)), 255, 240, 170), bx, y, bw, h);
                g.FillRectangle(_res.Brush(18, 255, 255, 255), bx, y + h * 0.5f, bw, h * 0.5f);              // 유리 아랫면 반사
                for (int i = 1; i < 10; ++i)                                                                // 10% 눈금(어두운 홈 + 밝은 모서리)
                {
                    float tx = bx + bw * i / 10f;
                    g.DrawLine(_res.Pen(78, 0, 0, 0, 1f), tx, y + 3, tx, y + h - 3);
                    g.DrawLine(_res.Pen(34, 255, 255, 255, 1f), tx + 1f, y + 3, tx + 1f, y + h - 3);
                }
                g.Restore(st);
                g.DrawPath(_res.Pen(240, 24, 14, 6, 4f), frame);                                        // 바깥 어두운 윤곽
                using (LinearGradientBrush gold = GfxBrush.Linear(new RectangleF(bx, y - 1, bw, h + 2), Color.FromArgb(255, 255, 238, 170), Color.FromArgb(255, 150, 104, 40), 90f))
                using (Pen gp = new Pen(gold, 2.4f)) g.DrawPath(gp, frame);                             // 금속 금테(위는 밝고 아래는 짙다)
                using (GraphicsPath inner = P.RoundPath(bx + 2, y + 2, bw - 4, h - 4, 6))
                    g.DrawPath(_res.Pen(170, 16, 10, 4, 1f), inner);
                g.DrawLine(_res.Pen(120, 255, 250, 220, 1f), bx + 8f, y + 1.2f, bx + bw - 8f, y + 1.2f);       // 테두리 윗면 하이라이트
            }

            // 양 끝의 원판: 왼쪽은 초상(영웅 상반신/판다), 오른쪽은 레벨. 둘은 같은 금속 원판이다. 글(경험치 수치)은 두 원판 사이의 가운데에 둔다
            float rx = x + w - 20f;
            DrawExpReadout(g, text, new RectangleF(bx + badgeR + 3f, y, bw - 2f * badgeR - 6f, h), max);
            float k = badgeR / 20f;
            Action<RectangleF> lv = delegate (RectangleF c) { DrawLevelInner(g, now, level, tagColor, k, c); };
            DrawDisc(g, x + 20f, cy, badgeR, ct, flash, since, portrait);
            DrawDisc(g, rx, cy, badgeR, ct, flash, since, lv);
        }

        /// <summary>레벨 원판 안쪽: "LV" + 숫자(원 안에 들어가는 가장 큰 글씨, 숨 쉬는 빛과 스치는 반짝임). c 는 원 속 사각형.</summary>
        private void DrawLevelInner(IGfx g, long now, uint level, Color tagColor, float k, RectangleF c)
        {
            // 원 안에 정확히 들어가게: "LV" 는 작은 글씨, 숫자는 안쪽 원의 폭에 맞는 가장 큰 글씨를 고른다
            string num = level.ToString();
            float fit = c.Width * 0.80f, mx = c.X + c.Width / 2f, my = c.Y + c.Height / 2f;
            Font nf = LevelFont(Math.Clamp(c.Height * 0.36f, 6f, 18f));
            while ((g.MeasureString(num, nf).Width > fit || g.MeasureString(num, nf).Height > c.Height * 0.58f) && nf.Size > 6f) nf = LevelFont(nf.Size - 0.5f);
            float pulse = 0.62f + 0.38f * (float)Math.Sin(now * 0.0042 + (double)level);          // 숨 쉬듯 일렁이는 빛(0.24..1)
            GlowText(g, "LV", LevelFont(5.5f), tagColor, mx, my - c.Height * 0.27f, 0.55f * pulse);
            GlowText(g, num, nf, Color.FromArgb(255, 226, 140), mx, my + c.Height * 0.14f, pulse);
            _res.OutlinedText(g, "LV", LevelFont(5.5f), tagColor, mx, my - c.Height * 0.27f, _res.Center);
            _res.OutlinedText(g, num, nf, Color.FromArgb(255, 244, 190), mx, my + c.Height * 0.14f, _res.Center);
            float ph = ((now + (long)level * 377L) % 3600L) / 3600f;                                  // 몇 초에 한 번 숫자 위를 스치는 반짝임
            if (ph < 0.16f)
            {
                float t = ph / 0.16f, a = (float)Math.Sin(t * Math.PI), sx = mx - fit * 0.5f + fit * t, sy = my + c.Height * 0.14f - nf.Size * 0.9f;
                float rr = 2.2f + 2.2f * a;
                g.DrawLine(_res.Pen((int)(220 * a), 255, 250, 220, 1.2f), sx - rr * 1.6f, sy, sx + rr * 1.6f, sy);
                g.DrawLine(_res.Pen((int)(220 * a), 255, 250, 220, 1.2f), sx, sy - rr * 1.6f, sx, sy + rr * 1.6f);
                g.FillEllipse(_res.Brush((int)(240 * a), 255, 255, 235), sx - 1.2f, sy - 1.2f, 2.4f, 2.4f);
            }
        }

        /// <summary>
        /// 왼쪽 위 틀(HudTopFrame)의 경험치 한 줄(pet = false 영웅/파랑, true 판다/초록). 유리관은 틀 그림에 가득 찬 모양이라 비어 있는 만큼을 어두운 색으로 덮고,
        /// 가운데에 수치를 적는다. 왼쪽 원 구멍에는 초상, 오른쪽에는 레벨을 그린다. shown 이 false(장착한 판다가 없다)면 관을 전부 비운다.
        /// </summary>
        private void DrawFrameExp(IGfx g, ViewState v, long now, bool pet, uint level, float er, bool max, long since, long gain, Color ct, Color cb, Color tagColor, string text, Action<RectangleF> portrait, bool shown)
        {
            RectangleF t = HudTopFrame.Tube(v, pet);
            bool flash = since >= 0 && since < 1400;
            GfxState st = g.Save();
            using (GraphicsPath tp = P.RoundPath(t.X, t.Y, t.Width, t.Height, Math.Max(2f, t.Height * 0.2f)))
            {
                g.SetClip(tp, CombineMode.Intersect);
                float e = shown ? Math.Max(0f, Math.Min(1f, er)) : 0f;
                float fx = t.X + t.Width * e;
                if (e < 0.999f) g.FillRectangle(_res.Brush(240, pet ? 4 : 5, pet ? 14 : 9, pet ? 8 : 22), fx, t.Y - 1f, t.Right - fx + 1f, t.Height + 2f);
                if (shown && max) g.FillRectangle(_res.Brush(90, 255, 214, 90), t.X, t.Y, t.Width, t.Height);                       // 최대 레벨이면 금색
                if (shown && e > 0f && e < 0.999f) g.FillRectangle(_res.Brush(190, 255, 255, 255), fx - 1.5f, t.Y, 1.5f, t.Height);   // 채움 끝의 밝은 선
                if (shown && gain >= 0 && gain < 600) g.FillRectangle(_res.Brush((int)(110 * (1f - gain / 600f)), 255, 255, 255), t.X, t.Y, Math.Max(1f, fx - t.X), t.Height);
                if (shown && flash) g.FillRectangle(_res.Brush((int)(170 * (1f - since / 1400f)), 255, 240, 170), t.X, t.Y, t.Width, t.Height);
                if (shown) for (int i = 1; i < 10; ++i)                                                                             // 10% 눈금
                {
                    float tx = t.X + t.Width * i / 10f;
                    g.DrawLine(_res.Pen(70, 0, 0, 0, 1f), tx, t.Y + 2f, tx, t.Bottom - 2f);
                }
            }
            g.Restore(st);
            if (shown && text != null) DrawExpReadout(g, text, t, max);

            float cx, cy, r;
            for (int side = 0; side < 2; ++side)                                                                                    // 0 초상, 1 레벨
            {
                bool lvSide = side == 1;
                HudTopFrame.Circle(v, pet, lvSide, out cx, out cy, out r);
                if (flash && shown) g.FillEllipse(_res.Brush((int)(150 * (1f - since / 1400f)), 255, 230, 120), cx - r - 6f, cy - r - 6f, 2 * r + 12f, 2 * r + 12f);
                RectangleF core = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
                using (LinearGradientBrush cg = GfxBrush.Linear(core, Color.FromArgb(255, 54, 62, 92), Color.FromArgb(255, 14, 16, 30), 90f)) g.FillEllipse(cg, core);
                if (!shown) continue;
                if (!lvSide && portrait != null || lvSide)
                {
                    using (GraphicsPath cp = new GraphicsPath())
                    {
                        cp.AddEllipse(core);
                        GfxState cs = g.Save();
                        g.SetClip(cp, CombineMode.Intersect);
                        if (lvSide) DrawLevelInner(g, now, level, tagColor, r / 20f, core); else portrait(core);
                        g.Restore(cs);
                    }
                }
                g.DrawArc(_res.Pen(120, 0, 0, 0, 2.2f), core.X + 1f, core.Y + 1f, core.Width - 2f, core.Height - 2f, 190f, 160f);        // 속 위쪽 안쪽 그늘(움푹한 느낌)
                g.DrawEllipse(_res.Pen(Color.FromArgb(150, ct), 1.2f), core.X + 1.5f, core.Y + 1.5f, core.Width - 3f, core.Height - 3f);   // 안쪽 색 고리(막대 색과 같다)
            }
        }

        /// <summary>글자 둘레에 번지는 빛: 한 겹을 네 방향에 그린다. strength 0..1.</summary>
        private void DrawExpReadout(IGfx g, string text, RectangleF r, bool max)
        {
            if (r.Width < 12f || r.Height < 8f || string.IsNullOrEmpty(text)) return;
            float available = r.Width - 8f;
            Font font = LevelFont(Math.Clamp(r.Height * 0.57f, 6f, 18f));
            while (font.Size > 6f && (g.MeasureString(text, font).Width > available || g.MeasureString(text, font).Height > r.Height - 2f))
                font = LevelFont(font.Size - 0.5f);
            if (g.MeasureString(text, font).Width > available)
            {
                int split = text.LastIndexOf(' ');
                if (split >= 0 && text.EndsWith("%")) text = text.Substring(split + 1);
            }
            if (g.MeasureString(text, font).Width > available || g.MeasureString(text, font).Height > r.Height) return;
            float tw = Math.Min(r.Width - 2f, g.MeasureString(text, font).Width + 8f);
            float th = Math.Min(r.Height - 2f, g.MeasureString(text, font).Height + 2f);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (GraphicsPath bg = P.RoundPath(cx - tw / 2f, cy - th / 2f, tw, th, Math.Min(4f, th / 2f)))
                g.FillPath(_res.Brush(145, 8, 13, 22), bg);
            _res.OutlinedText(g, text, font, max ? Color.FromArgb(255, 229, 155) : Color.FromArgb(245, 249, 255), cx, cy, _res.Center);
        }

        private void GlowText(IGfx g, string text, Font font, Color c, float x, float y, float strength)
        {
            if (strength <= 0.02f) return;
            for (int ring = 0; ring < 1; ++ring)
            {
                float rad = ring == 0 ? 1.4f : 2.6f; int al = (int)((ring == 0 ? 46 : 22) * strength);
                SolidBrush b = _res.Brush(al, c.R, c.G, c.B);
                for (int i = 0; i < 4; ++i)
                {
                    double a = i * Math.PI / 2.0;
                    g.DrawString(text, font, b, x + (float)Math.Cos(a) * rad, y + (float)Math.Sin(a) * rad, _res.Center);
                }
            }
        }

        private readonly Dictionary<int, Font> _lvFonts = new Dictionary<int, Font>();
        private Font LevelFont(float pt)
        {
            int key = (int)(pt * 2f);
            Font f;
            if (!_lvFonts.TryGetValue(key, out f)) { f = new Font(_res.FontFamily, key / 2f, FontStyle.Bold, GraphicsUnit.Point); _lvFonts[key] = f; }
            return f;
        }

        /// <summary>경험치바 끝의 금속 원판: 테두리 + 어두운 속(막대 색을 띤다) + inner(속 사각형을 받아 그린다, 원으로 잘린다) + 안쪽 고리와 광택. 레벨 업 때 잠깐 빛난다.</summary>
        private void DrawDisc(IGfx g, float bxc, float cy, float r, Color ct, bool flash, long since, Action<RectangleF> inner)
        {
            float k = r / 20f;
            if (flash) g.FillEllipse(_res.Brush((int)(150 * (1f - since / 1400f)), 255, 230, 120), bxc - r - 8, cy - r - 8, 2 * r + 16, 2 * r + 16);
            g.FillEllipse(_res.Brush(110, 0, 0, 0), bxc - r + 1f, cy - r + 3f, 2 * r, 2 * r);                              // 바닥 그림자
            using (LinearGradientBrush rim = GfxBrush.Linear(new RectangleF(bxc - r, cy - r, 2 * r, 2 * r), Color.FromArgb(255, 246, 214, 130), Color.FromArgb(255, 150, 106, 40), 60f))
                g.FillEllipse(rim, bxc - r, cy - r, 2 * r, 2 * r);
            g.DrawEllipse(_res.Pen(210, 48, 30, 6, 1.4f), bxc - r, cy - r, 2 * r, 2 * r);                                 // 바깥 윤곽
            g.DrawEllipse(_res.Pen(120, 255, 246, 196, 1f), bxc - r + 1.6f, cy - r + 1.6f, 2 * r - 3.2f, 2 * r - 3.2f);          // 테두리 안쪽 밝은 선
            float ins = 4f * k;
            RectangleF core = new RectangleF(bxc - r + ins, cy - r + ins, 2 * r - 2 * ins, 2 * r - 2 * ins);
            g.DrawEllipse(_res.Pen(170, 62, 38, 10, 1.4f), core.X - 1f, core.Y - 1f, core.Width + 2f, core.Height + 2f);             // 속 둘레의 어두운 홈
            using (LinearGradientBrush cg = GfxBrush.Linear(core, Color.FromArgb(255, 54, 62, 92), Color.FromArgb(255, 14, 16, 30), 90f))
                g.FillEllipse(cg, core);
            if (inner != null)
            {
                using (GraphicsPath cp = new GraphicsPath())
                {
                    cp.AddEllipse(core);
                    GfxState cs = g.Save();
                    g.SetClip(cp, CombineMode.Intersect);
                    inner(core);
                    g.Restore(cs);
                }
            }
            g.DrawArc(_res.Pen(120, 0, 0, 0, 2.4f), core.X + 1f, core.Y + 1f, core.Width - 2f, core.Height - 2f, 190f, 160f);                // 속 위쪽 안쪽 그늘(움푹한 느낌)
            g.DrawEllipse(_res.Pen(200, 255, 236, 170, 1.2f), core.X, core.Y, core.Width, core.Height);
            g.DrawEllipse(_res.Pen(Color.FromArgb(170, ct), 1.4f), core.X + 2f * k, core.Y + 2f * k, core.Width - 4f * k, core.Height - 4f * k);      // 안쪽 색 고리(막대 색과 같다)
            g.DrawArc(_res.Pen(120, 255, 255, 255, 1.4f), bxc - r + 2.5f * k, cy - r + 2.5f * k, 2 * r - 5f * k, 2 * r - 5f * k, 200f, 100f);                       // 테두리 윗면 광택
        }

        /// <summary>재화: 화면 오른쪽 위 끝에 알약 한 줄씩 아래로 쌓는다. 골드가 맨 오른쪽이고 항상 보인다. 다른 재화는 가진 것만 ID 순.</summary>
        /// <summary>블루/레드 다이아 아이콘(red 로 고른다): 위가 평평한 보석 모양. 윗면/아랫면을 밝은 청색과 짙은 청색으로 나누고 면을 선으로 가른다.</summary>
        private void DrawGem(IGfx g, float x, float y, float d, bool red = false)
        {
            float w = d, h = d * 0.92f, t = h * 0.34f, ox = x, oy = y + (d - h) / 2f;
            PointF[] outline = { new PointF(ox + w * 0.22f, oy), new PointF(ox + w * 0.78f, oy), new PointF(ox + w, oy + t), new PointF(ox + w * 0.5f, oy + h), new PointF(ox, oy + t) };
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(ox, oy, w, h + 1), red ? Color.FromArgb(255, 255, 170, 160) : Color.FromArgb(255, 150, 226, 255), red ? Color.FromArgb(255, 204, 28, 48) : Color.FromArgb(255, 28, 92, 214), 90f))
                g.FillPolygon(bg, outline);
            g.FillPolygon(_res.Brush(110, 255, 255, 255), new PointF[] { new PointF(ox + w * 0.22f, oy), new PointF(ox + w * 0.78f, oy), new PointF(ox + w * 0.62f, oy + t), new PointF(ox + w * 0.38f, oy + t) });
            g.FillPolygon(red ? _res.Brush(80, 90, 0, 20) : _res.Brush(70, 0, 30, 110), new PointF[] { new PointF(ox + w * 0.5f, oy + h), new PointF(ox + w, oy + t), new PointF(ox + w * 0.62f, oy + t) });
            Pen fp = red ? _res.Pen(170, 255, 226, 226, 1f) : _res.Pen(170, 235, 250, 255, 1f);
            g.DrawLine(fp, ox, oy + t, ox + w, oy + t);
            g.DrawLine(fp, ox + w * 0.38f, oy + t, ox + w * 0.5f, oy + h);
            g.DrawLine(fp, ox + w * 0.62f, oy + t, ox + w * 0.5f, oy + h);
            g.DrawLine(fp, ox + w * 0.22f, oy, ox + w * 0.38f, oy + t);
            g.DrawLine(fp, ox + w * 0.78f, oy, ox + w * 0.62f, oy + t);
            g.DrawPolygon(red ? _res.Pen(230, 110, 8, 30, 1.4f) : _res.Pen(230, 10, 40, 120, 1.4f), outline);
            g.FillEllipse(_res.Brush(200, 255, 255, 255), ox + w * 0.28f, oy + h * 0.06f, w * 0.14f, h * 0.1f);
        }

        private static Color WalletColor(uint id)
        {
            return id == ZcCurrencyNotify.Gold ? Color.FromArgb(255, 232, 170) :
                id == ZcCurrencyNotify.RedDiamond ? Color.FromArgb(255, 178, 172) :
                id == ZcCurrencyNotify.BlueDiamond ? Color.FromArgb(172, 222, 255) : Color.FromArgb(205, 232, 255);
        }

        private void DrawWalletAmount(IGfx g, uint id, uint amount, string prefix, RectangleF area, float pt)
        {
            if (area.Width <= 2f || area.Height <= 2f) return;
            string txt = prefix + amount.ToString("N0");
            Font f = LevelFont(pt);
            while (f.Size > 6f && (g.MeasureString(txt, f).Width > area.Width || g.MeasureString(txt, f).Height > area.Height))
                f = LevelFont(f.Size - 0.5f);
            if (g.MeasureString(txt, f).Width > area.Width)
            {
                // 내림하여 실제 보유량보다 크게 표시하지 않는다.
                txt = prefix + (amount >= 1000000000u ? (amount / 10000000u / 100m).ToString("0.##") + "B" :
                    amount >= 1000000u ? (amount / 10000u / 100m).ToString("0.##") + "M" :
                    amount >= 1000u ? (amount / 10u / 100m).ToString("0.##") + "K" : amount.ToString());
            }
            if (g.MeasureString(txt, f).Width <= area.Width && g.MeasureString(txt, f).Height <= area.Height)
                _res.OutlinedText(g, txt, f, WalletColor(id), area.Right, area.Y + area.Height / 2f, _rightMid);
        }

        private void DrawWallet(IGfx g, ViewerSession s, ViewState v, long now)
        {
            _walletIcon.Clear(); // 현재 프레임에서 실제 표시되는 재화만 도착점으로 사용
            if (TopFrameOn(s)) { DrawWalletFrame(g, s, v, now); return; }
            List<uint> ids = new List<uint> { ZcCurrencyNotify.Gold, ZcCurrencyNotify.RedDiamond, ZcCurrencyNotify.BlueDiamond };       // 골드, 레드, 블루 순. 골드와 두 다이아는 0이어도 항상 표시
            List<uint> others = new List<uint>();
            foreach (uint id in s.World.Wallet.Keys) if (!ids.Contains(id)) others.Add(id);
            others.Sort();
            ids.AddRange(others);
            float y = WalletTop, hh = WalletRowH, wx = WalletX + 3f, limit = (v.DockLeft > 0f ? v.DockLeft : v.Width - 280f) - 12f - CombatPowerW - 12f;          // limit: 오른쪽 UiDock 앞까지만(단추가 늘면 그만큼 줄어든다)
            _walletEndX = WalletX;
            float baseW = Math.Max(88f, 38f + g.MeasureString("9,999,999", _res.Bold).Width);          // 골드/다이아 알약의 기본 너비: 7자리(9,999,999)까지 한 줄로 들어가고, 세 알약이 같은 너비라 숫자가 바뀌어도 줄이 흔들리지 않는다
            foreach (uint id in ids)
            {
                uint amt; s.World.Wallet.TryGetValue(id, out amt);
                uint pend; if (_coinPending.TryGetValue(id, out pend)) amt = amt > pend ? amt - pend : 0u;        // 날아오는 코인이 닿을 때마다 숫자가 올라간다
                bool gold = id == ZcCurrencyNotify.Gold, blue = id == ZcCurrencyNotify.BlueDiamond, red = id == ZcCurrencyNotify.RedDiamond, gem = blue || red;
                string txt = (gold || gem ? "" : "#" + id + "  ") + amt.ToString("N0");
                float pw = gold || gem ? baseW : Math.Min(240f, Math.Max(baseW, 38f + g.MeasureString(txt, _res.Bold).Width));
                float x = wx;
                if (x + pw > limit) break;                                              // 자리가 모자라면 나머지 재화는 접는다
                wx += pw + WalletColGap; _walletEndX = x + pw;
                _walletIcon[id] = new PointF(x + hh * 0.5f, y + hh * 0.5f);
                long pulseAge; { long pm; pulseAge = _coinPulse.TryGetValue(id, out pm) ? now - pm : 1000000L; }
                Color pacc = gold ? Color.FromArgb(222, 188, 112) : red ? Color.FromArgb(236, 112, 104) : blue ? Color.FromArgb(112, 182, 255) : Color.FromArgb(160, 196, 224);
                DrawPlate(g, new RectangleF(x, y, pw, hh), hh / 2f, pacc, 0.8f, false);
                if (pulseAge >= 0 && pulseAge < 320)                                  // 코인이 닿는 순간: 테두리가 환하게 번쩍인다
                {
                    float pl = 1f - pulseAge / 320f;
                    using (GraphicsPath pill = P.RoundPath(x, y, pw, hh, hh / 2f))
                    {
                        g.FillPath(_res.Brush((int)(70 * pl), 255, 226, 130), pill);
                        g.DrawPath(_res.Pen((int)(255 * pl), 255, 240, 170, 2.6f), pill);
                    }
                }
                {                                                                                                   // 숫자 홈: 아이콘 오른쪽의 어두운 알약 모양 홈(숫자가 또렷하고 판이 입체적으로 보인다)
                    RectangleF well = new RectangleF(x + hh * 0.5f, y + 4f, pw - hh * 0.5f - 6f, hh - 8f);
                    using (GraphicsPath wp = P.RoundPath(well.X, well.Y, well.Width, well.Height, well.Height / 2f))
                    {
                        using (LinearGradientBrush wb = GfxBrush.Linear(new RectangleF(well.X, well.Y - 1f, well.Width, well.Height + 2f), Color.FromArgb(170, 4, 6, 10), Color.FromArgb(90, 18, 24, 34), 90f)) g.FillPath(wb, wp);
                        g.DrawPath(_res.Pen(Color.FromArgb(60, pacc), 1f), wp);
                    }
                    g.DrawLine(_res.Pen(26, 255, 255, 255, 1f), well.X + well.Height / 2f, well.Bottom + 0.5f, well.Right - well.Height / 2f, well.Bottom + 0.5f);      // 홈 아랫면에 비치는 가는 빛
                }
                g.FillEllipse(_res.Brush(150, 0, 0, 0), x + 2.5f, y + 2.5f, hh - 5f, hh - 5f);                  // 아이콘 받침(어두운 홈)
                g.DrawEllipse(_res.Pen(Color.FromArgb(150, pacc), 1f), x + 2.5f, y + 2.5f, hh - 5f, hh - 5f);
                Color coin = gold ? Color.FromArgb(255, 205, 70) : Color.FromArgb(150, 210, 255);
                float cd = hh - 4f, cx0 = x + 4f, cy0 = y + (hh - cd) / 2f;
                Bitmap icon = CurrencyIcons.Get(id);
                if (icon != null)                                                       // 이미지 아이콘: 알약보다 살짝 크게 그려 튀어나오게 한다
                {
                    System.Drawing.Drawing2D.InterpolationMode im = g.InterpolationMode;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    float isz = hh + 6f;
                    g.DrawImage(icon, new RectangleF(x - 3f, y - 3f, isz, isz));
                    g.InterpolationMode = im;
                }
                else if (gem) DrawGem(g, cx0, cy0, cd, red);
                else {
                g.FillEllipse(_res.Brush(255, 120, 80, 20), cx0, cy0, cd, cd);
                using (LinearGradientBrush cb = GfxBrush.Linear(new RectangleF(cx0 + 2, cy0 + 2, cd - 4, cd - 3), Col.Light(coin, 0.35f), Col.Dark(coin, 0.25f), 90f))
                    g.FillEllipse(cb, cx0 + 2, cy0 + 2, cd - 4, cd - 4);
                g.DrawEllipse(_res.Pen(150, 255, 245, 200, 1f), cx0 + 5, cy0 + 5, cd - 10, cd - 10);
                g.FillEllipse(_res.Brush(120, 255, 255, 255), cx0 + 7, cy0 + 5, 8, 6);
                }
                DrawWalletAmount(g, id, amt, gold || gem ? "" : "#" + id + "  ", new RectangleF(x + hh + 4f, y + 2f, pw - hh - 16f, hh - 4f), 10f);
            }
        }

        /// <summary>틀(HudTopFrame)의 재화 알약 셋(골드, 레드, 블루 다이아). 아이콘은 틀 그림에 박혀 있어서 숫자만 글자 홈에 오른쪽 맞춤으로 적는다.
        /// 다른 재화는 보이지 않고, 그 코인은 연출 없이 바로 합쳐진다.</summary>
        private void DrawWalletFrame(IGfx g, ViewerSession s, ViewState v, long now)
        {
            uint[] ids = { ZcCurrencyNotify.Gold, ZcCurrencyNotify.RedDiamond, ZcCurrencyNotify.BlueDiamond };
            for (int i = 0; i < ids.Length; ++i)
            {
                uint id = ids[i], amt; s.World.Wallet.TryGetValue(id, out amt);
                uint pend; if (_coinPending.TryGetValue(id, out pend)) amt = amt > pend ? amt - pend : 0u;        // 날아오는 코인이 닿을 때마다 숫자가 올라간다
                RectangleF tr = HudTopFrame.Text(v, i);
                float icx, icy, ir; HudTopFrame.Icon(v, i, out icx, out icy, out ir);
                _walletIcon[id] = new PointF(icx, icy);
                long pulseAge; { long pm; pulseAge = _coinPulse.TryGetValue(id, out pm) ? now - pm : 1000000L; }
                if (pulseAge >= 0 && pulseAge < 320)                                                              // 코인이 닿는 순간: 아이콘 둘레가 번쩍인다
                {
                    float pl = 1f - pulseAge / 320f;
                    g.FillEllipse(_res.Brush((int)(70 * pl), 255, 226, 130), icx - ir - 2f, icy - ir - 2f, 2 * ir + 4f, 2 * ir + 4f);
                    g.DrawEllipse(_res.Pen((int)(255 * pl), 255, 240, 170, 2.2f), icx - ir, icy - ir, 2 * ir, 2 * ir);
                }
                Bitmap cur = CurrencyIcons.Get(id);                                                             // 아이콘은 틀 그림에 없어서 코드가 그린다(그림 파일이 있으면 그것을, 없으면 코드 도형)
                if (cur != null)
                {
                    System.Drawing.Drawing2D.InterpolationMode oim = g.InterpolationMode;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(cur, new RectangleF(icx - ir, icy - ir, 2 * ir, 2 * ir));
                    g.InterpolationMode = oim;
                }
                else if (id == ZcCurrencyNotify.Gold)
                {
                    g.FillEllipse(_res.Brush(255, 120, 80, 20), icx - ir * 0.8f, icy - ir * 0.8f, ir * 1.6f, ir * 1.6f);
                    g.FillEllipse(_res.Brush(255, 255, 205, 70), icx - ir * 0.65f, icy - ir * 0.65f, ir * 1.3f, ir * 1.3f);
                }
                else DrawGem(g, icx - ir * 0.8f, icy - ir * 0.8f, ir * 1.6f, id == ZcCurrencyNotify.RedDiamond);
                DrawWalletAmount(g, id, amt, "", new RectangleF(tr.X + 2f, tr.Y, tr.Width - 8f, tr.Height), FitBold(g, amt.ToString("N0"), tr.Width - 8f, v).Size);
            }
        }

        // ---------------------------------------------------------------- 재화 획득 연출

        private sealed class Coin { public uint Cur, Share; public float OX, OY, Ang; public long Start; public int Idx; }
        private readonly List<Coin> _coins = new List<Coin>();
        private readonly List<GameViewer.Core.Logic.CoinEvent> _coinTmp = new List<GameViewer.Core.Logic.CoinEvent>();
        private readonly Dictionary<uint, PointF> _walletIcon = new Dictionary<uint, PointF>();     // 마지막으로 그린 지갑 알약의 아이콘 자리(코인이 향하는 곳)
        private readonly Dictionary<uint, uint> _coinPending = new Dictionary<uint, uint>();       // 아직 닿지 않은 코인의 몫(표시 숫자에서 뺀다)
        private readonly Dictionary<uint, long> _coinPulse = new Dictionary<uint, long>();
        private readonly Dictionary<uint, ulong> _popAmt = new Dictionary<uint, ulong>();
        private readonly Dictionary<uint, long> _popMs = new Dictionary<uint, long>();
        private const float CoinBurstMs = 320f, CoinWaitMs = 70f, CoinFlyMs = 430f;

        /// <summary>재화를 얻으면 쓰러진 자리에서 코인이 사방으로 튀어 올랐다가 지갑 알약으로 날아간다. 닿을 때마다 알약이 번쩍이고 숫자가 오르며, 아래로 "+N" 이 뜬다.</summary>
        /// <summary>
        /// 새 골드 획득을 받아 코인을 만들고, 그 몫을 '아직 닿지 않은 양'으로 올린다. 지갑 숫자(DrawWallet)보다 먼저 불러야 한다:
        /// 잔액은 통지가 오는 즉시 늘어나므로, 숫자를 먼저 그리면 한 프레임 동안 최종값이 보였다가 몫이 빠지며 내려간 뒤 다시 올라가 보인다.
        /// </summary>
        private void SpawnCoins(ViewerSession s, long now)
        {
            _coinTmp.Clear(); s.World.TakeCoinEvents(_coinTmp);
            for (int e = 0; e < _coinTmp.Count; ++e)
            {
                GameViewer.Core.Logic.CoinEvent ev = _coinTmp[e];
                if (!_walletIcon.ContainsKey(ev.CurrencyId) || _coins.Count >= 96) continue;          // 지갑에 그려지지 않는 재화는 연출 없이 숫자만 바뀐다
                int n = ev.Gained < 10 ? 2 : (ev.Gained < 50 ? 3 : (ev.Gained < 200 ? 4 : (ev.Gained < 1000 ? 6 : 8)));
                n = (int)Math.Min((uint)Math.Min(n, 96 - _coins.Count), ev.Gained);
                if (n <= 0) continue;
                uint share = ev.Gained / (uint)n, used = 0;
                for (int i = 0; i < n; ++i)
                {
                    uint sh = i == n - 1 ? ev.Gained - used : share; used += sh;
                    _coins.Add(new Coin { Cur = ev.CurrencyId, Share = sh, OX = ev.X, OY = ev.Y, Ang = (float)((i * 2.399963 + (ev.Ms % 97) * 0.13)), Start = now + i * 45L, Idx = i });
                }
                uint pend; _coinPending.TryGetValue(ev.CurrencyId, out pend); _coinPending[ev.CurrencyId] = pend + ev.Gained;
            }
        }

        private void DrawCoins(IGfx g, ViewerSession s, ViewState v, long now)
        {
            for (int i = _coins.Count - 1; i >= 0; --i)
            {
                Coin c = _coins[i];
                float age = now - c.Start;
                PointF target;
                if (!_walletIcon.TryGetValue(c.Cur, out target) || s.State != SessionState.InZone) { LandCoin(c, now); _coins.RemoveAt(i); continue; }
                if (age < 0) continue;
                if (age >= CoinBurstMs + CoinWaitMs + CoinFlyMs) { LandCoin(c, now); _coins.RemoveAt(i); continue; }
                float sx, sy; v.ToScreen(c.OX, c.OY, out sx, out sy); sy -= v.Px(0.5f);
                float dist = 26f + 14f * ((c.Idx * 5) % 3), ca = (float)Math.Cos(c.Ang), sa = (float)Math.Sin(c.Ang);
                float bt = Math.Min(1f, age / CoinBurstMs), be = 1f - (1f - bt) * (1f - bt);
                float bx = sx + ca * dist * be, by = sy + sa * dist * 0.45f * be - (float)Math.Sin(Math.PI * bt) * 34f + 10f * bt * bt;   // 위로 튀었다 떨어진다
                float px = bx, py = by, size = 15f;
                if (age > CoinBurstMs + CoinWaitMs)
                {
                    float ft = (age - CoinBurstMs - CoinWaitMs) / CoinFlyMs, fe = ft * ft * (2.2f - 1.2f * ft);       // 가속하며 빨려 든다
                    float ex = sx + ca * dist, ey = sy + sa * dist * 0.45f + 10f;
                    px = ex + (target.X - ex) * fe; py = ey + (target.Y - ey) * fe;
                    size = 15f - 4f * fe;
                    for (int k = 1; k <= 3; ++k)                                                                     // 꼬리
                    {
                        float tt = Math.Max(0f, ft - k * 0.07f), te = tt * tt * (2.2f - 1.2f * tt);
                        g.FillEllipse(_res.Brush(120 - k * 30, 255, 214, 90), ex + (target.X - ex) * te - 2f, ey + (target.Y - ey) * te - 2f, 4f, 4f);
                    }
                }
                DrawCoinSprite(g, c.Cur, px, py, size, age / 85f + c.Idx);
            }
            // "+N": 지갑 알약 아래로 떠올랐다 사라진다(같은 재화를 연달아 얻으면 합쳐진다)
            foreach (KeyValuePair<uint, long> kv in _popMs)
            {
                long age = now - kv.Value;
                PointF ic;
                if (age < 0 || age > 1000 || !_walletIcon.TryGetValue(kv.Key, out ic)) continue;
                float a = age > 650 ? 1f - (age - 650) / 350f : 1f;
                string txt = "+" + _popAmt[kv.Key].ToString("N0");
                Color col = WalletColor(kv.Key);
                _res.OutlinedText(g, txt, _res.Bold, Color.FromArgb((int)(255 * Math.Max(0f, a)), col), ic.X + 16f, (TopFrameOn(s) ? HudTopFrame.PillBottom(v) : WalletTop + WalletRowH) + 2f + age * 0.012f, _fmtLeft);
            }
        }

        private void LandCoin(Coin c, long now)
        {
            uint pend;
            if (_coinPending.TryGetValue(c.Cur, out pend)) _coinPending[c.Cur] = pend > c.Share ? pend - c.Share : 0u;
            if (c.Share == 0u) return;
            _coinPulse[c.Cur] = now;
            long pm; ulong pa;
            if (_popMs.TryGetValue(c.Cur, out pm) && now - pm <= 900 && _popAmt.TryGetValue(c.Cur, out pa)) _popAmt[c.Cur] = pa + c.Share; else _popAmt[c.Cur] = c.Share;
            _popMs[c.Cur] = now;
        }

        private void DrawCoinSprite(IGfx g, uint cur, float cx, float cy, float size, float spin)
        {
            float w = Math.Max(2f, size * Math.Abs((float)Math.Cos(spin)));          // 돌면서 폭이 줄었다 늘어난다
            Bitmap icon = CurrencyIcons.Get(cur);
            if (icon != null)
            {
                g.DrawImage(icon, new RectangleF(cx - w / 2f, cy - size / 2f, w, size));
                return;
            }
            Color c = cur == ZcCurrencyNotify.Gold ? Color.FromArgb(255, 205, 70) : Color.FromArgb(150, 210, 255);
            g.FillEllipse(_res.Brush(255, 90, 60, 16), cx - w / 2f - 1f, cy - size / 2f - 1f, w + 2f, size + 2f);
            g.FillEllipse(_res.Brush(c), cx - w / 2f, cy - size / 2f, w, size);
            g.FillEllipse(_res.Brush(120, 255, 255, 255), cx - w * 0.3f, cy - size * 0.35f, w * 0.35f, size * 0.3f);
        }

        private readonly Dictionary<int, long> _prevLeft = new Dictionary<int, long>();
        private readonly Dictionary<int, long> _readyAt = new Dictionary<int, long>();
        private readonly StringFormat _fmtRight = new StringFormat { Alignment = StringAlignment.Far };
        private readonly StringFormat _leftMid = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
        private readonly StringFormat _rightMid = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };

        private void DrawSkillBar(IGfx g, ViewerSession s, ViewState v, long now)
        {
            List<uint> skills = s.MySkills;
            int n = Math.Min(MaxSkillSlots, skills.Count);
            RectangleF r0 = SkillSlotRect(v, skills.Count, 0);
            float slot = SlotSize(v), total = StripWidth(n), x0 = r0.X, y = r0.Y;
            _hasMp = s.World.MyMaxMp > 0; _mp = s.World.MyMp;

            if (!HudFrame.Ready)                                                                   // 틀 그림이 없을 때만 코드로 그린 금속 판을 쓴다
            {
                // 독(dock): 슬롯 전체를 감싸는 금속 판. 크기가 같으면 한 번 그린 것을 붙인다.
                int dw = (int)Math.Ceiling(total + 24) + 8, dh = (int)Math.Ceiling(slot + 16) + 8;
                if (_dock == null || _dock.Width != dw || _dock.Height != dh)
                {
                    if (_dock != null) _dock.Dispose();
                    _dock = new Bitmap(dw, dh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (GdiGfx dg = GdiGfx.FromImage(_dock)) { dg.SmoothingMode = SmoothingMode.AntiAlias; BarArt.Dock(dg, _res, 4, 4, total + 24, slot + 16); }
                }
                g.DrawImageUnscaled(_dock, (int)(x0 - 12) - 4, (int)(y - 8) - 4);
            }

            // 선택한 대상까지의 거리: 사거리 밖인 스킬은 슬롯을 붉게 표시한다
            float dist = -1f;
            Entity tgt = s.World.Find(v.SelectedId);
            float px, py;
            if (tgt != null && !tgt.Dead && s.SelfPos(now, out px, out py)) { float tx, ty; tgt.PosAt(now, out tx, out ty); dist = (float)Math.Sqrt((tx - px) * (tx - px) + (ty - py) * (ty - py)); }
            HeroRow hero = s.Data.Hero(s.HeroId);
            DrawSlot(g, x0, y, slot, 0, KeyLabel(v, 0), "기본", null, null, 0, 0, hero != null ? "사거리 " + hero.AttackRange.ToString("0.#") : "", false, dist >= 0 && hero != null && dist > hero.AttackRange + 0.3, now);
            for (int i = 0; i < n; ++i)
            {
                if (skills[i] == 0) { DrawEmptySlot(g, s, i + 1, SkillSlotRect(v, skills.Count, i + 1).X, y, KeyLabel(v, i + 1), slot); continue; }       // 닫혔거나 비어 있는 칸
                SkillRow sk = s.Data.Skill(skills[i]);
                long left = s.SkillCooldownLeftMs(skills[i], now);
                long cd = sk != null ? sk.CooldownMs : 1;
                bool casting = s.World.Self.Casting && s.World.Self.CastSkillId == skills[i];
                string sub = sk == null ? "" : SkillSubLabel(sk);
                bool far = dist >= 0 && sk != null && !sk.IsSelf && !(sk.IsAlly && (tgt == null || !tgt.IsPlayer)) && !(sk.IsArea && sk.Range <= 1.5) && dist > sk.Range;
                DrawSlot(g, SkillSlotRect(v, skills.Count, i + 1).X, y, slot, i + 1, KeyLabel(v, i + 1), s.Data.SkillName(skills[i]), sk, SkillFxTable.For(s.Data, skills[i]), left, cd, sub, casting, far, now);
            }
        }

        /// <summary>스킬바 오른쪽(MP 구슬 옆)의 물약 칸 둘: 단축키, 종류, 보유 수량, 재사용 대기. 수량이 없으면 흐리게 보인다.</summary>
        private readonly int[] _potionLast = { -1, -1 };
        private readonly long[] _potionPopMs = { -100000, -100000 };
        private readonly long[] _potionUseMs = { -100000, -100000 };
        private readonly long[] _potionLeftPrev = { 0, 0 };                       // 지난 그리기의 남은 재사용 시간(끝났는지 알아내려고)
        private readonly long[] _potionReadyMs = { -100000, -100000 };            // 재사용 대기가 끝나 다시 쓸 수 있게 된 시각
        private readonly float[] _orbBase = { 0f, 0f };                           // 물약을 쓰던 순간의 구슬 비율(얼마나 찼는지 보여 주려고)
        private readonly bool[] _orbSurging = { false, false };

        private int _capLast = -1;
        private long _capPopMs = -100000, _capUseMs = -100000;

        /// <summary>물약 칸 둘 다음(오른쪽)에 놓이는 순간이동 캡슐 칸의 자리. 누름 판정과 그리기가 같이 쓴다.</summary>
        public static RectangleF CapsuleSlotRect(ViewState v, ViewerSession s)
        {
            if (HudFrame.Ready) return HudFrame.PotionSlot(v, 2);
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            RectangleF last = SkillSlotRect(v, count, n);
            const float size = 48f, gap = 8f;
            return new RectangleF(last.Right + 12f + 2f * OrbR - 16f + 14f + 2f * (size + gap), last.Top + (Slot - size) / 2f, size, size);
        }

        /// <summary>체력(k=0)/마나(k=1) 물약 칸의 자리. 누름 판정, 툴팁, 그리기가 같이 쓴다.</summary>
        public static RectangleF PotionSlotRect(ViewState v, ViewerSession s, int k)
        {
            if (HudFrame.Ready) return HudFrame.PotionSlot(v, k);
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            RectangleF last = SkillSlotRect(v, count, n);
            const float size = 48f, gap = 8f;
            return new RectangleF(last.Right + 12f + 2f * OrbR - 16f + 14f + k * (size + gap), last.Top + (Slot - size) / 2f, size, size);
        }

        /// <summary>물약 칸이 자동 사용 중인가(자동이면 눌러도 직접 쓰지 않는다).</summary>
        public static bool PotionAuto(ViewState v, int k) { return k == 0 ? v.Settings.AutoPotionHp : v.Settings.AutoPotionMp; }

        private void DrawCapsule(IGfx g, ViewerSession s, ViewState v, long now)
        {
            RectangleF r = CapsuleSlotRect(v, s);
            uint have = s.World.ItemCount(TeleportScroll.ItemId);
            if (!s.World.ItemsKnown) _capLast = -1;
            else
            {
                if (_capLast >= 0 && have > _capLast) _capPopMs = now;
                if (_capLast >= 0 && have < _capLast) _capUseMs = now;
                _capLast = (int)have;
            }
            long pa = now - _capPopMs, ua = now - _capUseMs;
            float pop = pa >= 0 && pa < 380 ? (float)Math.Sin(Math.PI * pa / 380) : 0f, use = ua >= 0 && ua < 760 ? 1f - ua / 760f : 0f;
            BarArt.CapsuleSlot(g, _res, r.X, r.Y, r.Width, have, TeleportScroll.Applicable(v.Rush), pop, use, now);
        }

        private void DrawPotions(IGfx g, ViewerSession s, ViewState v, long now)
        {
            DrawCapsule(g, s, v, now);
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            RectangleF last = SkillSlotRect(v, count, n);
            const long PopMs = 380;
            for (int k = 0; k < 2; ++k)
            {
                bool hp = k == 0;
                uint id = PotionBar.Pick(s.World, hp, v.Settings.PotionPolicy, PotionBar.Ratio(s.World, hp)), have = PotionBar.Total(s.World, hp);
                bool grand = have > 0 && PotionBar.IsGrand(id), auto = hp ? v.Settings.AutoPotionHp : v.Settings.AutoPotionMp;
                long left = s.World.ItemCooldownLeftMs(id, now);
                string key = KeyBindings.KeyName(v.Settings.Keys.Get(hp ? BindAction.PotionHp : BindAction.PotionMp));
                if (!s.World.ItemsKnown) _potionLast[k] = -1;
                else
                {
                    if (_potionLast[k] >= 0 && have > _potionLast[k]) _potionPopMs[k] = now;          // 수량이 늘었다
                    if (_potionLast[k] >= 0 && have < _potionLast[k]) _potionUseMs[k] = now;          // 하나 썼다
                    _potionLast[k] = (int)have;
                }
                long pa = now - _potionPopMs[k];
                float pop = pa >= 0 && pa < PopMs ? (float)Math.Sin(Math.PI * pa / PopMs) : 0f;
                long da = now - v.PotionDeniedMs[k], ua = now - _potionUseMs[k];
                float shake = da >= 0 && da < 260 ? (float)Math.Sin(da * 0.12) * 4f * (1f - da / 260f) : 0f;      // 못 쓸 때 좌우로 떨림
                float use = ua >= 0 && ua < 760 ? 1f - ua / 760f : 0f;                                            // 쓴 직후 번쩍
                if (_potionLeftPrev[k] > 0 && left <= 0 && have > 0) _potionReadyMs[k] = now;                       // 재사용 대기가 끝났고 재고가 있다
                _potionLeftPrev[k] = left;
                float ready = PotionFx.Ready(now - _potionReadyMs[k]);
                float autoTag = PotionFx.AutoTag(now - s.World.PotionAutoMs[k]);
                RectangleF pr = PotionSlotRect(v, s, k);
                BarArt.PotionSlot(g, _res, pr.X + shake, pr.Y, pr.Width, hp, grand, have, Math.Max(0f, Math.Min(1f, left / 1000f)), auto, key, pop, left, use, now, ready, autoTag);
            }
        }

        private static readonly System.Drawing.Imaging.ImageAttributes DimIcon = MakeDim();
        private static System.Drawing.Imaging.ImageAttributes MakeDim()
        {
            System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix(new float[][]
            {
                new float[] { 0.55f, 0, 0, 0, 0 }, new float[] { 0, 0.55f, 0, 0, 0 }, new float[] { 0, 0, 0.55f, 0, 0 }, new float[] { 0, 0, 0, 0.4f, 0 }, new float[] { 0, 0, 0, 0, 1 }
            });
            System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes();
            GfxAttr.SetColorMatrix(ia, cm);
            return ia;
        }

        /// <summary>스킬바의 닫힌 칸(레벨 부족: 그 칸에 들어갈 스킬을 흐리게 + 자물쇠 + 필요 레벨)과 열렸지만 빈 상점 칸("+" 상점).</summary>
        private void DrawEmptySlot(IGfx g, ViewerSession s, int slot, float x, float y, string key, float size)
        {
            // A replaced or locked slot must not inherit the previous skill's ready flash.
            _prevLeft.Remove(slot);
            _readyAt.Remove(slot);
            uint lockLv = s.SlotLockLevel(slot), des = s.DesignatedSkill(slot);
            using (GraphicsPath p = P.RoundPath(x, y, size, size, 8))
            {
                g.FillPath(_res.Brush(200, 20, 22, 30), p);
                Bitmap bmp = des != 0 ? SkillIcons.Get(des) : null;
                if (bmp != null)
                {
                    GfxState st = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.DrawImage(bmp, new Rectangle((int)x + 3, (int)y + 3, (int)size - 6, (int)size - 6), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, DimIcon);
                    g.Restore(st);
                }
                if (lockLv > 0) g.FillPath(_res.Brush(110, 0, 0, 0), p);
                BarArt.SlotFrame(g, _res, x, y, size, lockLv > 0 ? Color.FromArgb(150, 110, 116, 130) : Color.FromArgb(200, 214, 190, 128), false, 0f);
            }
            float cx = x + size / 2f, cy = y + size / 2f - 4f;
            if (lockLv > 0)
            {
                float lockScale = Math.Max(0.55f, Math.Min(1f, size / 48f));
                float badgeR = size * 0.24f;
                g.FillEllipse(_res.Brush(205, 12, 15, 23), cx - badgeR, cy - badgeR, badgeR * 2f, badgeR * 2f);
                g.DrawEllipse(_res.Pen(155, 186, 153, 88, 1f), cx - badgeR, cy - badgeR, badgeR * 2f, badgeR * 2f);
                BarArt.Lock(g, _res, cx, cy, lockScale);
                if (size >= 32f)
                    using (GraphicsPath level = P.RoundPath(x + 4f, y + size - 19f, size - 8f, 15f, 3f))
                        g.FillPath(_res.Brush(230, 12, 15, 23), level);
                _res.OutlinedText(g, "Lv " + lockLv, _res.Small, Color.FromArgb(255, 226, 140), cx, y + size - 12f, _res.Center);
            }
            else
            {
                _res.OutlinedText(g, "+", _res.Big, Color.FromArgb(255, 232, 160), cx, cy, _res.Center);
                _res.OutlinedText(g, "상점", _res.Small, Color.FromArgb(220, 210, 170), cx, y + size - 12f, _res.Center);
            }
            DrawHudKey(g, x, y, size, key, Color.FromArgb(150, 110, 116, 130));
        }

        /// <summary>칸을 끌고 있을 때: 원래 칸은 점선, 놓을 칸은 금색 테두리, 마우스 옆에는 스킬 이름표.</summary>
        private void DrawSlotDrag(IGfx g, ViewerSession s, ViewState v)
        {
            if (v.DragSlot <= 0 || !v.HasMouse) return;
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            if (v.DragSlot > n) return;
            RectangleF src = SkillSlotRect(v, count, v.DragSlot);
            using (Pen p = new Pen(Color.FromArgb(200, 220, 220, 220), 1.5f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, src.X, src.Y, src.Width, src.Height);
            for (int i = 1; i <= n; ++i)
            {
                RectangleF r = SkillSlotRect(v, count, i);
                if (i != v.DragSlot && r.Contains(v.MouseX, v.MouseY))
                    using (Pen p = new Pen(Color.FromArgb(240, 255, 210, 90), 3f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            }
            string name = s.Data.SkillName(s.MySkills[v.DragSlot - 1]);       // 끌 수 있는 칸은 스킬이 있는 칸뿐이다(GameCanvas 가 시작할 때 확인)
            using (Font f = new Font("Malgun Gothic", 10f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(name, f);
                RectangleF tag = new RectangleF(v.MouseX + 12, v.MouseY - sz.Height - 6, sz.Width + 12, sz.Height + 4);
                using (Brush b = new SolidBrush(Color.FromArgb(220, 24, 22, 30))) g.FillRectangle(b, tag);
                g.DrawString(name, f, Brushes.White, tag.X + 6, tag.Y + 2);
            }
        }

        private string KeyLabel(ViewState v, int slot)
        {
            return KeyBindings.KeyName(v.Settings.Keys.Get(slot == 0 ? BindAction.BasicAttack : (BindAction)(KeyBindings.FirstSkill + slot - 1)));
        }

        /// <summary>마우스가 올라간 스킬 칸의 설명(이름/모양/사거리/재사용/피해/효과)을 칸 위에 띄운다. 다른 창이 열려 있으면 띄우지 않는다.</summary>
        private void DrawSkillTip(IGfx g, ViewerSession s, ViewState v, long now)
        {
            if (!v.HasMouse || v.MapOpen || v.HeroSelectOpen || v.ZoneSelectOpen || v.ChatActive) return;
            int count = s.MySkills.Count, n = Math.Min(MaxSkillSlots, count);
            for (int i = 0; i <= n; ++i)
            {
                RectangleF r = SkillSlotRect(v, count, i);
                if (!r.Contains(v.MouseX, v.MouseY)) continue;
                List<TipLine> lines;
                if (i == 0) lines = SkillTip.BuildBasic(s.Data.Hero(s.HeroId), KeyLabel(v, 0));
                else
                {
                    uint sid = s.MySkills[i - 1];
                    if (sid == 0 && s.World.SkillBookKnown)
                    {
                        uint lk = s.SlotLockLevel(i), des = s.DesignatedSkill(i);
                        lines = new List<TipLine>();
                        lines.Add(new TipLine(lk > 0 ? (des != 0 ? s.Data.SkillName(des) : "잠긴 칸") + "   [" + KeyLabel(v, i) + "]" : "빈 상점 칸   [" + KeyLabel(v, i) + "]", TipKind.Title));
                        lines.Add(new TipLine(lk > 0 ? "Lv " + lk + " 에 열립니다" + (i <= ViewerSession.FixedSlots ? " (레벨이 되면 자동으로 얻습니다)" : "") : "눌러서 스킬 창에서 상점 스킬을 사거나 끼웁니다", TipKind.Note));
                        _tip.Draw(g, lines, r.X + r.Width / 2f, r.Y - 14f, v.Width, v.Height, true);
                        return;
                    }
                    SkillRow sk = s.Data.Skill(sid);
                    if (sk == null) return;
                    lines = SkillTip.Build(s.Data, sk, KeyLabel(v, i));
                    long left = s.SkillCooldownLeftMs(sk.Id, now);
                    if (left > 0) lines.Add(new TipLine("재사용 대기 " + (left / 1000.0).ToString("0.0") + "초 남음", TipKind.Note));
                }
                _tip.Draw(g, lines, r.X + r.Width / 2f, r.Y - 14f, v.Width, v.Height, true);
                return;
            }
        }

        /// <summary>마우스가 올라간 물약 칸/순간이동 캡슐 칸의 설명(이름, 짧은 효과, 보유 수량, 재사용 대기)를 칸 위에 간단히 띄운다.</summary>
        private const int TipDescMax = 16;          // 물약 툴팁에 그대로 싣는 효과 설명의 최대 글자 수

        private void DrawPotionTip(IGfx g, ViewerSession s, ViewState v, long now)
        {
            if (!v.HasMouse || v.MapOpen || v.HeroSelectOpen || v.ZoneSelectOpen || v.ChatActive) return;
            WorldModel w = s.World;
            for (int k = 0; k < 3; ++k)
            {
                RectangleF r = k < 2 ? PotionSlotRect(v, s, k) : CapsuleSlotRect(v, s);
                if (!r.Contains(v.MouseX, v.MouseY)) continue;
                List<TipLine> lines = new List<TipLine>();
                if (k < 2)
                {
                    bool hp = k == 0;
                    uint id = PotionBar.Pick(w, hp, v.Settings.PotionPolicy, PotionBar.Ratio(w, hp));
                    GameViewer.Core.Ui.ItemInfo info = WorldModel.ItemInfoOf(id);
                    string key = KeyBindings.KeyName(v.Settings.Keys.Get(hp ? BindAction.PotionHp : BindAction.PotionMp));
                    lines.Add(new TipLine((info != null ? info.Name : (hp ? "체력 물약" : "마나 물약")) + "   [" + key + "]", TipKind.Title));
                    if (info != null && !string.IsNullOrEmpty(info.Desc) && info.Desc.Length <= TipDescMax) lines.Add(new TipLine(info.Desc, TipKind.Effect));          // 짧은 효과 설명만(길면 툴팁이 커진다)
                    bool auto = PotionAuto(v, k);
                    int pct = hp ? v.Settings.AutoPotionHpPercent : v.Settings.AutoPotionMpPercent;
                    lines.Add(new TipLine("보유 " + PotionBar.Total(w, hp).ToString("N0") + "개" + (auto ? "  ·  자동 " + pct + "%" : ""), TipKind.Stat));
                    long left = w.ItemCooldownLeftMs(id, now);
                    if (left > 0) lines.Add(new TipLine("재사용 " + (left / 1000.0).ToString("0.0") + "초", TipKind.Note));
                }
                else
                {
                    GameViewer.Core.Ui.ItemInfo info = WorldModel.ItemInfoOf(TeleportScroll.ItemId);
                    lines.Add(new TipLine((info != null ? info.Name : "순간이동 캡슐"), TipKind.Title));
                    lines.Add(new TipLine("보유 " + w.ItemCount(TeleportScroll.ItemId).ToString("N0") + "개", TipKind.Stat));
                    lines.Add(new TipLine(TeleportScroll.Applicable(v.Rush) ? "누르면 이동" : "NPC/보스 위치를 먼저 누르세요", TipKind.Note));
                }
                _tip.Draw(g, lines, r.X + r.Width / 2f, r.Y - 6f, v.Width, v.Height, true);
                return;
            }
        }

        /// <summary>슬롯 아래 줄: 모양과 사거리(Self 는 효과 반경).</summary>
        private static string SkillSubLabel(SkillRow sk)
        {
            if (sk.IsSelf) return "자신 " + sk.Radius.ToString("0.#");
            string r = "R" + sk.Range.ToString("0.#");
            if (sk.IsArea) return "범위 " + r;
            if (sk.IsCone) return "부채꼴 " + r;
            if (sk.IsLine) return "직선 " + r;
            return sk.IsAlly ? "아군 " + r : r;
        }

        private Bitmap _dock;

        /// <summary>스킬 아이콘을 밝게 그리는 보정(밝기 x1.12, 올림 0.025). 어두운 원본 그림이 독 안에서 묻히지 않게 한다.</summary>
        private static readonly System.Drawing.Imaging.ImageAttributes BrightIcon = MakeBright();
        private static System.Drawing.Imaging.ImageAttributes MakeBright()
        {
            const float m = 1.12f, o = 0.025f;
            System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix(new float[][]
            {
                new float[] { m, 0, 0, 0, 0 }, new float[] { 0, m, 0, 0, 0 }, new float[] { 0, 0, m, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 }, new float[] { o, o, o, 0, 1 },
            });
            System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes();
            GfxAttr.SetColorMatrix(ia, cm);
            return ia;
        }
        private const int SlotPad = 6;
        private readonly Dictionary<string, Bitmap> _slotCache = new Dictionary<string, Bitmap>();

        /// <summary>스킬 칸의 바뀌지 않는 층(배경 그라데이션, 아이콘, 이름 띠, 이름, 사거리 글자, 쿨다운 어둡게/사거리 밖 붉게)을 그린 비트맵.
        /// variant: 1 = 쿨다운 중, 2 = 사거리 밖. 칸 밖으로 나가는 글자를 위해 사방에 SlotPad 만큼 여백을 둔다.</summary>
        private Bitmap SlotLayer(int idx, SkillRow sk, SkillFxInfo fx, string name, string sub, int variant, float size)
        {
            string key = idx + "|" + (sk != null ? sk.Id : 0u) + "|" + name + "|" + sub + "|" + variant + "|" + size;
            Bitmap bmp;
            if (_slotCache.TryGetValue(key, out bmp)) return bmp;
            bool cooling = (variant & 1) != 0, outOfRange = (variant & 2) != 0;
            int n = (int)Math.Ceiling(size) + SlotPad * 2;
            bmp = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (GdiGfx g = GdiGfx.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                float x = SlotPad, y = SlotPad;
                using (GraphicsPath p = P.RoundPath(x, y, size, size, 8))
                {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, size, size + 1), Color.FromArgb(240, 96, 106, 132), Color.FromArgb(240, 38, 44, 64), LinearGradientMode.Vertical))
                    g.FillPath(b, p);
                GfxState gs = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                Bitmap art = SkillIcons.Get(idx == 0 ? 0u : (sk != null ? sk.Id : 0u));
                if (art != null)
                {
                    InterpolationMode im = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(art, new Rectangle((int)x, (int)y, (int)Math.Ceiling(size), (int)Math.Ceiling(size)), 0, 0, art.Width, art.Height, GraphicsUnit.Pixel, BrightIcon);
                    g.InterpolationMode = im;
                }
                else
                {
                    float is_ = size * 0.58f;
                    Ui.SkillIcon(g, _res, x + (size - is_) / 2, y + 1, is_, sk, fx, idx == 0);
                }
                if (cooling) g.FillRectangle(_res.Brush(70, 6, 8, 14), x, y, size, size);   // 쿨다운 중엔 아이콘을 눌러 어둡게
                using (PathGradientBrush vb = new PathGradientBrush(p))               // 가장자리를 살짝 어둡게(안으로 들어간 느낌)
                {
                    vb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                    vb.SurroundColors = new Color[] { Color.FromArgb(96, 0, 0, 0) };
                    g.FillPath(vb, p);
                }
                using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(x, y, size, size * 0.5f + 1f), Color.FromArgb(48, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                    g.FillRectangle(gl, x, y, size, size * 0.5f);
                g.Restore(gs);
                if (outOfRange) g.FillPath(_res.Brush(60, 230, 40, 30), p);
                }
            }
            if (_slotCache.Count > 160) { foreach (Bitmap old in _slotCache.Values) old.Dispose(); _slotCache.Clear(); }
            _slotCache[key] = bmp;
            return bmp;
        }

        private void DrawHudKey(IGfx g, float x, float y, float size, string key, Color rim)
        {
            if (size < 20f || string.IsNullOrEmpty(key)) return;
            Font f = LevelFont(Math.Clamp(size * 0.20f, 6f, 11f));
            while (f.Size > 6f && g.MeasureString(key, f).Width > size - 8f)
                f = LevelFont(f.Size - 0.5f);
            if (g.MeasureString(key, f).Width > size - 8f) return;
            float w = Math.Max(14f, g.MeasureString(key, f).Width + 6f);
            float h = Math.Max(12f, g.MeasureString(key, f).Height + 1f);
            using (GraphicsPath plate = P.RoundPath(x + 2f, y + 2f, w, h, 3f))
            {
                g.FillPath(_res.Brush(240, 12, 18, 26), plate);
                g.DrawPath(_res.Pen(Color.FromArgb(200, rim), 1f), plate);
            }
            g.DrawString(key, f, _res.Brush(Color.FromArgb(255, 239, 205, 145)), new RectangleF(x + 2f, y + 2f, w, h), _res.Center);
        }

        private void DrawSlot(IGfx g, float x, float y, float size, int idx, string key, string name, SkillRow sk, SkillFxInfo fx, long leftMs, long cdMs, string sub, bool active, bool outOfRange, long now)
        {
            // 쿨다운이 막 끝난 순간을 잡아 번쩍임
            long prev;
            if (_prevLeft.TryGetValue(idx, out prev) && prev > 0 && leftMs <= 0) _readyAt[idx] = now;
            _prevLeft[idx] = leftMs;
            long ra; float flash = 0f;
            if (_readyAt.TryGetValue(idx, out ra)) flash = Math.Max(0f, 1f - (now - ra) / 420f);

            bool cooling = leftMs > 0 && cdMs > 0;
            bool noMp = _hasMp && sk != null && sk.MpCost > (uint)Math.Max(0, _mp);
            Color rim = active ? Color.FromArgb(255, 226, 130) : (cooling ? Color.FromArgb(120, 128, 138) : (noMp ? Color.FromArgb(105, 160, 245) : (outOfRange ? Color.FromArgb(225, 96, 84) : Color.FromArgb(214, 190, 128))));
            if (active)
                using (GraphicsPath gp = P.RoundPath(x - 3, y - 3, size + 6, size + 6, 10))
                    g.DrawPath(_res.Pen(110 + (int)(70 * Math.Sin(now / 110.0)), 255, 214, 110, 4f), gp);

            using (GraphicsPath p = P.RoundPath(x, y, size, size, 8))
            {
                // 아이콘/이름/사거리 글자는 바뀌지 않으므로 한 번 그려 둔 그림을 붙인다(매 프레임 확대 그리기·그라데이션을 하지 않는다)
                Bitmap layer = SlotLayer(idx, sk, fx, name, sub, (cooling ? 1 : 0) | (outOfRange ? 2 : 0), size);
                g.DrawImageUnscaled(layer, (int)Math.Round(x) - SlotPad, (int)Math.Round(y) - SlotPad);
                if (cooling)
                {
                    float frac = Math.Min(1f, leftMs / (float)cdMs);
                    float timerRadius = size * 0.34f;
                    GfxState g2 = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.FillPie(_res.Brush(155, 4, 8, 16), x - size * 0.22f, y - size * 0.22f, size * 1.44f, size * 1.44f, -90, 360 * frac);
                    // 쓸고 가는 경계선
                    double ang = (-90 + 360 * frac) * Math.PI / 180.0;
                    g.DrawLine(_res.Pen(150, 255, 255, 255, 1.4f), x + size / 2, y + size / 2, x + size / 2 + (float)Math.Cos(ang) * size, y + size / 2 + (float)Math.Sin(ang) * size);
                    g.Restore(g2);
                    g.FillEllipse(_res.Brush(120, 0, 0, 0), x + size / 2 - timerRadius, y + size / 2 - timerRadius, 2f * timerRadius, 2f * timerRadius);          // 숫자 밑받침(아이콘 위에서도 또렷하게)
                    g.DrawEllipse(_res.Pen(100, 210, 185, 125, 1f), x + size / 2 - timerRadius, y + size / 2 - timerRadius, 2f * timerRadius, 2f * timerRadius);
                    g.DrawArc(_res.Pen(220, 255, 216, 132, 1.8f), x + size / 2 - timerRadius, y + size / 2 - timerRadius, 2f * timerRadius, 2f * timerRadius, -90f, 360f * frac);
                    string remaining = leftMs >= 10000 ? Math.Ceiling(leftMs / 1000.0).ToString("0") : (Math.Ceiling(leftMs / 100.0) / 10.0).ToString("0.0");
                    Font timerFont = LevelFont(Math.Clamp(size * 0.30f, 6f, 20f));
                    while (timerFont.Size > 6f && (g.MeasureString(remaining, timerFont).Width > timerRadius * 1.8f || g.MeasureString(remaining, timerFont).Height > timerRadius * 1.8f))
                        timerFont = LevelFont(timerFont.Size - 0.5f);
                    _res.OutlinedText(g, remaining, timerFont, Color.White, x + size / 2, y + size / 2, _res.Center);
                }
                if (noMp && !cooling)
                {
                    GfxState g4 = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.FillPath(_res.Brush(130, 10, 22, 90), p);
                    g.Restore(g4);
                }
                if (!cooling && !noMp && !outOfRange && size >= 38f && sk != null && sk.MpCost > 0 && g.MeasureString(sk.MpCost.ToString(), _res.Small).Width + 6f <= size - 6f)
                    BarArt.Badge(g, _res, x + size - 3f, y + size - 3f, sk.MpCost.ToString(), noMp ? Color.FromArgb(255, 130, 120) : Color.FromArgb(150, 200, 255));
                if (flash > 0f)
                {
                    GfxState g3 = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.FillPath(_res.Brush((int)(110 * flash), 255, 246, 200), p);
                    g.Restore(g3);
                }
                BarArt.SlotFrame(g, _res, x, y, size, rim, active, flash);
                if (!cooling && !active && size >= 38f && (noMp || outOfRange))
                {
                    using (GraphicsPath status = P.RoundPath(x + 4f, y + size - 17f, size - 8f, 13f, 3f))
                        g.FillPath(_res.Brush(225, 10, 14, 23), status);
                    _res.OutlinedText(g, noMp ? "MP 부족" : "거리 초과", _res.Small, noMp ? Color.FromArgb(155, 205, 255) : Color.FromArgb(255, 155, 135), x + size / 2f, y + size - 10f, _res.Center);
                }
                if (!cooling && !noMp && !outOfRange && !active && size >= 24f && (sk == null || sk.MpCost == 0))
                {
                    float inset = 4f;
                    g.DrawLine(_res.Pen(150, 245, 211, 139, 1.4f), x + inset, y + size - inset, x + size - inset, y + size - inset);
                }
            }
            DrawHudKey(g, x, y, size, key, rim);
        }

        private void DrawMiniMap(IGfx g, ViewerSession s, ViewState v, long now)
        {
            RectangleF mm = MiniMapRect(s.Data, v);
            _mini.Draw(g, s, v, now, mm);
            DrawMapButton(g, v, MiniMapPanelRect(mm));
        }

        /// <summary>미니맵 왼쪽 위의 월드맵 단추: 접힌 지도 모양. 마우스가 올라가면 밝아지고 "월드맵" 이름표가 뜬다.</summary>
        private void DrawMapButton(IGfx g, ViewState v, RectangleF mm)
        {
            float x, y; MapButton.Origin(mm.X, mm.Y, out x, out y);
            float z = MapButton.Size;
            bool hot = v.MouseX >= 0 && MapButton.Hit(mm.X, mm.Y, v.MouseX, v.MouseY);
            using (GraphicsPath chip = P.RoundPath(x, y, z, z, 6f))
            {
                g.FillPath(_res.Brush(hot ? 225 : 170, hot ? 34 : 10, hot ? 40 : 14, hot ? 58 : 22), chip);
                g.DrawPath(_res.Pen(hot ? 255 : 150, 214, 186, 110, hot ? 1.6f : 1f), chip);
            }
            float l = x + 5f, r = x + z - 5f, t = y + 6f, b = y + z - 6f, w3 = (r - l) / 3f;
            Color gold = Color.FromArgb(hot ? 255 : 220, 240, 208, 130);
            PointF[] fold = { new PointF(l, t + 2f), new PointF(l + w3, t), new PointF(l + 2f * w3, t + 2f), new PointF(r, t), new PointF(r, b - 2f), new PointF(l + 2f * w3, b), new PointF(l + w3, b - 2f), new PointF(l, b) };
            g.FillPolygon(_res.Brush(hot ? 90 : 60, 240, 208, 130), fold);
            g.DrawPolygon(_res.Pen(gold, 1.2f), fold);
            g.DrawLine(_res.Pen(gold, 1f), l + w3, t, l + w3, b - 2f);
            g.DrawLine(_res.Pen(gold, 1f), l + 2f * w3, t + 2f, l + 2f * w3, b);
            if (hot)
            {
                const string label = "월드맵";
                float tw = g.MeasureString(label, _res.Small).Width + 12f;
                float tx = Math.Max(0f, Math.Min(v.Width - tw, x)), ty = Math.Max(0f, y - 22f);
                using (GraphicsPath tip = P.RoundPath(tx, ty, tw, 18f, 5f))
                {
                    g.FillPath(_res.Brush(225, 12, 14, 22), tip);
                    g.DrawPath(_res.Pen(170, 214, 186, 110, 1f), tip);
                }
                g.DrawString(label, _res.Small, _res.Brush(Color.FromArgb(236, 240, 232)), new RectangleF(tx, ty + 0.5f, tw, 18f), _res.Center);
            }
        }

        private void DrawLog(IGfx g, ViewerSession s, ViewState v, long now)
        {
            List<LogLine> log = s.World.Log;
            int shown = 0;
            float x = 10, y = v.Height - 10;
            for (int i = log.Count - 1; i >= 0 && shown < 8; --i)
            {
                LogLine l = log[i];
                if (!l.Feed) continue;
                long age = now - l.Ms;
                if (age > 12000) break;
                int a = age > 9000 ? (int)(255 * (12000 - age) / 3000) : 255;
                Color c = l.Level == 2 ? Color.FromArgb(255, 110, 110) : (l.Level == 1 ? Color.FromArgb(255, 210, 120) : Color.FromArgb(220, 235, 220));
                y -= 17;
                _res.OutlinedText(g, l.Text, _res.Normal, Color.FromArgb(Resources.Clamp(a), c), x, y, _fmtLeft);
                ++shown;
            }
        }

        /// <summary>아이템을 얻을 때마다 오른쪽(미니맵 위)에 쌓이는 획득 알림. 오른쪽에서 미끄러져 들어오고 사라질 때 옅어진다. 같은 아이템을 연달아 얻으면 수량이 올라간다.</summary>
        private void DrawPickupToasts(IGfx g, ViewerSession s, ViewState v, long now)
        {
            List<GameViewer.Core.Logic.ItemToast> list = s.World.Toasts.Items;
            _gainTmp.Clear(); s.World.TakeGainEvents(_gainTmp);
            if (list.Count == 0) return;
            RectangleF mm = MiniMapRect(s.Data, v);
            float right = v.Width - 14f, y = MiniMapPanelRect(mm).Y - 16f - 30f;
            float maxW = Math.Max(80f, Math.Min(340f, v.Width - 28f));
            float top = Math.Max(80f, HudTopFrame.Inset + 12f);
            int visible = Math.Max(0, Math.Min(list.Count, 1 + (int)Math.Floor((y - top) / 34f)));
            for (int i = list.Count - 1, yy = 0; i >= list.Count - visible; --i, ++yy)       // 새로 얻은 아이템: 그 알림의 아이콘 자리에서 가방 단추로 날아간다
            {
                GameViewer.Core.Logic.ItemToast ft = list[i];
                int at = _gainTmp.IndexOf(ft.ItemId);
                if (at < 0) continue;
                _gainTmp.RemoveAt(at);
                GameViewer.Core.Ui.ItemInfo fi = World_Info(ft.ItemId);
                string fc = ft.Count > 1 ? "  x" + ft.Count.ToString("N0") : "";
                string fn = FitPickupName(g, fi != null ? fi.Name : "아이템#" + ft.ItemId, fc, maxW);
                float fw = 58f + g.MeasureString(fn + fc, _res.Normal).Width;
                if (v.BagTarget.X >= 0f && _bagFlies.Count < 24) _bagFlies.Add(new BagFly { ItemId = ft.ItemId, X0 = right - fw + 24f, Y0 = y - yy * 34f + 16f, StartMs = now });
            }
            for (int i = list.Count - 1; i >= list.Count - visible; --i, y -= 34f)
            {
                GameViewer.Core.Logic.ItemToast t = list[i];
                long age = now - t.StartMs, left = GameViewer.Core.Logic.ItemToasts.LifeMs - (now - t.LastMs);
                float slide = age < 260 ? 1f - (float)Math.Pow(1.0 - age / 260.0, 3.0) : 1f;
                float fade = left < 500 ? Math.Max(0f, left / 500f) : 1f;
                float pop = (now - t.LastMs) < 160 ? 1f + 0.12f * (1f - (now - t.LastMs) / 160f) : 1f;       // 수량이 올라갈 때 살짝 튄다
                int a = (int)(255 * fade);
                if (a <= 4) continue;
                GameViewer.Core.Ui.ItemInfo info = World_Info(t.ItemId);
                int grade = info != null ? info.Grade : 0;
                int gc = global::Core.Ui.UiTheme.Grade(grade);
                Color gcol = Color.FromArgb(255, (gc >> 16) & 255, (gc >> 8) & 255, gc & 255);
                string name = info != null ? info.Name : "아이템#" + t.ItemId;
                string cnt = t.Count > 1 ? "  x" + t.Count.ToString("N0") : "";
                name = FitPickupName(g, name, cnt, maxW);
                float tw = g.MeasureString(name + cnt, _res.Normal).Width;
                float w = 44f + tw + 14f, h = 30f, x = right - w + (1f - slide) * (w + 20f);
                using (GraphicsPath p = P.RoundPath(x, y, w, h, 8f))
                {
                    using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb((int)(235 * fade), 25, 35, 46), Color.FromArgb((int)(225 * fade), 10, 15, 23), LinearGradientMode.Horizontal))
                        g.FillPath(b, p);
                    g.DrawPath(_res.Pen((int)(210 * fade), gcol.R, gcol.G, gcol.B, 1.3f), p);
                }
                g.FillRectangle(_res.Brush((int)(255 * fade), gcol.R, gcol.G, gcol.B), x + 1f, y + 5f, 3f, h - 10f);                 // 등급 색 띠
                if (grade >= 2)                                                                                                       // 고급 이상: 번쩍이는 광택이 한 번 훑는다
                {
                    float sh = (age % 1800) / 1800f;
                    if (age < 1800) g.FillRectangle(_res.Brush((int)(40 * fade), 255, 255, 255), x + 6f + (w - 14f) * sh, y + 2f, 6f, h - 4f);
                }
                GameViewer.App.Render.ItemGlyph.Draw(g, _res, t.ItemId, info, grade, x + 24f, y + h / 2f + 1f, 9f * pop);
                _res.OutlinedText(g, name, _res.Normal, Color.FromArgb(a, gcol), x + 42f, y + 5f, _fmtLeft);
                if (cnt.Length > 0) _res.OutlinedText(g, cnt, _res.Normal, Color.FromArgb(a, 255, 255, 255), x + 42f + g.MeasureString(name, _res.Normal).Width, y + 5f, _fmtLeft);
            }
        }

        private string FitPickupName(IGfx g, string name, string count, float maxWidth)
        {
            float available = Math.Max(0f, maxWidth - 58f - g.MeasureString(count, _res.Normal).Width);
            if (g.MeasureString(name, _res.Normal).Width <= available) return name;
            const string ellipsis = "…";
            if (g.MeasureString(ellipsis, _res.Normal).Width > available) return "";
            int end = name.Length;
            while (end > 0)
            {
                --end;
                if (end > 0 && char.IsLowSurrogate(name[end])) --end;
                string candidate = name.Substring(0, end) + ellipsis;
                if (g.MeasureString(candidate, _res.Normal).Width <= available) return candidate;
            }
            return ellipsis;
        }

        private sealed class BagFly { public uint ItemId; public float X0, Y0; public long StartMs; public bool Arrived; }
        private readonly List<BagFly> _bagFlies = new List<BagFly>();
        private readonly List<uint> _gainTmp = new List<uint>();

        /// <summary>획득 알림의 아이콘이 위로 휘어 올라 가방 단추로 빨려 들어간다. 도착하면 단추 둘레로 고리가 번진다.</summary>
        private void DrawBagFlies(IGfx g, ViewState v, long now)
        {
            if (_bagFlies.Count == 0 || v.BagTarget.X < 0f) { _bagFlies.Clear(); return; }
            const float FlyMs = 560f;
            for (int i = _bagFlies.Count - 1; i >= 0; --i)
            {
                BagFly f = _bagFlies[i];
                float age = now - f.StartMs;
                if (age > FlyMs + 340f) { _bagFlies.RemoveAt(i); continue; }
                GameViewer.Core.Ui.ItemInfo info = World_Info(f.ItemId);
                int grade = info != null ? info.Grade : 0;
                int gc = global::Core.Ui.UiTheme.Grade(grade);
                Color gcol = Color.FromArgb(255, (gc >> 16) & 255, (gc >> 8) & 255, gc & 255);
                float tx = v.BagTarget.X, ty = v.BagTarget.Y;
                if (age >= FlyMs && !f.Arrived) { f.Arrived = true; ++v.BagFlashSeq; v.BagFlashArgb = unchecked((int)(0xFF000000u | (uint)(gc & 0xFFFFFF))); }       // 닿는 순간 위쪽 가방 단추가 반짝인다
                if (age < FlyMs)
                {
                    float t = Math.Max(0f, age) / FlyMs, e = t * t * (3f - 2f * t);
                    float cx = f.X0 + (tx - f.X0) * e, cy = f.Y0 + (ty - f.Y0) * e - (float)Math.Sin(Math.PI * e) * 40f;     // 위로 휘어 올라간다
                    for (int k = 1; k <= 4; ++k)
                    {
                        float tt = Math.Max(0f, t - k * 0.05f), ee = tt * tt * (3f - 2f * tt);
                        float qx = f.X0 + (tx - f.X0) * ee, qy = f.Y0 + (ty - f.Y0) * ee - (float)Math.Sin(Math.PI * ee) * 40f, qr = 5f - k * 0.9f;
                        if (qr > 0.5f) g.FillEllipse(_res.Brush(110 - k * 22, gcol.R, gcol.G, gcol.B), qx - qr, qy - qr, qr * 2, qr * 2);
                    }
                    GameViewer.App.Render.ItemGlyph.Draw(g, _res, f.ItemId, info, grade, cx, cy, 9f - 3.5f * e);
                }
                else
                {
                    float u = (age - FlyMs) / 340f, rr = 14f + 14f * u;
                    g.DrawEllipse(_res.Pen((int)(230 * (1f - u)), gcol.R, gcol.G, gcol.B, 2.4f * (1f - u) + 0.6f), tx - rr, ty - rr, rr * 2, rr * 2);
                }
            }
        }

        private static GameViewer.Core.Ui.ItemInfo World_Info(uint id) { return GameViewer.Core.World.WorldModel.ItemInfoOf(id); }

        /// <summary>오른쪽 위 줄의 도움말 단추: 금빛 둥근 "?" + 이름. 도움말이 열려 있으면 "닫기"로 바뀐다. 눌러서 열고 닫는다(단축키 없음).</summary>
        private void DrawHelpHint(IGfx g, ViewerSession s, ViewState v)
        {
            string label = v.ShowHelp ? "닫기" : "도움말";
            float lw = g.MeasureString(label, _res.Small).Width;
            bool wallet = s.State == SessionState.InZone && s.World.Self != null;
            if (wallet && HudTopFrame.Ready)                                                                     // 틀의 도움말 알약: ? 문양은 그림에 박혀 있어서 이름만 적는다
            {
                RectangleF tr = HudTopFrame.Text(v, 4);
                v.HelpChip = HudTopFrame.HelpHit(v);
                _helpHintBottom = v.HelpChip.Bottom;
                bool fhot = v.MouseX >= 0 && v.HelpChip.Contains(v.MouseX, v.MouseY);
                {                                                                                                  // 금빛 둥근 "?"(아이콘은 틀 그림에 없어서 코드가 그린다)
                    float hx, hy, hr; HudTopFrame.Icon(v, 4, out hx, out hy, out hr); hr *= 0.85f;
                    using (GraphicsPath hd = P.EllipsePath(hx, hy, hr, hr))
                    {
                        using (LinearGradientBrush hg = GfxBrush.Linear(new RectangleF(hx - hr, hy - hr, 2 * hr, 2 * hr + 1f), Color.FromArgb(255, 250, 222, 140), Color.FromArgb(255, 170, 122, 40), 90f)) g.FillPath(hg, hd);
                        g.DrawPath(_res.Pen(220, 255, 240, 190, 1f), hd);
                    }
                    g.DrawString("?", _res.Bold, _res.Brush(Color.FromArgb(40, 26, 8)), new RectangleF(hx - hr, hy - hr - 1f, 2 * hr, 2 * hr + 2f), _res.Center);
                }
                if (fhot) using (GraphicsPath hp = P.RoundPath(tr.X - 2f, tr.Y + 2f, tr.Width + 4f, tr.Height - 4f, (tr.Height - 4f) / 2f)) g.FillPath(_res.Brush(34, 255, 236, 170), hp);
                _res.OutlinedText(g, label, _res.Small, Color.FromArgb(226, 232, 224), tr.X + tr.Width / 2f, tr.Y + tr.Height / 2f, _res.Center);
                return;
            }
            float h = 22f, w = 26f + lw + 12f, x = (wallet ? _cpRect.Right : WalletX) + 10f, y = ExpBarY + (ExpBarH - h) / 2f;       // 재화 줄 맨 끝(경험치바와 같은 줄)
            _helpHintBottom = y + h;
            v.HelpChip = new RectangleF(x, y, w, h);
            bool hot = v.MouseX >= 0 && v.HelpChip.Contains(v.MouseX, v.MouseY);
            DrawPlate(g, v.HelpChip, 11f, Color.FromArgb(214, 186, 110), 0.55f, hot);
            float mx = x + 12f, my = y + h / 2f;
            using (GraphicsPath md = P.EllipsePath(mx, my, 8f, 8f))
            {
                using (LinearGradientBrush mg = GfxBrush.Linear(new RectangleF(mx - 8f, my - 8f, 16f, 17f), Color.FromArgb(255, 250, 222, 140), Color.FromArgb(255, 170, 122, 40), 90f))
                    g.FillPath(mg, md);
                g.DrawPath(_res.Pen(220, 255, 240, 190, 1f), md);
            }
            g.DrawString("?", _res.Bold, _res.Brush(Color.FromArgb(40, 26, 8)), new RectangleF(mx - 8f, my - 9f, 16f, 18f), _res.Center);
            g.DrawString(label, _res.Small, _res.Brush(Color.FromArgb(226, 232, 224)), x + 24f, y + 4f);
        }

        private struct HelpRow { public string Key, Text; public HelpRow(string k, string t) { Key = k; Text = t; } }

        private static bool HasHangul(string s) { for (int i = 0; i < s.Length; ++i) if (s[i] >= 0xAC00 && s[i] <= 0xD7A3) return true; return false; }

        /// <summary>
        /// 도움말: 화면 가운데에 놓이는 카드. 금빛 제목 띠(? 문양 + 제목 + 오른쪽 위 X 닫기 단추) 아래에 조작 / 전투 / 화면 / 창 네 묶음을 2열로 나누고,
        /// 줄마다 단축키 칩(키는 금빛, 마우스/단추 설명은 푸른 회색)과 설명을 보여 준다. 맨 아래에는 몬스터 강함 표. 단축키 이름은 키 설정을 따라간다.
        /// </summary>
        private void DrawHelp(IGfx g, ViewState v)
        {
            KeyBindings kb = v.Settings.Keys;
            Func<BindAction, string> K = delegate (BindAction a) { return KeyBindings.KeyName(kb.Get(a)); };
            string[] titles = { "조작", "전투", "화면", "창" };
            HelpRow[][] sec = {
                new HelpRow[] { new HelpRow("좌클릭", "땅: 이동 / 적: 선택·추적 공격"), new HelpRow("우클릭", "누른 채로 이동"), new HelpRow("미니맵", "클릭해서 이동"), new HelpRow("G", "가까운 관문으로 이동(데모)"), new HelpRow("F6", "시험장(존 0) 지형 변경(치트)") },
                new HelpRow[] { new HelpRow(K(BindAction.Skill1) + "~" + K(BindAction.Skill9), "스킬(칸에 마우스: 설명)"), new HelpRow(K(BindAction.BasicAttack), "기본 공격"), new HelpRow(K(BindAction.CycleTarget), "대상 전환"), new HelpRow("체력 구슬 옆 단추", "자동 전투"), new HelpRow(K(BindAction.SelectBoss), "보스 돌진"), new HelpRow("Esc", "취소") },
                new HelpRow[] { new HelpRow(K(BindAction.FollowToggle), "시점 고정"), new HelpRow("휠 / +-", "확대·축소"), new HelpRow(K(BindAction.CenterCamera), "내 위치로"), new HelpRow("미니맵 모서리", "월드맵"), new HelpRow(K(BindAction.ToggleLog), "로그 창"), new HelpRow(K(BindAction.Screenshot), "스크린샷") },
                new HelpRow[] { new HelpRow(K(BindAction.HeroSelect), "영웅 선택"), new HelpRow(K(BindAction.InfoPanel), "정보 창"), new HelpRow(K(BindAction.ZoneSelect), "존 변경"), new HelpRow(K(BindAction.Chat), "채팅"), new HelpRow(K(BindAction.Reconnect), "재접속") },
            };
            const float RowH = 25f, TitleH = 32f, ColGap = 30f, PadX = 26f, PadTop = 62f, PadBottom = 44f, SecGap = 14f;
            Color gold = Color.FromArgb(255, 226, 130), accent = Color.FromArgb(255, 214, 186, 110);
            float colW = Math.Min(330f, (v.Width - 40f - 2f * PadX - ColGap) / 2f);
            if (colW < 200f) colW = 200f;
            float w = colW * 2f + ColGap + PadX * 2f;
            float leftH = TitleH + sec[0].Length * RowH + SecGap + TitleH + sec[1].Length * RowH;
            float rightH = TitleH + sec[2].Length * RowH + SecGap + TitleH + sec[3].Length * RowH;
            float colsH = Math.Max(leftH, rightH);
            float strengthH = SecGap + TitleH + RowH * 3f;                        // 맨 아래 가로 묶음: 몬스터 강함(설명 한 줄 + 2열 두 줄)
            float h = PadTop + colsH + strengthH + PadBottom;
            float x = (v.Width - w) / 2f, y = Math.Max(ExpBarY + UiDock.Size + 12f, (v.Height - h) / 2f - 20f);       // 가운데보다 조금 위, 맨 윗줄(재화/단추)은 가리지 않는다
            v.HelpCard = new RectangleF(x, y, w, h);
            v.HelpClose = new RectangleF(x + w - 40f, y + 11f, 26f, 26f);
            g.FillRectangle(_res.Brush(130, 0, 0, 0), 0, 0, v.Width, v.Height);
            Ui.Frame(g, _res, x, y, w, h, 12f, accent);

            // 제목 띠: 금빛이 왼쪽에서 옅어지는 띠 + ? 문양 + 제목 + 설명 + 닫기 단추
            using (GraphicsPath hp = P.RoundPath(x + 3f, y + 3f, w - 6f, 42f, 10f))
            using (LinearGradientBrush hb = GfxBrush.Linear(new RectangleF(x + 3f, y + 3f, w - 6f, 43f), Color.FromArgb(110, accent), Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
                g.FillPath(hb, hp);
            float mx = x + PadX + 4f, my = y + 25f;
            using (GraphicsPath md = P.EllipsePath(mx, my, 14f, 14f))
            {
                using (LinearGradientBrush mg = GfxBrush.Linear(new RectangleF(mx - 14f, my - 14f, 28f, 29f), Color.FromArgb(255, 250, 222, 140), Color.FromArgb(255, 150, 108, 36), LinearGradientMode.Vertical))
                    g.FillPath(mg, md);
                g.DrawPath(_res.Pen(230, 255, 240, 190, 1.2f), md);
            }
            g.DrawString("?", _res.Big, _res.Brush(Color.FromArgb(52, 34, 8)), new RectangleF(mx - 14f, my - 15f, 28f, 30f), _res.Center);
            _res.OutlinedText(g, "도움말", _res.Big, gold, x + PadX + 26f, y + 25f, _leftMid);
            float tw = g.MeasureString("도움말", _res.Big).Width;
            g.DrawString("조작과 화면 안내", _res.Small, _res.Brush(Color.FromArgb(170, 182, 172)), new RectangleF(x + PadX + 26f + tw + 12f, y + 14f, 220f, 22f), _leftMid);
            using (LinearGradientBrush ub = GfxBrush.Linear(new RectangleF(x + 14f, y + 47f, w - 28f, 2f), Color.FromArgb(200, accent), Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
                g.FillRectangle(ub, x + 14f, y + 47f, w - 28f, 1.6f);
            Ui.CloseButton(g, _res, v.HelpClose, v.HasMouse && v.HelpClose.Contains(v.MouseX, v.MouseY), accent);

            for (int i = 0; i < 4; ++i)
            {
                int col = i < 2 ? 0 : 1, idx = i < 2 ? i : i - 2;               // 앞 두 묶음은 왼쪽 열, 뒤 두 묶음은 오른쪽 열(위에서부터)
                float cx = x + PadX + col * (colW + ColGap), cy = y + PadTop;
                if (idx == 1) cy += TitleH + sec[col * 2].Length * RowH + SecGap;
                HelpSectionTitle(g, titles[i], cx, cy, colW, gold);
                for (int r = 0; r < sec[i].Length; ++r)
                {
                    float ry = cy + TitleH + r * RowH;
                    if ((r & 1) == 0) using (GraphicsPath st = P.RoundPath(cx - 4f, ry, colW + 8f, RowH, 6f)) g.FillPath(_res.Brush(16, 255, 255, 255), st);      // 한 줄 건너 은은한 줄무늬
                    float ex = KeyChip(g, sec[i][r].Key, cx, ry + 2f, RowH - 4f, HasHangul(sec[i][r].Key));
                    g.DrawString(sec[i][r].Text, _res.Small, _res.Brush(Color.FromArgb(226, 234, 226)), new RectangleF(ex + 10f, ry, cx + colW - ex - 10f, RowH), _leftMid);
                }
            }

            // 몬스터 강함: 필드의 이름 앞 ◆ 마크와 이름 색, 월드맵 서식지 색이 무엇을 뜻하는지
            float sy0 = y + PadTop + colsH + SecGap, sx0 = x + PadX, fullW = w - PadX * 2f;
            HelpSectionTitle(g, "몬스터 강함", sx0, sy0, fullW, gold);
            g.DrawString("이름 앞 ◆ 마크와 이름 색 = 내 전투력 대비 몬스터 강함", _res.Small, _res.Brush(Color.FromArgb(226, 234, 226)), new RectangleF(sx0, sy0 + TitleH, fullW, RowH), _leftMid);
            StrengthTier[] tiers = { StrengthTier.Weak, StrengthTier.Even, StrengthTier.Strong, StrengthTier.Deadly };
            for (int ti = 0; ti < tiers.Length; ++ti)
            {
                float tx0 = sx0 + (ti % 2) * (colW + ColGap), ty0 = sy0 + TitleH + RowH * (1 + ti / 2);
                Color tc = StrengthColors.Of(tiers[ti], Color.White);
                using (GraphicsPath pill = P.RoundPath(tx0 - 4f, ty0 + 1f, colW + 8f, RowH - 2f, 9f))
                {
                    g.FillPath(_res.Brush(Color.FromArgb(34, tc)), pill);
                    g.DrawPath(_res.Pen(Color.FromArgb(110, tc), 1f), pill);
                }
                StrengthColors.DrawMark(g, _res, tiers[ti], tx0 + 9f, ty0 + RowH / 2f, 11f);
                string lab = MonsterStrength.Label(tiers[ti]);
                g.DrawString(lab, _res.Small, _res.Brush(tc), new RectangleF(tx0 + 22f, ty0, 80f, RowH), _leftMid);
                g.DrawString(MonsterStrength.RangeText(tiers[ti]), _res.Small, _res.Brush(Color.FromArgb(176, 188, 178)), new RectangleF(tx0 + 102f, ty0, colW - 102f, RowH), _leftMid);
            }
            g.DrawString("단축키는 환경설정에서 바꿀 수 있습니다", _res.Small, _res.Brush(Color.FromArgb(130, 142, 134)), new RectangleF(x, y + h - 30f, w, 22f), _res.Center);
        }

        /// <summary>도움말 묶음 제목: 금빛 마름모 + 제목 + 오른쪽으로 옅어지는 금선.</summary>
        private void HelpSectionTitle(IGfx g, string title, float x, float y, float w, Color gold)
        {
            float dy = y + 14f;
            g.FillPolygon(_res.Brush(gold), new PointF[] { new PointF(x + 4f, dy - 4.5f), new PointF(x + 8.5f, dy), new PointF(x + 4f, dy + 4.5f), new PointF(x - 0.5f, dy) });
            g.DrawString(title, _res.Bold, _res.Brush(gold), x + 15f, y + 4f);
            using (LinearGradientBrush dv = GfxBrush.Linear(new RectangleF(x, y + 24f, w, 2f), Color.FromArgb(200, 240, 206, 120), Color.FromArgb(0, 240, 206, 120), 0f))
                g.FillRectangle(dv, x, y + 25f, w, 1.5f);
        }
    }
}
