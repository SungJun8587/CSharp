//***************************************************************************
// PandaMeshTexture.cs : 판다 텍스처(JPEG/PNG) 디코딩. GDI+(System.Drawing)를 쓰므로 순수 계산부와 분리한다(테스트 프로젝트는 이 파일을 컴파일하지 않는다).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace GameViewer.App.Forest
{
    public sealed partial class PandaMesh
    {
        static PandaMesh() { TexDecoder = Decode; }

        /// <summary>JPEG/PNG 를 RGBA 로 푼다(첫 줄이 위: glTF 의 uv 와 그대로 맞는다).</summary>
        public static TexImage Decode(byte[] bytes)
        {
            using (Bitmap bmp = new Bitmap(new MemoryStream(bytes)))
            {
                TexImage t = new TexImage(bmp.Width, bmp.Height);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte[] row = new byte[bd.Stride];
                    for (int y = 0; y < bmp.Height; ++y)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), row, 0, bd.Stride);
                        for (int x = 0; x < bmp.Width; ++x)
                        {
                            int s = x * 4, o = (y * bmp.Width + x) * 4;
                            t.Rgba[o] = row[s + 2]; t.Rgba[o + 1] = row[s + 1]; t.Rgba[o + 2] = row[s]; t.Rgba[o + 3] = 255;       // BGRA -> RGBA, 불투명
                        }
                    }
                }
                finally { bmp.UnlockBits(bd); }
                return t;
            }
        }
    }
}
