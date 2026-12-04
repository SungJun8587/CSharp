using System;
using Game.MapCore;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    // Stateless, world-anchored effects; no map or collision mutation.
    internal static class MapEnvironment
    {
        private static uint Hash(int x, int y)
        {
            unchecked { uint h = (uint)x * 374761393u + (uint)y * 668265263u; h = (h ^ (h >> 13)) * 1274126177u; return h ^ (h >> 16); }
        }
        internal static double Wind(float x, float y, long now, WeatherState weather)
        {
            double t = now * .001;
            double strength = 1 + .35 * weather.Rain + .65 * weather.Storm + .4 * weather.Dust + .25 * weather.Snow;
            return strength * (.68 * Math.Sin(t * .85 - x * .045 - y * .027)
                 + .32 * Math.Sin(t * 1.7 - x * .09 + y * .035)) - .35 * weather.Storm;
        }
        private static double Phase(double t) => t - Math.Floor(t);
        internal static void Water(IGfx g, ViewState v, MapFile map, Resources res, long now)
        {
            if (!v.Settings.DrawAir || v.Scale < 5) return;
            float s = map.TileSize;
            int x0 = Math.Max(0, (int)Math.Floor(v.ToWorldX(0) / s));
            int x1 = Math.Min(map.Width - 1, (int)Math.Floor(v.ToWorldX(v.Width) / s));
            int y0 = Math.Max(0, (int)Math.Floor(v.ToWorldY(0) / s));
            int y1 = Math.Min(map.Height - 1, (int)Math.Floor(v.ToWorldY(v.Height) / s));
            int drawn = 0;
            for (int y = y0; y <= y1 && drawn < 96; y++)
            for (int x = x0; x <= x1 && drawn < 96; x++)
            {
                uint h = Hash(x,y);
                if (h % 5 != 0) continue;
                var tile = map.FindTileDef(map.TileAt(x,y));
                if (tile == null || tile.Name != "water") continue;
                double p = Phase(now / 3200.0 + (h & 1023) / 1024.0);
                int a = 16 + 16 * (int)(3 * Math.Sin(p * Math.PI));
                float cx = v.ToScreenX((x + 0.5f) * s), cy = v.ToScreenY((y + 0.25f + 0.5f * (float)p) * s);
                float r = v.Px(s) * (0.12f + 0.22f * (float)p);
                g.DrawLine(res.Pen(a, 196, 235, 242, 1f), cx-r, cy, cx+r, cy);
                drawn++;
            }
        }
        internal static void Object(IGfx g, ViewState v, Resources res, string sprite, MapObject o, float sx, float sy, float height, long now, WeatherState weather, ref int budget)
        {
            if (v.Settings.Quality == GfxQuality.Low || v.Scale < 5 || height < 12 || budget <= 0) return;
            if (sprite == "spring_tree_01")
            {
                int count = v.Settings.Quality == GfxQuality.Medium || v.Scale < 8 ? 1 : 4;
                float wind = (float)Wind(o.X, o.Y, now, weather);
                for (int i = 0; i < count && budget > 0; i++)
                {
                    double p = Phase(now / (4800.0 + i * 310.0) + o.X * .173 + o.Y * .091 + i * .271);
                    float x = sx + height * (float)(.13 * Math.Sin(p * 8 + i * 2.1) + (.16 + .12 * wind) * p - .08);
                    float y = sy - height * (float)(.78 - .75 * p);
                    float r = Math.Clamp(height * .016f, 1.1f, 3.8f);
                    float flutter = .28f + .72f * Math.Abs((float)Math.Sin(p * 14 + i));
                    if (x < -r * 2 || x > v.Width + r * 2 || y < -r * 2 || y > v.Height + r * 2) continue;
                    int a = 32 * (int)(6 * Math.Sin(p * Math.PI));
                    if (a <= 0) continue;
                    budget--;
                    g.FillEllipse(res.Brush(a, 246, 156, 191), x-r, y-r*flutter*.5f, r*2, r*flutter);
                    if (v.Settings.Quality == GfxQuality.High && budget > 0 && r >= 2f)
                    {
                        budget--;
                        g.FillEllipse(res.Brush(a, 255, 218, 230), x-r*.65f, y-r*flutter*.42f, r*.9f, r*flutter*.48f);
                    }
                }
            }
            else if (v.Settings.DrawAir && (sprite == "campfire" || (sprite.StartsWith("bamboo", StringComparison.Ordinal) || sprite.StartsWith("spring_bamboo_", StringComparison.Ordinal))))
            {
                bool fire = sprite == "campfire";
                int count = v.Settings.Quality == GfxQuality.High && fire ? 3 : 1;
                float wind = (float)Wind(o.X, o.Y, now, weather);
                for (int i = 0; i < count && budget > 0; i++)
                {
                    double p = Phase(now / (fire ? 2100.0 : 3900.0) + o.X * .137 + o.Y * .193 + i * .37);
                    float x = sx + height * (float)(.09 * Math.Sin(p * 7 + i) + .18 * wind * p);
                    float y = sy - height * (float)(.15 + .65 * p);
                    float r = Math.Clamp(height * .012f, .8f, 2.5f);
                    if (x < -r || x > v.Width + r || y < -r || y > v.Height + r) continue;
                    int a = 16 * (int)((fire ? 11 : 5) * Math.Sin(p * Math.PI) * (1 - .55f * weather.Rain));
                    if (a <= 0) continue;
                    budget--;
                    g.FillEllipse(res.Brush(a, fire ? 255 : 219, fire ? 177 : 232, fire ? 73 : 164), x-r, y-r, r*2, r*2);
                }
            }
            else if (sprite == "spring_fountain_01" && v.Settings.DrawAir)
            {
                for (int i = 0; i < (v.Scale < 8 ? 3 : 6) && budget > 0; i++)
                {
                    budget--;
                    double p = Phase(now / 1250.0 + i / 6.0);
                    float x = sx + height * (float)(Math.Sin(i * 2.4) * .19 * p);
                    float y = sy - height * (float)(.30 + .30 * 4 * p * (1-p));
                    float r = Math.Clamp(height * .012f, 1f, 3f);
                    g.FillEllipse(res.Brush(120, 207, 241, 255), x-r, y-r, r*2, r*2);
                }
            }
        }
    }
}
