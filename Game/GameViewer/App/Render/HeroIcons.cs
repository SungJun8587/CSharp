//***************************************************************************
// HeroIcons.cs : 영웅 2D 초상 아이콘(Assets/heroicons/hero_<영웅 번호>.png, 128px, 투명 배경). 경험치바 왼쪽 원판이 쓴다.
// 파일이 있으면 그것을 읽는다(손으로 그린 그림으로 바꿔도 된다). 없으면 월드가 쓰는 3D 모델을 정면(화면 쪽)을 보게 한 채 한 번 그려 머리와 어깨를 잘라 PNG 로 저장해 두고 그 뒤로는 파일을 쓴다.
// 저장 위치는 실행 폴더의 Assets/heroicons 이므로, 프로젝트에 남기려면 GameViewer/Assets/heroicons 로 옮긴다. 3D 를 아직 못 그리는 동안은 null(손으로 그린 상반신으로 대신한다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using GameViewer.App.Forest;
using GameViewer.Core.Model3D;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public static class HeroIcons
    {
        public const int Size = 128;
        private static readonly Dictionary<uint, Bitmap> Cache = new Dictionary<uint, Bitmap>();
        private static readonly Dictionary<uint, Entity> Dummies = new Dictionary<uint, Entity>();

        public static string Folder { get { return Path.Combine(PetIcons.Dir, "heroicons"); } }

        public static Bitmap Get(uint tpl, long now)
        {
            Bitmap b;
            if (Cache.TryGetValue(tpl, out b)) return b;
            string path = Path.Combine(Folder, "hero_" + tpl + ".png");
            try { if (File.Exists(path)) { b = GfxImages.LoadCopy(path); if (b != null) { Cache[tpl] = b; return b; } } } catch (Exception) { }
            b = Render(tpl, now);
            if (b == null) return null;                          // 모델을 아직 읽는 중: 다음 번에 다시 시도한다
            Cache[tpl] = b;
            try { Directory.CreateDirectory(Folder); b.Save(path, System.Drawing.Imaging.ImageFormat.Png); } catch (Exception) { }
            return b;
        }

        private static Bitmap Render(uint tpl, long now)
        {
            ModelSpec spec = MonsterModels.Get(false, tpl);
            if (spec == null) return null;
            Entity e;
            if (!Dummies.TryGetValue(tpl, out e))
            {
                e = new Entity { Id = ulong.MaxValue - tpl, Type = (byte)EntityType.Player, TemplateId = tpl, FaceX = 0f, FaceY = 1f };        // 화면 아래(카메라 쪽)를 본다
                Dummies[tpl] = e;
            }
            float hh = CreatureRenderer.LookOf(false, tpl).H;
            double ppu = 320.0 / MonsterCamera.CellWorld(hh);
            Bitmap src = MonsterGl.Frame(e, spec, hh, ppu, now, false);
            if (src == null) return null;
            float ppw = src.Width / MonsterCamera.CellWorld(hh);
            float footY = src.Height * MonsterCamera.FootRowFrac, top = footY - hh * ppw, side = hh * ppw * 0.46f;
            RectangleF area = new RectangleF(src.Width / 2f - side / 2f, top - side * 0.06f, side, side);
            Bitmap icon = new Bitmap(Size, Size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(icon))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new RectangleF(0, 0, Size, Size), area, GraphicsUnit.Pixel);
            }
            return icon;
        }
    }
}
