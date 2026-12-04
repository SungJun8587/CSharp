using System;

namespace GameViewer.App.Render
{
    // PC-only sizing policy. Artwork coordinates and hit tests remain shared in HudFrame.
    internal static class PcHudLayout
    {
        internal static float BottomScale(float width, float height, float artWidth, float artHeight, float max)
        {
            // Reserve the existing 400 px for side HUD at normal desktop widths.
            float available = Math.Max(1f, width - Math.Min(400f, width * 0.35f));
            return Math.Max(1f / artHeight, Math.Min(max, Math.Min(available / artWidth, height * 0.20f / artHeight)));
        }

        internal static float TopScale(float available, float height, float artWidth, float artHeight, float max)
        {
            return Math.Max(1f / artHeight, Math.Min(max, Math.Min(available / artWidth, height * 0.16f / artHeight)));
        }
    }
}
