//***************************************************************************
// PowerWindow.cs : 전투력 창(유저용). 지금 전투력이 어디서 왔는지(출처별), 어떤 능력이 얼마나 기여하는지(항목별), 지금 더 강해질 수 있는 길과 그 길의 증가량을 보여 준다.
// 값은 IUiPowerSource 가 주며(서버가 알려 준 값), 창은 그리는 순간마다 읽는다. 읽기 전용이라 창이 서버에 요청하는 것은 정보 조회뿐이다.
// 관리 창의 전투력 시험(입력을 바꿔 보는 도구)과는 다른 창이다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    /// <summary>막대/범례의 한 칸: 이름, 색, 값(전투력 또는 항목 점수).</summary>
    public sealed class UiPowerPart
    {
        public string Name = "";
        public int Color;
        public double Value;
    }

    /// <summary>전투력이 오르는 길 한 줄. Sub 는 필요한 것(경험치, 조건), Ready 면 지금 할 수 있다.</summary>
    public sealed class UiPowerPath
    {
        public string Label = "", Sub = "";
        public int Delta, Color;
        public bool Ready;
    }

    public sealed class UiPowerInfo
    {
        public bool Known;                          // 서버가 정보를 알려 줬다
        public string HeroName = "", Message = "";
        public uint Level, Total;
        public readonly List<UiPowerPart> Sources = new List<UiPowerPart>();      // 출처별: 기본, 레벨, 판다, 장비, 계급, 스킬
        public readonly List<UiPowerPart> Terms = new List<UiPowerPart>();        // 항목별: 공격, 방어, 체력, MP, 회복, 스킬
        public readonly List<UiPowerPath> Paths = new List<UiPowerPath>();        // 큰 순서
    }

    public interface IUiPowerSource
    {
        UiPowerInfo Get();
    }

    /// <summary>고정된 값을 돌려주는 원본(시험/서버 연동 전 기본값).</summary>
    public sealed class FixedPowerSource : IUiPowerSource
    {
        public readonly UiPowerInfo Info;
        public FixedPowerSource(UiPowerInfo info) { Info = info; }
        public UiPowerInfo Get() { return Info; }
    }

    public sealed class PowerWindow : UiWindow
    {
        public const string WindowId = "power";

        public PowerWindow(IUiPowerSource source) : base(WindowId, "전투력", UiWindowSize.TallW, UiWindowSize.TallH)
        {
            Accent = unchecked((int)0xFFD2A24A);
            Add(new PowerView(source, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, UiWindowSize.TallW - 2 * UiWindowSize.Pad, UiWindowSize.TallH - UiWindowSize.Top - UiWindowSize.Pad)));
        }
    }

    public sealed class PowerView : UiWidget
    {
        public const int MaxShownPaths = 5;
        private const float BaseH = 436;                 // 칸이 빠듯하게 들어가는 높이. 뷰가 이보다 크면 남는 높이를 상자들에 나눠 준다
        private static readonly UiTextStyle Dim11 = new UiTextStyle(11, UiTheme.TextDim);
        private static readonly UiTextStyle Section = new UiTextStyle(12, UiTheme.Accent, UiAlign.Left, true);
        private static readonly UiTextStyle Name15 = new UiTextStyle(15, UiTheme.TextTitle, UiAlign.Left, true);
        private static readonly UiTextStyle Lv12 = new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, true);
        private static readonly UiTextStyle CpLabel = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right);
        private static readonly UiTextStyle CpValue = new UiTextStyle(26, UiTheme.Gold, UiAlign.Right, true);
        private readonly IUiPowerSource _src;

        public PowerView(IUiPowerSource source, UiRect bounds) { _src = source; Bounds = bounds; }

        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return true; }

        /// <summary>합 대비 몫을 글자로: 0 이면 "-", 1% 미만이면 "&lt;1%".</summary>
        public static string PercentText(double v, double sum)
        {
            if (v <= 0 || sum <= 0) return "-";
            double p = v * 100.0 / sum;
            return p < 1.0 ? "<1%" : Math.Round(p).ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        private static string Num(double v) { return Math.Round(v).ToString("N0", CultureInfo.InvariantCulture); }

        private static UiRect At(UiRect o, UiRect r) { return new UiRect(o.X + r.X, o.Y + r.Y, r.W, r.H); }

        private static void Box(IUiCanvas c, UiRect r)
        {
            c.Gradient(r, unchecked((int)0x70222A36), unchecked((int)0x70121820), 6);
            c.Stroke(r, unchecked((int)0x40FFFFFF), 1, 6);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiPowerInfo b = _src.Get();
            UiRect o = AbsBounds;
            if (!b.Known)
            {
                c.Text(b.Message.Length > 0 ? b.Message : "서버에서 전투력 정보를 받는 중입니다.", new UiRect(o.X, o.Y + 60, o.W, 40), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Center, false, true));
                return;
            }

            float W = o.W, extra = Math.Max(0f, o.H - BaseH), e1 = (float)Math.Floor(extra * 0.2f), pitch = extra > 0 ? 18f + (float)Math.Floor(e1 / 4f) : 18f;
            UiRect h = At(o, new UiRect(0, 0, W, 50));
            Box(c, h);
            c.Text(b.HeroName, new UiRect(h.X + 12, h.Y + 7, 150, 20), Name15);
            c.Text("Lv " + b.Level.ToString(CultureInfo.InvariantCulture), new UiRect(h.X + 12, h.Y + 28, 150, 18), Lv12);
            c.Text("전투력", new UiRect(h.X + 150, h.Y + 4, W - 162, 14), CpLabel);
            c.Text(b.Total == 0 ? "-" : b.Total.ToString("N0", CultureInfo.InvariantCulture), new UiRect(h.X + 150, h.Y + 12, W - 162, 36), CpValue);

            float sy = 56, th = 106 + e1, ty = sy + th + 6;
            DrawBreakdown(c, At(o, new UiRect(0, sy, W, th)), "출처별 전투력", b.Sources, pitch);
            DrawBreakdown(c, At(o, new UiRect(0, ty, W, th)), "항목별 기여", b.Terms, pitch);
            float py = ty + th + 6;
            DrawPaths(c, At(o, new UiRect(0, py, W, o.H - py)), b);
        }

        /// <summary>제목 + 쌓은 막대 + 범례(2열 3행: 점, 이름, 값, 몫).</summary>
        private static void DrawBreakdown(IUiCanvas c, UiRect r, string title, List<UiPowerPart> parts, float pitch)
        {
            Box(c, r);
            c.Text(title, new UiRect(r.X + 10, r.Y + 5, r.W - 20, 18), Section);
            double sum = 0;
            for (int i = 0; i < parts.Count; ++i) sum += Math.Max(0.0, parts[i].Value);

            UiRect bar = new UiRect(r.X + 10, r.Y + 26, r.W - 20, 16);
            c.Fill(bar, unchecked((int)0xB0000000), 4);
            float x = bar.X + 1, inner = bar.W - 2;
            for (int i = 0; i < parts.Count && sum > 0; ++i)
            {
                double v = Math.Max(0.0, parts[i].Value);
                if (v <= 0) continue;
                float w = Math.Max(2f, (float)(inner * v / sum));
                if (x + w > bar.X + 1 + inner) w = bar.X + 1 + inner - x;
                if (w <= 0) break;
                c.Gradient(new UiRect(x, bar.Y + 1, w, bar.H - 2), UiTheme.WithAlpha(parts[i].Color, 255), UiTheme.WithAlpha(Darker(parts[i].Color), 255), 2);
                x += w;
            }
            c.Stroke(bar, unchecked((int)0x90000000), 1.2f, 4);

            for (int i = 0; i < parts.Count && i < 6; ++i)
            {
                UiPowerPart p = parts[i];
                float colw = (r.W - 20) / 2f, cx = r.X + 10 + (i % 2) * colw, cy = r.Y + 52 + (i / 2) * pitch;
                c.Fill(new UiRect(cx, cy + 4, 8, 8), p.Value > 0 ? p.Color : unchecked((int)0xFF3A424C), 4);
                c.Text(p.Name, new UiRect(cx + 13, cy, 44, 16), Dim11);
                c.Text(p.Value > 0 ? Num(p.Value) : "-", new UiRect(cx + colw - 112, cy, 64, 16), new UiTextStyle(12, p.Value > 0 ? UiTheme.Text : UiTheme.Disabled, UiAlign.Right, true));
                c.Text(PercentText(p.Value, sum), new UiRect(cx + colw - 48, cy, 36, 16), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Right));
            }
        }

        private static int Darker(int argb)
        {
            int r = (argb >> 16) & 255, g = (argb >> 8) & 255, b = argb & 255;
            return unchecked((int)0xFF000000) | ((r * 6 / 10) << 16) | ((g * 6 / 10) << 8) | (b * 6 / 10);
        }

        private static void DrawPaths(IUiCanvas c, UiRect r, UiPowerInfo b)
        {
            Box(c, r);
            c.Text("강해지는 길", new UiRect(r.X + 10, r.Y + 5, 120, 18), Section);
            c.Text("전투력이 많이 오르는 순서", new UiRect(r.X + 120, r.Y + 6, r.W - 130, 16), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Right));
            int n = Math.Min(MaxShownPaths, b.Paths.Count);
            if (n == 0)
            {
                c.Text("지금 바로 전투력을 올릴 수 있는 길이 없습니다.", new UiRect(r.X + 10, r.Y + 50, r.W - 20, 20), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Center));
                return;
            }
            for (int i = 0; i < n; ++i)
            {
                UiPowerPath p = b.Paths[i];
                float rp = Math.Max(25f, Math.Min(34f, (r.H - 38f) / Math.Max(1, MaxShownPaths))), rh = rp - 2f;
                UiRect row = new UiRect(r.X + 10, r.Y + 28 + i * rp, r.W - 20, rh);
                c.Fill(row, i % 2 == 0 ? UiTheme.Row : UiTheme.RowAlt, 4);
                c.Fill(new UiRect(row.X + 6, row.Y + (row.H - 8) / 2, 8, 8), p.Color, 4);
                c.Text(p.Label, new UiRect(row.X + 20, row.Y + (row.H - 23) / 2, row.W - 112, 13), new UiTextStyle(12, UiTheme.Text));
                if (p.Sub.Length > 0) c.Text(p.Sub, new UiRect(row.X + 20, row.Y + (row.H - 23) / 2 + 12, row.W - 112, 11), new UiTextStyle(10, p.Ready ? UiTheme.Good : UiTheme.TextDim));
                c.Text(PetView2.DeltaText(p.Delta), new UiRect(row.Right - 86, row.Y, 80, row.H), new UiTextStyle(13, p.Delta > 0 ? UiTheme.Good : p.Delta < 0 ? UiTheme.Bad : UiTheme.TextDim, UiAlign.Right, true));
            }
        }
    }
}
