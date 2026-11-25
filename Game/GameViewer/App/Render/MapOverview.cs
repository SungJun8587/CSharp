//***************************************************************************
// MapOverview.cs : 맵 파일을 칸당 한 픽셀로 줄인 그림(MapBaker.Overview). 미니맵과 월드맵의 지형 바탕으로 쓴다.
// 맵마다 한 번만 만들어 맵이 사라질 때까지 들고 있는다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Game.MapCore;
using GameViewer.Core.Maps;

namespace GameViewer.App.Render
{
    public static class MapOverview
    {
        private static readonly ConditionalWeakTable<MapFile, Bitmap> Cache = new ConditionalWeakTable<MapFile, Bitmap>();

        private static ImageAttributes _wrap;
        private static ImageAttributes Wrap { get { if (_wrap == null) { _wrap = new ImageAttributes(); _wrap.SetWrapMode(WrapMode.TileFlipXY); } return _wrap; } }      // 화면 호출마다 새로 만들지 않는다

        private static Bitmap For(MapFile map)
        {
            Bitmap b;
            if (Cache.TryGetValue(map, out b)) return b;
            int[] px = MapBaker.Overview(map);
            b = new Bitmap(map.Width, map.Height, PixelFormat.Format32bppPArgb);
            BitmapData bd = b.LockBits(new Rectangle(0, 0, map.Width, map.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { for (int y = 0; y < map.Height; ++y) Marshal.Copy(px, y * map.Width, IntPtr.Add(bd.Scan0, y * bd.Stride), map.Width); }
            finally { b.UnlockBits(bd); }
            Cache.Add(map, b);
            return b;
        }

        /// <summary>맵을 더 쓰지 않을 때 개요 그림을 바로 놓는다(존을 옮길 때마다 새 맵이 읽히므로, 가비지 수집을 기다리면 GDI 메모리가 쌓인다).</summary>
        public static void Release(MapFile map)
        {
            Bitmap b;
            if (map != null && Cache.TryGetValue(map, out b)) { Cache.Remove(map); b.Dispose(); }
        }

        /// <summary>화면 사각형 (x0, y0)-(x1, y1) 에 맵 전체를 그린다(월드 (0,0)-(WorldWidth, WorldHeight) 가 이 사각형에 대응한다).</summary>
        public static void Draw(IGfx g, MapFile map, float x0, float y0, float x1, float y1)
        {
            Bitmap b = For(map);
            InterpolationMode old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(b, new RectangleF(x0, y0, Math.Max(1f, x1 - x0), Math.Max(1f, y1 - y0)), new RectangleF(0, 0, b.Width, b.Height), GraphicsUnit.Pixel, Wrap);
            g.InterpolationMode = old;
        }

        /// <summary>화면에 보이는 맵 부분만 개요 그림에서 잘라 그린다(2D 화면: 월드 -> 화면은 ViewState 가 정한다). 굽지 못한 지면 청크의 바탕이나 아주 멀리 축소한 지면에 쓴다.</summary>
        public static void DrawRegion(IGfx g, MapFile map, ViewState v)
        {
            Bitmap b = For(map);
            float ts = map.TileSize;
            int tx0 = Math.Max(0, (int)Math.Floor(v.ToWorldX(0) / ts)), ty0 = Math.Max(0, (int)Math.Floor(v.ToWorldY(0) / ts));
            int tx1 = Math.Min(map.Width, (int)Math.Ceiling(v.ToWorldX(v.Width) / ts)), ty1 = Math.Min(map.Height, (int)Math.Ceiling(v.ToWorldY(v.Height) / ts));
            if (tx1 <= tx0 || ty1 <= ty0) return;
            float sx0 = v.ToScreenX(tx0 * ts), sy0 = v.ToScreenY(ty0 * ts), sx1 = v.ToScreenX(tx1 * ts), sy1 = v.ToScreenY(ty1 * ts);
            InterpolationMode old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(b, new RectangleF(sx0, sy0, Math.Max(1f, sx1 - sx0), Math.Max(1f, sy1 - sy0)), new RectangleF(tx0, ty0, tx1 - tx0, ty1 - ty0), GraphicsUnit.Pixel, Wrap);
            g.InterpolationMode = old;
        }
    }
}
