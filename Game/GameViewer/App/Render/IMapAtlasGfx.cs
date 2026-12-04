using System.Drawing;
using System.Drawing.Imaging;

namespace GameViewer.App.Render
{
    // Optional capability. False means nothing was drawn; caller uses the legacy path.
    public interface IMapAtlasGfx
    {
        bool TryDrawAtlas(Bitmap atlas, Rectangle source, PointF[] corners, bool flip, ImageAttributes attributes);
    }
}
