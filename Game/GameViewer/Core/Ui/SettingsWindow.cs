//***************************************************************************
// SettingsWindow.cs : 환경설정 창. 소리 / 화면 / 조작(키 설정) / 물약(자동 사용) 탭. ViewSettings 를 직접 고치고 바뀔 때마다 Changed 를 부른다(적용+저장).
// 키 설정: 줄을 누르면 "키를 누르세요" 상태가 되어 다음 키를 그 동작에 묶는다(Esc 취소, Backspace/Delete 기본값, 이미 쓰는 키는 서로 맞바꿈).
//***************************************************************************
using System;
using System.Globalization;
using GameViewer.Core.Logic;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class SettingsWindow : UiWindow
    {
        public const string WindowId = "settings2";
        private static readonly string[] TabNames = { "소리", "화면", "조작", "아이템", "HUD", "고급" };
        private readonly ViewSettings _s;
        private readonly Action _changed;
        private readonly UiPanel[] _pages = new UiPanel[6];
        private readonly UiScrollList _keys;
        private readonly UiLabel _keyMsg;
        private readonly UiTabBar _tabs;
        private int _capture = -1;                 // 키를 기다리는 동작(BindAction), 없으면 -1
        private string _msg = "";

        public SettingsWindow(ViewSettings settings, Action changed) : base(WindowId, "환경설정", UiWindowSize.DialogW, UiWindowSize.DialogH)
        {
            _s = settings; _changed = changed;
            _tabs = Add(new UiTabBar(TabNames, new UiRect(16, 38, 408, 28), delegate (int i) { EndCapture(); _msg = ""; ShowPage(i); }));
            for (int i = 0; i < _pages.Length; ++i)
            {
                _pages[i] = Add(new UiPanel(new UiRect(16, 76, 408, 296)) { Fill = 0, Border = 0 });
                _pages[i].Visible = i == 0;
            }

            // 소리
            UiPanel p = _pages[0];
            p.Add(new UiPanel(new UiRect(2, 4, 404, 76)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 86, 404, 76)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiCheckbox("효과음 켜기", new UiRect(8, 12, 380, 26), _s.SfxOn, v => { _s.SfxOn = v; Apply(); }));
            p.Add(new UiSlider("효과음 크기", new UiRect(8, 46, 392, 28), 0, 100, _s.VolumePercent, v => { _s.VolumePercent = v; Apply(); }) { Step = 5, Format = Pct });
            p.Add(new UiCheckbox("배경음악 켜기", new UiRect(8, 94, 380, 26), _s.BgmOn, v => { _s.BgmOn = v; Apply(); }));
            p.Add(new UiSlider("배경음악 크기", new UiRect(8, 128, 392, 28), 0, 100, _s.BgmVolumePercent, v => { _s.BgmVolumePercent = v; Apply(); }) { Step = 5, Format = Pct });
            p.Add(new UiLabel("소리 장치를 쓸 수 없으면 켜도 들리지 않습니다.", new UiRect(8, 176, 392, 20), new UiTextStyle(12, UiTheme.TextDim)));

            // 화면
            p = _pages[1];
            p.Add(new UiPanel(new UiRect(2, 4, 404, 44)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 50, 404, 154)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 208, 404, 44)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiLabel("그래픽 품질", new UiRect(8, 12, 110, 28), new UiTextStyle(15, UiTheme.Text)));
            UiButton q = p.Add(new UiButton("", new UiRect(124, 12, 120, 28), null));
            q.Text = ViewSettings.QualityName(_s.Quality);
            q.Click = delegate { _s.CycleQuality(); q.Text = ViewSettings.QualityName(_s.Quality); Apply(); };
            p.Add(new UiLabel("높음 → 중간 → 낮음", new UiRect(254, 12, 150, 28), new UiTextStyle(13, UiTheme.TextDim)));
            p.Add(new UiCheckbox("FPS/통신 정보 표시", new UiRect(8, 54, 380, 26), _s.ShowFps, v => { _s.ShowFps = v; Apply(); }));
            p.Add(new UiCheckbox("피해 숫자 표시", new UiRect(8, 84, 380, 26), _s.ShowDamageNumbers, v => { _s.ShowDamageNumbers = v; Apply(); }));
            p.Add(new UiCheckbox("화면 효과(저체력 테두리, 피격 번쩍임)", new UiRect(8, 114, 380, 26), _s.ShowScreenFx, v => { _s.ShowScreenFx = v; Apply(); }));
            p.Add(new UiCheckbox("날씨와 낮밤 색조", new UiRect(8, 144, 380, 26), _s.WeatherOn, v => { _s.WeatherOn = v; Apply(); }));
            p.Add(new UiCheckbox("화면 흔들림 줄이기", new UiRect(8, 174, 380, 26), _s.ReduceShake, v => { _s.ReduceShake = v; Apply(); }));
            p.Add(new UiSlider("타격감 세기", new UiRect(8, 216, 392, 28), 0, 150, _s.FeedbackPercent, v => { _s.FeedbackPercent = v; Apply(); }) { Step = 10, Format = Pct });

            p.Add(new UiPanel(new UiRect(2, 254, 404, 36)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            UiButton scaleButton = p.Add(new UiButton("", new UiRect(124, 258, 120, 28), null));
            scaleButton.Text = Pct(_s.UiScalePercent);
            p.Add(new UiLabel("UI 크기", new UiRect(8, 258, 110, 28), new UiTextStyle(15, UiTheme.Text)));
            scaleButton.Click = delegate
            {
                int current = _s.UiScalePercent;
                _s.UiScalePercent = current < 110 ? 110 : current < 125 ? 125 : current < 150 ? 150 : 100;
                scaleButton.Text = Pct(_s.UiScalePercent); Apply();
            };
            p.Add(new UiButton("기본값", new UiRect(254, 258, 146, 28), delegate
            {
                _s.UiScalePercent = ViewSettings.DefaultUiScalePercent;
                scaleButton.Text = Pct(_s.UiScalePercent); Apply();
            }));

            // 조작
            p = _pages[2];
            _keys = p.Add(new UiScrollList(new UiRect(0, 0, 408, 232), 30, delegate { return KeyBindings.ActionCount; }));
            _keys.DrawRow = DrawKeyRow;
            _keys.SelectChanged = delegate (int i) { _capture = i; _msg = i >= 0 ? "새로 쓸 키를 누르세요. (Esc 취소, Backspace 기본값)" : ""; };
            _keys.Activate = delegate (int i) { _capture = i; _msg = "새로 쓸 키를 누르세요. (Esc 취소, Backspace 기본값)"; };
            _keyMsg = p.Add(new UiLabel("", new UiRect(0, 240, 408, 20), new UiTextStyle(12, UiTheme.Gold)) { TextFn = delegate { return _msg; } });
            p.Add(new UiButton("모두 기본값", new UiRect(0, 264, 120, 28), delegate { _s.Keys.ResetAll(); _msg = "모든 키를 기본값으로 되돌렸습니다"; EndCapture(); Apply(); }));
            p.Add(new UiLabel("줄을 누른 뒤 키를 누르면 바뀝니다.", new UiRect(130, 264, 278, 28), new UiTextStyle(11, UiTheme.TextDim)));

            // 아이템(물약/줍기/순간이동): 체력/MP 가 기준 아래로 내려가면 자동으로 쓴다. 일반/고급 중 무엇을 먼저 쓸지는 단축키와 자동 사용이 함께 따른다.
            p = _pages[3];
            p.Add(new UiPanel(new UiRect(2, 2, 404, 66)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 72, 404, 66)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 142, 404, 82)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiPanel(new UiRect(2, 226, 404, 32)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMutedGold, Radius = 5 });
            p.Add(new UiCheckbox("체력 물약 자동 사용", new UiRect(8, 6, 380, 26), _s.AutoPotionHp, v => { _s.AutoPotionHp = v; Apply(); }));
            p.Add(new UiSlider("체력 기준", new UiRect(8, 36, 392, 28), 10, 90, _s.AutoPotionHpPercent, v => { _s.AutoPotionHpPercent = v; Apply(); }) { Step = 5, Format = Pct });
            p.Add(new UiCheckbox("마나 물약 자동 사용", new UiRect(8, 76, 380, 26), _s.AutoPotionMp, v => { _s.AutoPotionMp = v; Apply(); }));
            p.Add(new UiSlider("마나 기준", new UiRect(8, 106, 392, 28), 10, 90, _s.AutoPotionMpPercent, v => { _s.AutoPotionMpPercent = v; Apply(); }) { Step = 5, Format = Pct });
            p.Add(new UiLabel("쓰는 순서", new UiRect(8, 148, 110, 28), new UiTextStyle(15, UiTheme.Text)));
            UiButton pb = p.Add(new UiButton("", new UiRect(124, 148, 150, 28), null));
            pb.Text = ViewSettings.PolicyName(_s.PotionPolicy);
            pb.Click = delegate { _s.CyclePolicy(); pb.Text = ViewSettings.PolicyName(_s.PotionPolicy); Apply(); };
            p.Add(new UiLabel("누를 때마다 바뀝니다", new UiRect(282, 148, 120, 28), new UiTextStyle(11, UiTheme.TextDim)));
            p.Add(new UiLabel("위급할 때만 고급: 평소엔 일반 물약, 최대치의 " + PotionBar.CriticalPercent + "% 이하일 때 고급 물약", new UiRect(8, 184, 392, 20), new UiTextStyle(12, UiTheme.TextDim)));
            p.Add(new UiLabel("물약이 없거나 재사용 대기 중이면 쓰지 않습니다. 끄면 단축키로만 씁니다.", new UiRect(8, 204, 392, 20), new UiTextStyle(12, UiTheme.TextDim)));

            p.Add(new UiCheckbox("가까이 있는 아이템 자동으로 줍기", new UiRect(8, 228, 392, 26), _s.AutoPickup, v => { _s.AutoPickup = v; Apply(); }));

            p = _pages[4];
            p.Add(new UiLabel("HUD 크기 (누르면 변경)", new UiRect(8, 4, 392, 28), new UiTextStyle(15, UiTheme.Text)));
            p.Add(new UiLabel("상단 HUD", new UiRect(8, 42, 190, 32), new UiTextStyle(15, UiTheme.Text)));
            UiButton hud0 = p.Add(new UiButton(Pct(_s.TopHudScalePercent), new UiRect(204, 42, 100, 32), null));
            hud0.Click = delegate { int cur = _s.TopHudScalePercent; _s.TopHudScalePercent = cur < 110 ? 110 : cur < 115 ? 115 : cur < 125 ? 125 : cur < 150 ? 150 : 100; hud0.Text = Pct(_s.TopHudScalePercent); Apply(); };
            p.Add(new UiButton("기본값", new UiRect(312, 42, 88, 32), delegate { _s.TopHudScalePercent = 110; hud0.Text = Pct(_s.TopHudScalePercent); Apply(); }));
            p.Add(new UiLabel("전투 HUD", new UiRect(8, 90, 190, 32), new UiTextStyle(15, UiTheme.Text)));
            UiButton hud1 = p.Add(new UiButton(Pct(_s.CombatHudScalePercent), new UiRect(204, 90, 100, 32), null));
            hud1.Click = delegate { int cur = _s.CombatHudScalePercent; _s.CombatHudScalePercent = cur < 110 ? 110 : cur < 115 ? 115 : cur < 125 ? 125 : cur < 150 ? 150 : 100; hud1.Text = Pct(_s.CombatHudScalePercent); Apply(); };
            p.Add(new UiButton("기본값", new UiRect(312, 90, 88, 32), delegate { _s.CombatHudScalePercent = 110; hud1.Text = Pct(_s.CombatHudScalePercent); Apply(); }));
            p.Add(new UiLabel("메뉴", new UiRect(8, 138, 190, 32), new UiTextStyle(15, UiTheme.Text)));
            UiButton hud2 = p.Add(new UiButton(Pct(_s.DockScalePercent), new UiRect(204, 138, 100, 32), null));
            hud2.Click = delegate { int cur = _s.DockScalePercent; _s.DockScalePercent = cur < 110 ? 110 : cur < 115 ? 115 : cur < 125 ? 125 : cur < 150 ? 150 : 100; hud2.Text = Pct(_s.DockScalePercent); Apply(); };
            p.Add(new UiButton("기본값", new UiRect(312, 138, 88, 32), delegate { _s.DockScalePercent = 115; hud2.Text = Pct(_s.DockScalePercent); Apply(); }));
            p.Add(new UiLabel("퀘스트 알림창", new UiRect(8, 186, 190, 32), new UiTextStyle(15, UiTheme.Text)));
            UiButton hud3 = p.Add(new UiButton(Pct(_s.TrackerScalePercent), new UiRect(204, 186, 100, 32), null));
            hud3.Click = delegate { int cur = _s.TrackerScalePercent; _s.TrackerScalePercent = cur < 110 ? 110 : cur < 115 ? 115 : cur < 125 ? 125 : cur < 150 ? 150 : 100; hud3.Text = Pct(_s.TrackerScalePercent); Apply(); };
            p.Add(new UiButton("기본값", new UiRect(312, 186, 88, 32), delegate { _s.TrackerScalePercent = 100; hud3.Text = Pct(_s.TrackerScalePercent); Apply(); }));

            p = _pages[5];
            var engine = GameViewer.Core.Config.EngineConfig.Pending;
            var graphics = engine.Graphics;
            var status = p.Add(new UiLabel("저장 후 게임을 재시작하세요.", new UiRect(8, 244, 392, 20), new UiTextStyle(12, UiTheme.TextDim)));
            p.Add(new UiCheckbox("3D 렌더링", new UiRect(8, 8, 192, 28), graphics.Enable3D, v => graphics.Enable3D = v));
            p.Add(new UiCheckbox("3D 존", new UiRect(208, 8, 192, 28), graphics.Enable3DZone, v => graphics.Enable3DZone = v));
            p.Add(new UiCheckbox("Scene FBO", new UiRect(8, 40, 192, 28), graphics.EnableSceneFramebuffer, v => graphics.EnableSceneFramebuffer = v));
            p.Add(new UiCheckbox("GPU 수면", new UiRect(208, 40, 192, 28), graphics.EnableGpuWater, v => graphics.EnableGpuWater = v));
            p.Add(new UiCheckbox("후처리", new UiRect(8, 72, 192, 28), graphics.EnablePostProcessing, v => graphics.EnablePostProcessing = v));
            p.Add(new UiCheckbox("3D 몬스터", new UiRect(208, 72, 192, 28), graphics.Enable3DMonster, v => graphics.Enable3DMonster = v));
            p.Add(new UiCheckbox("PBR", new UiRect(8, 104, 192, 28), graphics.EnablePbr, v => graphics.EnablePbr = v));
            p.Add(new UiCheckbox("GL UI", new UiRect(208, 104, 192, 28), graphics.EnableGlUi, v => graphics.EnableGlUi = v));
            p.Add(new UiCheckbox("Direct Atlas", new UiRect(8, 136, 192, 28), graphics.EnableDirectAtlas, v => graphics.EnableDirectAtlas = v));
            p.Add(new UiCheckbox("텍스트 캐시", new UiRect(208, 136, 192, 28), graphics.EnableTextCache, v => graphics.EnableTextCache = v));
            p.Add(new UiCheckbox("판다 3D", new UiRect(8, 168, 192, 28), graphics.EnablePanda, v => graphics.EnablePanda = v));
            p.Add(new UiCheckbox("성능 로그", new UiRect(208, 168, 192, 28), engine.Diagnostics.EnablePerformanceLog, v => engine.Diagnostics.EnablePerformanceLog = v));
            p.Add(new UiCheckbox("3D 시작 숲", new UiRect(208, 208, 192, 28), graphics.EnableForestBackdrop, v => graphics.EnableForestBackdrop = v));
            p.Add(new UiButton("엔진 설정 저장", new UiRect(8, 208, 180, 30), delegate {
                string error;
                status.Text = GameViewer.Core.Config.EngineConfig.TrySave(out error) ? "저장 완료: 게임을 재시작하세요." : "저장 실패: " + error;
            }));

            Add(new UiButton("닫기", new UiRect(170, 384, 100, 30), Close));
        }

        public override void OnClose()
        {
            EndCapture();
            _msg = "";
            base.OnClose();
        }

        private static string Pct(int v) { return v.ToString(CultureInfo.InvariantCulture) + "%"; }

        private void Apply() { if (_changed != null) _changed(); }

        public UiTabBar Tabs { get { return _tabs; } }
        public UiScrollList KeyList { get { return _keys; } }
        public bool Capturing { get { return _capture >= 0 && _tabs.Selected == 2; } }

        private void ShowPage(int i) { for (int k = 0; k < _pages.Length; ++k) _pages[k].Visible = k == i; }

        private void DrawKeyRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            UiRect card = new UiRect(r.X + 2, r.Y + 1, r.W - 4, r.H - 2);
            c.Gradient(card, sel ? UiTheme.SurfaceSelected : hover ? UiTheme.SurfaceHover : UiTheme.SurfaceRaised, UiTheme.SurfaceDeep, 4);
            c.Stroke(card, sel ? UiTheme.Gold : unchecked((int)0xFF53616D), 1f, 4);
            BindAction a = (BindAction)i;
            c.Text(KeyBindings.ActionName(a), new UiRect(r.X + 10, r.Y, r.W - 170, r.H), new UiTextStyle(13, UiTheme.Text));
            bool cap = Capturing && _capture == i;
            UiRect chip = new UiRect(r.Right - 140, r.Y + 3, 124, r.H - 8);
            c.Gradient(chip, cap ? UiTheme.WithAlpha(UiTheme.Gold, 110) : unchecked((int)0xFF0A0D12), cap ? UiTheme.WithAlpha(UiTheme.Gold, 40) : unchecked((int)0xFF1E2530), 5);
            c.Stroke(chip, cap ? UiTheme.Gold : unchecked((int)0xFF4A5360), 1.4f, 5);
            c.Text(cap ? "키를 누르세요…" : KeyBindings.KeyName(_s.Keys.Get(a)), chip, new UiTextStyle(12, _s.Keys.IsDefault(a) || cap ? UiTheme.Text : UiTheme.Good, UiAlign.Center, true));
        }

        // 선택도 풀어야 같은 줄을 다시 눌렀을 때 다시 키 입력을 기다린다(선택이 안 바뀌면 SelectChanged 가 안 불린다).
        private void EndCapture() { _capture = -1; _keys.Selected = -1; }

        public override bool OnKeyDown(int vk)
        {
            if (!Capturing) return false;
            BindAction a = (BindAction)_capture;
            if (vk == 27) { EndCapture(); _msg = ""; return true; }
            if (vk == 8 || vk == 46)
            {
                _s.Keys.Reset(a); _msg = KeyBindings.ActionName(a) + ": 기본 키(" + KeyBindings.KeyName(_s.Keys.Get(a)) + ")로 되돌렸습니다"; EndCapture(); Apply(); return true;
            }
            BindAction other;
            BindResult r = _s.Keys.Set(a, vk, out other);
            if (r == BindResult.Reserved) { _msg = KeyBindings.KeyName(vk) + " 키는 쓸 수 없습니다(예약된 키)"; return true; }
            _msg = KeyBindings.ActionName(a) + ": " + KeyBindings.KeyName(vk) + (r == BindResult.Swapped ? "  (" + KeyBindings.ActionName(other) + " 와 키를 맞바꿨습니다)" : "");
            EndCapture();
            Apply();
            return true;
        }
    }
}
