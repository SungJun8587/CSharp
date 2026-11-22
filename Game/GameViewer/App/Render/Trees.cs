//***************************************************************************
// Trees.cs : 나무. 크기/모양/명암 종류별로 한 번 그려 SpriteCache 에 두고 찍는다 (월드 바깥 숲에 수백 그루가 보여도 부담이 없다).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public sealed class TreeRenderer : IDisposable
    {
        private readonly Resources _res;
        private readonly SpriteCache _cache = new SpriteCache(600);
        private readonly SpriteCache.PaintFn _paint;
        private float _pr, _ppu; private int _pvar;
        private AssetSet _pAsset;

        public TreeRenderer(Resources res) { _res = res; _paint = PaintTree; }
        public void Dispose() { _cache.Dispose(); }

        /// <summary>
        /// 나무 한 그루. (wx,wy)는 줄기 밑동의 월드 좌표, r 은 수관 반경(unit). 이미지 나무(sprites.json 의 kind "tree" = Assets\trees, Quaternius 팩을 미리 렌더한 그림)로만 그리며,
        /// 모양(활엽수/자작/소나무/단풍)은 seed 로 고르고 반경에 비례해 키운다. 월드 바깥(dark)은 색을 어둡게 한 파생 그림을 쓴다. 그림이 없으면 아무것도 그리지 않는다.
        /// </summary>
        public void Draw(IGfx g, ViewState v, float wx, float wy, float r, uint seed, bool dark)
        {
            AssetSet a = AssetSprites.FindTree();
            if (a == null) return;
            r *= 0.86f + ((seed >> 5) & 15) / 15f * 0.34f;          // 같은 데이터 반지름이라도 보이는 크기는 조금씩 다르게
            float sx = v.ToScreenX(wx), sy = v.ToScreenY(wy);
            float pr = v.Px(r);
            if (sx < -pr * 2 || sy < -pr * 3.2f || sx > v.Width + pr * 2 || sy > v.Height + pr * 2) return;

            // 반경은 0.3 단위, 확대는 2px 단위로 묶어 비트맵 종류를 제한한다
            float rq = (float)(Math.Max(1, Math.Round(r / 0.3)) * 0.3);
            float ppu = CreatureRenderer.QuantizePpu(v.Scale);
            int variant = (int)(seed % (uint)a.Count);
            _pr = rq; _ppu = ppu; _pvar = variant; _pAsset = a;
            int w = (int)Math.Ceiling((a.Look.HalfW * 2 * rq + 0.3f * rq) * ppu), h = (int)Math.Ceiling((a.Look.H + 0.2f) * rq * ppu);
            float ax = w / 2f, ay = h - 0.1f * rq * ppu;
            long key = (3L << 40) | ((long)(rq * 10) << 24) | ((long)variant << 16) | (long)(ppu * 2);
            SpriteCache.Entry e = _cache.Get(key, w, h, ax, ay, _paint);
            if (dark) e = _cache.GetDerived(key | (3L << 44), e, 3);
            float k = (float)(v.Scale / ppu);
            DrawShadow(g, sx, sy, pr, dark);
            g.DrawImage(e.Bmp, sx - ax * k, sy - ay * k, w * k, h * k);
        }

        /// <summary>나무 밑 그림자: 바깥은 옅게, 안쪽은 진하게 두 겹으로 가장자리를 부드럽게 한다.</summary>
        private void DrawShadow(IGfx g, float sx, float sy, float pr, bool dark)
        {
            // 키가 큰 나무라 오른쪽 아래로 길게 드리운다(반경의 약 1.3배). 색과 짙기는 존 분위기를 따른다.
            ShadowStyle.Object(g, _res, sx, sy, pr, pr * 1.3f, dark ? 30f : 44f);
        }

        private void PaintTree(IGfx g)
        {
            AssetSet a = _pAsset;
            float s = a.Scale * _pr;
            g.ScaleTransform(_ppu, _ppu);
            Bitmap src = a.Frames[_pvar];
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new RectangleF(-a.Cx * s, -a.Foot * s, src.Width * s, src.Height * s), new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
        }
    }
}
