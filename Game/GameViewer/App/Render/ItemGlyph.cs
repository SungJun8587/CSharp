//***************************************************************************
// ItemGlyph.cs : 아이템 종류별 작은 그림(그림 파일이 있으면 그 그림, 없으면 물약 병 / 귀환 주문서 / 장비 / 등급 색 보석을 코드로 그린다).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class ItemGlyph
    {
        /// <summary>아이템 종류별 그림(물약 병/주문서/장비/보석). (cx, cy)가 그림의 가운데, r 은 기준 크기. 바닥 아이템, 줍기 연출, 획득 알림이 같이 쓴다.</summary>
        public static void Draw(IGfx g, Resources _res, uint id, GameViewer.Core.Ui.ItemInfo info, int grade, float cx, float cy, float r)
        {
            Bitmap art = ItemIcons.Get(id);          // 그림 파일이 있는 아이템(물약/캡슐/강화 재료)은 가방 칸과 같은 그림으로 그린다
            if (art != null)
            {
                float side = r * 2.3f;
                var old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(art, cx - side / 2f, cy - side / 2f, side, side);
                g.InterpolationMode = old;
                return;
            }
            if (BambooArt.Is(id)) { BambooArt.Draw(g, _res, id, cx, cy, r * 1.05f, Environment.TickCount); return; }
            if (ExpPotionArt.Is(id)) { ExpPotionArt.Draw(g, _res, id, cx, cy, r * 1.0f, Environment.TickCount); return; }      // 영웅/판다 경험치 물약
            if (id == 1001 || id == 1002 || id == 1003 || id == 1005)
            {
                bool hp = id == 1001 || id == 1003, grand = id == 1003 || id == 1005;
                Color liquid = hp ? Color.FromArgb(232, 70, 80) : Color.FromArgb(86, 132, 244);
                BarArt.Bottle(g, _res, cx - r * 0.72f, cy - r * 1.0f, r * 1.44f, r * 1.8f, liquid, grand, hp);
                return;
            }
            if (CapsuleArt.Is(id)) { CapsuleArt.Draw(g, _res, cx, cy, r * 1.0f, Environment.TickCount); return; }      // 순간이동 캡슐
            if (id == 1004) { ItemArt.Scroll(g, _res, cx, cy, r * 1.0f, Environment.TickCount); return; }      // 귀환 주문서
            Color gcol = Color.FromArgb(255, (global::Core.Ui.UiTheme.Grade(grade) >> 16) & 255, (global::Core.Ui.UiTheme.Grade(grade) >> 8) & 255, global::Core.Ui.UiTheme.Grade(grade) & 255);
            if (info != null && info.Kind == GameViewer.Core.Ui.ItemKind.Equip) { ItemArt.Sword(g, _res, cx, cy, r * 1.0f, Environment.TickCount); return; }      // 장비: 검
            // 그 밖: 등급 색 보석(윗면/좌/우 면으로 나눈 다이아몬드)
            PointF top = new PointF(cx, cy - r * 0.95f), rt = new PointF(cx + r * 0.8f, cy - r * 0.25f), bt = new PointF(cx, cy + r * 0.95f), lf = new PointF(cx - r * 0.8f, cy - r * 0.25f);
            g.FillPolygon(_res.Brush(Col.Dark(gcol, 0.25f)), new PointF[] { top, rt, bt, lf });
            g.FillPolygon(_res.Brush(Col.Light(gcol, 0.45f)), new PointF[] { top, rt, new PointF(cx, cy - r * 0.1f), lf });
            g.FillPolygon(_res.Brush(gcol), new PointF[] { lf, new PointF(cx, cy - r * 0.1f), bt });
            g.DrawLine(_res.Pen(120, 255, 255, 255, 1f), lf.X, lf.Y, rt.X, rt.Y);
            g.DrawPolygon(_res.Pen(240, 16, 18, 30, 1.4f), new PointF[] { top, rt, bt, lf });
            g.FillEllipse(_res.Brush(150, 255, 255, 255), cx - r * 0.35f, cy - r * 0.7f, r * 0.3f, r * 0.2f);
        }
    }
}
