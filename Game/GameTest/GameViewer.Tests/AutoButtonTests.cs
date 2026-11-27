using System;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;

namespace GameViewer.Tests
{
    /// <summary>자동 전투 단추: 위치, 상태, 누름 판정, 누르면 바뀌는 것.</summary>
    public static class AutoButtonTests
    {
        public static void Rules()
        {
            float cx, cy;
            AutoButton.Center(300f, 668f, out cx, out cy);
            T.Eq(300f - AutoButton.Gap - AutoButton.Radius - AutoButton.RingPad, cx, "the button sits left of the HP orb with a gap");
            T.Eq(668f, cy, "the button is level with the orb center");
            T.Check(cx + AutoButton.Radius + AutoButton.RingPad <= 300f - AutoButton.Gap + 0.01f, "the metal ring does not touch the orb");
            T.Eq(2f * (AutoButton.Radius + AutoButton.RingPad) + AutoButton.Gap, AutoButton.Span, "span = ring diameter + gap");
            T.Check(AutoButton.Hit(cx, cy, cx, cy) && AutoButton.Hit(cx, cy, cx + AutoButton.Radius + 2f, cy), "center and a bit outside the rim hit");
            T.Check(!AutoButton.Hit(cx, cy, cx + AutoButton.Radius + 6f, cy) && !AutoButton.Hit(cx, cy, cx, cy + 40f), "far away misses");

            T.Check(MapButton.Hit(100f, 200f, 100f + MapButton.Inset + 1f, 200f + MapButton.Inset + 1f) && !MapButton.Hit(100f, 200f, 100f + MapButton.Inset + MapButton.Size + 1f, 210f) && !MapButton.Hit(100f, 200f, 101f, 201f), "map button hit area sits inside the minimap corner");
            T.Eq(AutoButtonState.Off, AutoButton.State(PilotMode.Off, null), "off");
            T.Eq(AutoButtonState.On, AutoButton.State(PilotMode.Auto, null), "auto is on");
            T.Eq(AutoButtonState.Chase, AutoButton.State(PilotMode.Chase, null), "chase");
            T.Check(AutoButton.PressTurnsOn(AutoButtonState.Off) && AutoButton.PressTurnsOn(AutoButtonState.Chase) && AutoButton.PressTurnsOn(AutoButtonState.Standby), "pressing anything but on turns auto on");
            T.Check(!AutoButton.PressTurnsOn(AutoButtonState.On), "pressing on turns auto off");
            foreach (AutoButtonState s in new[] { AutoButtonState.Off, AutoButtonState.On, AutoButtonState.Chase, AutoButtonState.Standby })
            {
                T.Check(AutoButton.Label(s).Length > 0, "label for " + s);
                T.Check(AutoButton.Tip(s, "X").EndsWith("(X)") && !AutoButton.Tip(s, "").Contains("("), "tip shows the key only when one is bound (" + s + ")");
            }
        }

        public static void WithRush()
        {
            ViewerConfig cfg = new ViewerConfig(); cfg.DataDir = Program.Dir("GameData"); cfg.HeroId = 1; cfg.CharId = 5000;
            GameData d = GameData.Load(cfg.DataDir, cfg.ZoneId);
            ViewerSession s = new ViewerSession(cfg, d);
            BossRush r = new BossRush(s);
            T.Eq(AutoButtonState.On, AutoButton.State(PilotMode.Auto, r), "an idle rush does not change the state");
            r.Begin(1000, true);
            T.Eq(AutoButtonState.Standby, AutoButton.State(PilotMode.Off, r), "rushing from auto battle waits to resume");
            r.Begin(1000, false);
            r.Cancel();
            T.Eq(AutoButtonState.Off, AutoButton.State(PilotMode.Off, r), "a cancelled rush is off");
            r.BeginSpot(1000, false, "보스", 10f, 10f);
            T.Eq(AutoButtonState.Off, AutoButton.State(PilotMode.Off, r), "rushing from manual play shows off");
            T.Check(!r.IsPlace, "a boss spot is a boss rush");
            r.BeginSpot(1000, false, "지점", 10f, 10f, true);
            T.Check(r.IsPlace, "a map point is a place move (not shown as a boss rush)");
            r.Begin(1000, false);
            T.Check(!r.IsPlace, "a new rush clears the place flag");
        }
    }
}
