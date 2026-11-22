//***************************************************************************
// MainForm.cs : 뷰어 창. 타이머로 GameCanvas.Tick() 을 돌린다.
//***************************************************************************
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GameViewer.Core;

namespace GameViewer.App
{
    public sealed class MainForm : Form
    {
        private readonly GameCanvas _canvas;
        private readonly Timer _timer = new Timer();
        private readonly ViewerConfig _cfg;
        private readonly bool _demo;

        public MainForm(ViewerConfig cfg, StartupLoader loader, bool demo)
        {
            _cfg = cfg; _demo = demo;
            Text = BuildTitle();
            {
                // 설정한 크기가 작업 영역(작업 표시줄 제외)의 90% 를 넘으면 그 안으로 줄인다.
                Rectangle wa0 = Screen.PrimaryScreen.WorkingArea;
                ClientSize = new Size(Math.Min(cfg.WindowWidth, Math.Max(640, wa0.Width * 9 / 10)), Math.Min(cfg.WindowHeight, Math.Max(480, wa0.Height * 9 / 10)));
            }
            if (cfg.Slot == 0) StartPosition = FormStartPosition.CenterScreen;
            else
            {
                // 같은 PC 에서 여러 창을 띄웠을 때 서로 가리지 않게 슬롯 번호만큼 비껴 놓는다.
                StartPosition = FormStartPosition.Manual;
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int step = 40 * (cfg.Slot % 10);
                int x = wa.Left + Math.Max(0, (wa.Width - Width) / 2) + step;
                int y = wa.Top + Math.Max(0, (wa.Height - Height) / 2) + step;
                Location = new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - 200)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - 120)));
            }
            BackColor = Color.Black;
            MinimumSize = new Size(640, 480);

            _canvas = new GameCanvas(cfg, loader, demo);
            _canvas.Dock = DockStyle.Fill;
            Controls.Add(_canvas);

            // Windows 의 폼 타이머는 약 15.6ms 단위로만 깨어나서 Interval 16 이면 31ms(약 32fps)로 굳는다.
            // 짧게(8ms) 걸어 두고, 너무 일찍 들어온 틱은 건너뛰어 약 16ms 간격(60fps 상한)을 지킨다.
            _timer.Interval = 8;
            _paceSw.Start();
            _timer.Tick += delegate
            {
                long t = _paceSw.ElapsedMilliseconds;
                if (t - _lastTickMs < 14) return;
                _lastTickMs = t;
                _canvas.Tick(); if ((_ticks++ & 31) == 0) { Text = BuildTitle(); }
            };
            _timer.Start();
            // 폼 타이머는 그리기보다 우선순위가 낮고 15.6ms 단위로 깨어나서, 프레임 간격이 (그리기 시간 + 0~15ms)로 들쭉날쭉했다.
            // 메시지 큐가 비는 즉시 다음 틱과 그리기를 돌리는 루프를 함께 건다(타이머는 큐가 바쁠 때의 보조).
            try { timeBeginPeriod(1); } catch (Exception) { }
            Application.Idle += OnIdleLoop;
            Shown += delegate { _canvas.Focus(); };
        }

        [StructLayout(LayoutKind.Sequential)] private struct NativeMsg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }
        [DllImport("user32.dll")] private static extern bool PeekMessage(out NativeMsg msg, IntPtr hWnd, uint min, uint max, uint remove);
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

        private void OnIdleLoop(object sender, EventArgs e)
        {
            NativeMsg m;
            while (!PeekMessage(out m, IntPtr.Zero, 0, 0, 0))
            {
                long t = _paceSw.ElapsedMilliseconds;
                if (t - _lastTickMs < 14) { System.Threading.Thread.Sleep(1); continue; }
                _lastTickMs = t;
                _canvas.Tick();
                _canvas.Update();                       // 무효화된 영역을 바로(동기) 그린다
                if ((_ticks++ & 31) == 0) { Text = BuildTitle(); }
            }
        }

        private int _ticks;
        private readonly System.Diagnostics.Stopwatch _paceSw = new System.Diagnostics.Stopwatch();
        private long _lastTickMs = -100;

        private string BuildTitle()
        {
            string where = _demo ? "데모" : _cfg.Host + ":" + _cfg.Port;
            return "Game Viewer - " + where + "  존 " + _cfg.ZoneId + "  캐릭터 " + _cfg.CharId;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Application.Idle -= OnIdleLoop; _timer.Stop(); _timer.Dispose(); try { timeEndPeriod(1); } catch (Exception) { } }
            base.Dispose(disposing);
        }
    }
}
