//***************************************************************************
// SceneRenderer.cs : 한 프레임 전체(바닥 -> 월드 -> HUD)를 Graphics 에 그리는 진입점.
// WinForms 캔버스와 PNG 스냅샷 도구가 같은 코드를 쓴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using GameViewer.Core;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public sealed class SceneRenderer : IDisposable
    {
        public readonly Resources Res = new Resources();
        private readonly GroundRenderer _ground = new GroundRenderer();
        private readonly ZoneGroundTex _groundTex = new ZoneGroundTex();
        /// <summary>3D 일 때 지면 질감(GL 이 입힌다). 2D 일 때는 쓰지 않는다.</summary>
        public ZoneGroundTex GroundTex { get { return _groundTex; } }
        /// <summary>마지막 프레임의 바닥 바깥색(3D 에서 GL 이 지면 밖에 칠하는 색).</summary>
        public Color LastClear;
        private readonly Atmosphere _air;
        private readonly WeatherLayer _weather;
        private readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
        /// <summary>구간별 누적 시간(ms): 바닥, 월드 밖 나무, 월드, 대기, 날씨+광원, 비네트, 긴장 연출, HUD. 성능 확인용.</summary>
        public readonly double[] PartMs = new double[8];
        public static readonly string[] PartNames = { "ground", "trees", "scene", "air", "weather+lights", "vignette", "tension", "hud" };
        public double[] SceneSubMs { get { return _world.SubMs; } }
        public double[] EffectKindMs { get { return _world.EffectKindMs; } }
        public void ResetPerf() { System.Array.Clear(PartMs, 0, PartMs.Length); System.Array.Clear(_world.SubMs, 0, _world.SubMs.Length); }
        public string PerfSummary(int frames)
        {
            return $"Ground {PartMs[0]/frames:0.0} · World {PartMs[2]/frames:0.0} · Weather {PartMs[4]/frames:0.0} · HUD {PartMs[7]/frames:0.0} ms | Atlas {(_mapScene?.AtlasPixelBytes ?? 0)/1048576.0:0.0} MiB · Sprites {(_mapScene?.CachedSpritePixelBytes ?? 0)/1048576.0:0.0} MiB ({_mapScene?.CachedSpriteCount ?? 0})";
        }
        public int GroundRebuilds { get { return _ground.Rebuilds; } }
        private void Lap(int i) { PartMs[i] += _sw.Elapsed.TotalMilliseconds; _sw.Restart(); }
        private readonly WorldRenderer _world;
        private MapScene _mapScene;                 // 이 존의 맵 파일 장면(없으면 null: 기존 절차적 지형)
        private Game.MapCore.MapFile _mapOf;        // _mapScene 을 만든 맵(데이터가 바뀌면 다시 만든다)
        private bool _mapFirstFrame;
        public bool MapActive { get { return _mapScene != null; } }
        private readonly HudRenderer _hud;
        private readonly TensionHud _tension;
        private readonly RushHud _rush;
        private readonly NpcGuideHud _npcGuide;

        public SceneRenderer()
        {
            _world = new WorldRenderer(Res);
            _air = new Atmosphere(Res);
            _weather = new WeatherLayer(Res);
            _hud = new HudRenderer(Res);
            _tension = new TensionHud(Res);
            _rush = new RushHud(Res);
            _npcGuide = new NpcGuideHud(Res);
        }

        /// <summary>존 데이터에 맵 파일이 있으면 그 장면을 만들고, 없거나 데이터가 바뀌면 치운다.</summary>
        private void UpdateMapScene(ViewerSession s, long now)
        {
            Game.MapCore.MapFile m = s.Data != null ? s.Data.Map : null;
            if (ReferenceEquals(m, _mapOf)) return;
            if (_mapScene != null) { _mapScene.Dispose(); _mapScene = null; }
            if (_mapOf != null) MapOverview.Release(_mapOf);
            _mapOf = m;
            if (m != null)
            {
                _mapScene = new MapScene(m, s.Data.MapDir, Res); _mapFirstFrame = true;
                if (_mapScene.AtlasProblem != null) s.World.AddLog(now, 1, "맵 그림 미사용(색 칸/사각형으로 그림): " + _mapScene.AtlasProblem);
            }
            _world.Map = _mapScene;
        }

        /// <summary>월드 없이 접속 진행 안내만 그린다(계정 로그인 화면 뒤).</summary>
        public void DrawConnectionOverlay(IGfx g, ViewerSession s, ViewState v, long now) { _hud.DrawConnectionOverlay(g, s, v, now); }

        public void Draw(IGfx g, ViewerSession s, AutoPilot pilot, ViewState v, long now)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            UpdateMapScene(s, now);
            v.SyncCamera();
            bool d3 = v.Is3D && _mapScene == null;          // 맵 파일 존은 2D 로 그린다
            ZoneTheme.Current = ZoneTheme.For(s.ZoneId); ZoneTheme.CurrentZoneId = ZoneTheme.TerrainId(s.ZoneId); ZoneGates.Current = s.Data.Gates;
            LastClear = ClearColor(ZoneTheme.Current);
            g.Clear(d3 ? Color.Transparent : LastClear);          // 3D: 지면은 GL 이 그리고 이 프레임은 그 위에 얹는 투명 겹침 층
            float shx, shy; s.World.ShakeOffset(now, out shx, out shy);
            float shk = v.Settings.ShakeScale;
            float landA, flashA; int flashR, flashG, flashB; BossStage(s, now, out landA, out flashA, out flashR, out flashG, out flashB);
            if (landA > 0f) { shx += (float)Math.Sin(now * 0.11) * landA; shy += (float)Math.Cos(now * 0.17) * landA * 0.7f; }
            g.TranslateTransform(Math.Max(-12f, Math.Min(12f, shx * shk)), Math.Max(-12f, Math.Min(12f, shy * shk)));
            Res.TextFrame();
            _sw.Restart();
            WeatherState frameWeather = v.Settings.WeatherOn ? WeatherRules.At(ZoneTheme.Current, s.ZoneId, now) : default;
            ShadowStyle.Light = v.Settings.WeatherOn ? LightRules.Shadow(frameWeather) : LightRules.Day;
            ShadowStyle.Dark = v.Settings.WeatherOn ? WeatherRules.LightNeed(ZoneTheme.Current, frameWeather) : 0f;
            if (_mapScene != null) { _mapScene.DrawGround(g, v, _mapFirstFrame); _mapScene.DrawEnvironmentGround(g, v, now, frameWeather); _mapFirstFrame = false; Lap(0); Lap(1); }
            else
            {
                if (d3) _groundTex.Update(_ground, v, s.Data.WorldMinX, s.Data.WorldMinY, s.Data.WorldMaxX, s.Data.WorldMaxY);
                else _ground.Draw(g, v, s.Data.WorldMinX, s.Data.WorldMinY, s.Data.WorldMaxX, s.Data.WorldMaxY);
                Lap(0);
                _ground.DrawBorderTrees(g, v, _world.Props, _world.Biome, s.Data.WorldMinX, s.Data.WorldMinY, s.Data.WorldMaxX, s.Data.WorldMaxY); Lap(1);
            }
            _world.DrawScene(g, s, v, now); Lap(2);
            v.MapPerfActive = _mapScene != null;
            v.MapCandidateCount = _mapScene?.LastCandidateCount ?? 0;
            v.MapVisibleCount = _mapScene?.LastVisibleCount ?? 0;
            v.MapCollectMs = _mapScene?.LastCollectMs ?? 0;
            g.ResetTransform();
            if (v.Settings.DrawAir) _air.Draw(g, v, now);
            Lap(3);
            if (v.Settings.WeatherOn) { _weather.Draw(g, v, now, ZoneTheme.Current, s.ZoneId, v.Settings.ShowScreenFx); v.WeatherLabel = WeatherRules.Label(_weather.Last); _world.DrawLights(g, s, v, now, WeatherRules.LightNeed(ZoneTheme.Current, _weather.Last)); }
            else v.WeatherLabel = null;
            Lap(4);
            if (v.Settings.DrawVignette) DrawVignette(g, v);
            Lap(5);
            _tension.Draw(g, s, v, now);
            _rush.Draw(g, s, v, now);
            _npcGuide.Draw(g, s, v, now);
            if (flashA > 0.01f && v.Settings.ShowScreenFx)
                using (SolidBrush fb = new SolidBrush(Color.FromArgb((int)(120 * flashA), flashR, flashG, flashB))) g.FillRectangle(fb, 0, 0, v.Width, v.Height);
            Lap(6);
            _hud.Draw(g, s, pilot, v, now); Lap(7);
        }

        /// <summary>보스 등장 착지(화면 흔들림 + 번쩍임)와 페이즈 변신(번쩍임)의 합. 보스는 보통 한 마리라 전체를 훑어도 싸다.</summary>
        private static void BossStage(ViewerSession s, long now, out float land, out float flash, out int r, out int gg, out int b)
        {
            land = 0f; flash = 0f; r = 255; gg = 240; b = 220;
            foreach (System.Collections.Generic.KeyValuePair<ulong, GameViewer.Core.World.Entity> kv in s.World.Entities)
            {
                GameViewer.Core.World.Entity e = kv.Value;
                if (!e.IsBoss || e.Dead) continue;
                float l = BossFx.LandShake(now, e.AppearMs);
                float f = Math.Max(BossFx.ScreenFlash(now, e.AppearMs, BossFx.LandMs), BossFx.ScreenFlash(now, e.PhaseChangedMs, 0));
                if (l > land) land = l;
                if (f > flash)
                {
                    flash = f;
                    int tr, tg, tb; BossFx.Theme(e.TemplateId, out tr, out tg, out tb);
                    r = (255 + tr) / 2; gg = (255 + tg) / 2; b = (255 + tb) / 2;
                }
            }
        }

        private static Color ClearColor(MapKind k)
        {
            switch (k)
            {
                case MapKind.Desert: return Color.FromArgb(104, 70, 46);
                case MapKind.Snow: return Color.FromArgb(78, 96, 126);
                case MapKind.Volcano: return Color.FromArgb(52, 22, 20);
                case MapKind.Swamp: return Color.FromArgb(16, 26, 20);
                case MapKind.Ruins: return Color.FromArgb(40, 38, 42);
                case MapKind.Coast: return Color.FromArgb(40, 148, 182);
                case MapKind.Crystal: return Color.FromArgb(6, 5, 14);
                case MapKind.Sky: return Color.FromArgb(236, 240, 252);
                case MapKind.Dark: return Color.FromArgb(8, 5, 14);
                default: return Color.FromArgb(18, 40, 24);
            }
        }

        private static Color VignetteColor(MapKind k)
        {
            switch (k)
            {
                case MapKind.Desert: return Color.FromArgb(110, 64, 30, 8);
                case MapKind.Snow: return Color.FromArgb(104, 24, 44, 92);
                case MapKind.Volcano: return Color.FromArgb(150, 28, 4, 2);
                case MapKind.Swamp: return Color.FromArgb(140, 4, 14, 10);
                case MapKind.Ruins: return Color.FromArgb(110, 16, 14, 18);
                case MapKind.Coast: return Color.FromArgb(70, 20, 80, 110);
                case MapKind.Crystal: return Color.FromArgb(190, 4, 2, 16);
                case MapKind.Sky: return Color.FromArgb(70, 150, 170, 230);
                case MapKind.Dark: return Color.FromArgb(180, 10, 2, 24);
                default: return Color.FromArgb(120, 4, 14, 8);
            }
        }

        /// <summary>화면 가장자리를 살짝 어둡게 해 시선을 가운데로 모은다. 가장자리 네 줄에 그라데이션만 깔아 비용이 작다.</summary>
        private void DrawVignette(IGfx g, ViewState v)
        {
            int e = Math.Max(60, Math.Min(v.Width, v.Height) / 5);
            Color dark = VignetteColor(ZoneTheme.Current), clear = Color.FromArgb(0, dark.R, dark.G, dark.B);
            using (LinearGradientBrush t = GfxBrush.Linear(new Rectangle(0, 0, v.Width, e + 1), dark, clear, LinearGradientMode.Vertical))
                g.FillRectangle(t, 0, 0, v.Width, e);
            using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, v.Height - e - 1, v.Width, e + 1), clear, dark, LinearGradientMode.Vertical))
                g.FillRectangle(b, 0, v.Height - e, v.Width, e);
            using (LinearGradientBrush l = GfxBrush.Linear(new Rectangle(0, 0, e + 1, v.Height), dark, clear, LinearGradientMode.Horizontal))
                g.FillRectangle(l, 0, 0, e, v.Height);
            using (LinearGradientBrush r = GfxBrush.Linear(new Rectangle(v.Width - e - 1, 0, e + 1, v.Height), clear, dark, LinearGradientMode.Horizontal))
                g.FillRectangle(r, v.Width - e, 0, e, v.Height);
        }

        public void Dispose() { if (_mapScene != null) _mapScene.Dispose(); if (_mapOf != null) MapOverview.Release(_mapOf); _world.Dispose(); _ground.Dispose(); _groundTex.Dispose(); _air.Dispose(); Res.Dispose(); }
    }
}
