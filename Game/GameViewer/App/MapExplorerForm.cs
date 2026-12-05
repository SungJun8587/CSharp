using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Drawing.Imaging;
using Game.MapCore;
using System.Windows.Forms;
using GameViewer.App.Render;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;

namespace GameViewer.App
{
    // Independent, read-only local map preview. No ViewerSession or movement commands.
    internal sealed class MapExplorerForm : Form
    {
        private readonly string _dir;
        private readonly ComboBox _zones = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        private readonly ComboBox _places = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        private readonly Label _status = new Label { Dock = DockStyle.Bottom, Height = 25 };
        private readonly Preview _preview = new Preview { Dock = DockStyle.Fill };
        private sealed class Place
        {
            public string Name; public float X, Y;
            public override string ToString() => $"{Name} ({X:0}, {Y:0})";
        }
        public MapExplorerForm(string dir, uint initialZone)
        {
            _dir = dir; Text = "맵 탐색기 — 로컬 미리보기"; Width = 1250; Height = 850;
            MinimumSize = new Size(760, 480); KeyPreview = true; StartPosition = FormStartPosition.CenterParent;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 76, WrapContents = true, AutoScroll = true };
            Controls.Add(_preview); Controls.Add(_status); Controls.Add(bar);
            bar.Controls.Add(_zones); bar.Controls.Add(_places);
            AddButton(bar, "전체 보기", () => _preview.Fit());
            AddButton(bar, "−", () => _preview.Zoom(0.8, _preview.Width/2, _preview.Height/2));
            AddButton(bar, "+", () => _preview.Zoom(1.25, _preview.Width/2, _preview.Height/2));
            AddButton(bar, "닫기", Close);
            AddButton(bar, "좌표 이동", GoTo);
            AddButton(bar, "PNG 저장", SaveMap);
            AddLayer(bar, "지형", true, b => _preview.Ground=b);
            AddLayer(bar, "환경", true, b => _preview.Objects=b);
            AddLayer(bar, "NPC", true, b => _preview.Npcs=b);
            AddLayer(bar, "보스", true, b => _preview.Bosses=b);
            AddLayer(bar, "지역", true, b => _preview.Regions=b);
            AddLayer(bar, "충돌", false, b => _preview.Collisions=b);
            AddLayer(bar, "격자", false, b => _preview.Grid=b);
            _preview.Status = s => _status.Text = s;
            _zones.SelectedIndexChanged += (s,e) => LoadZone();
            _places.SelectedIndexChanged += (s,e) => { if (_places.SelectedItem is Place p) _preview.Jump(p.X,p.Y); };
            string maps = Path.Combine(dir,"Maps");
            var ids = new List<uint>();
            if (Directory.Exists(maps)) foreach (string path in Directory.GetFiles(maps,"zone*.map.json"))
            {
                string n = Path.GetFileName(path);
                if (n.Length > 13 && uint.TryParse(n.Substring(4,n.Length-13),out uint id)) ids.Add(id);
            }
            ids.Sort(); foreach (uint id in ids) _zones.Items.Add(id);
            if (_zones.Items.Count > 0) _zones.SelectedIndex = ids.Contains(initialZone) ? ids.IndexOf(initialZone) : 0;
            else _status.Text = "로컬 맵 파일이 없습니다: " + maps;
            Shown += (s,e) => { _preview.Fit(); _preview.Focus(); };
        }
        private static void AddButton(FlowLayoutPanel bar,string text,Action action)
        {
            var b = new Button { Text = text, AutoSize = true }; b.Click += (s,e) => action(); bar.Controls.Add(b);
        }
        private void AddLayer(FlowLayoutPanel bar,string name,bool initial,Action<bool> set)
        {
            var c=new CheckBox { Text=name, Checked=initial, AutoSize=true };
            c.CheckedChanged+=(a,b)=> { set(c.Checked); _preview.Invalidate(); }; bar.Controls.Add(c);
        }
        private void GoTo()
        {
            using var f=new Form { Text="월드 좌표", Width=300, Height=160, StartPosition=FormStartPosition.CenterParent };
            var x=new NumericUpDown { DecimalPlaces=2, Maximum=1000000, Width=100 };
            var y=new NumericUpDown { DecimalPlaces=2, Maximum=1000000, Width=100 };
            var panel=new FlowLayoutPanel { Dock=DockStyle.Fill }; f.Controls.Add(panel);
            panel.Controls.Add(new Label { Text="X", AutoSize=true }); panel.Controls.Add(x);
            panel.Controls.Add(new Label { Text="Y", AutoSize=true }); panel.Controls.Add(y);
            var ok=new Button { Text="이동", DialogResult=DialogResult.OK }; panel.Controls.Add(ok); f.AcceptButton=ok;
            if(f.ShowDialog(this)==DialogResult.OK) _preview.Jump((float)x.Value,(float)y.Value);
        }
        private void SaveMap()
        {
            using var f=new Form { Text="PNG 해상도", Width=300, Height=150, StartPosition=FormStartPosition.CenterParent };
            var sizes=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Width=120 }; sizes.Items.AddRange(new object[]{1024,2048,4096,8192}); sizes.SelectedIndex=2;
            var panel=new FlowLayoutPanel { Dock=DockStyle.Fill }; f.Controls.Add(panel); panel.Controls.Add(sizes);
            var ok=new Button { Text="저장", DialogResult=DialogResult.OK }; panel.Controls.Add(ok); f.AcceptButton=ok;
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            using var dialog=new SaveFileDialog { Filter="PNG 이미지|*.png", FileName="map.png" };
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try { UseWaitCursor=true; _preview.Export(dialog.FileName,(int)sizes.SelectedItem); }
            catch(Exception ex) { MessageBox.Show(this,ex.Message,"PNG 저장 실패"); }
            finally { UseWaitCursor=false; }
        }
        private void LoadZone()
        {
            if (!(_zones.SelectedItem is uint id)) return;
            try
            {
                var data = GameData.Load(_dir,id);
                if (data.Map == null) throw new InvalidOperationException("맵을 읽지 못했습니다: " + string.Join("; ",data.Warnings));
                _preview.SetData(data);
                _places.Items.Clear();
                foreach (var npc in data.Npcs) _places.Items.Add(new Place { Name = npc.Name, X = npc.X, Y = npc.Y });
                foreach (var sp in data.Spawns) if (data.Bosses.ContainsKey(sp.MonsterId))
                    _places.Items.Add(new Place { Name = "보스: " + data.MonsterName(sp.MonsterId), X = sp.X, Y = sp.Y });
                foreach (var region in data.Map.Regions) _places.Items.Add(new Place { Name=region.Name, X=region.X,Y=region.Y });
                bool bamboo = false;
                foreach (var o in data.Map.Objects)
                {
                    if (!data.Map.Templates.TryGetValue(o.Template,out var t)) continue;
                    string name = (t.Sprite ?? "") + " " + o.Template;
                    if (name.IndexOf("waterfall",StringComparison.OrdinalIgnoreCase)>=0)
                        _places.Items.Add(new Place { Name="폭포", X=o.X,Y=o.Y });
                    if (!bamboo && name.IndexOf("bamboo",StringComparison.OrdinalIgnoreCase)>=0)
                    { _places.Items.Add(new Place { Name="대나무 위치",X=o.X,Y=o.Y }); bamboo=true; }
                }
                _preview.Focus();
            }
            catch(Exception ex) { _preview.Clear(); _places.Items.Clear(); _status.Text = ex.Message; }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape || keyData == Keys.F8) { Close(); return true; }
            if (keyData == Keys.Home) { _preview.Fit(); return true; }
            if (_zones.Focused || _places.Focused) return base.ProcessCmdKey(ref msg,keyData);
            float step = (keyData & Keys.Shift) != 0 ? 180 : 55;
            switch(keyData & Keys.KeyCode)
            {
                case Keys.W: case Keys.Up: _preview.Pan(0,-step); return true;
                case Keys.S: case Keys.Down: _preview.Pan(0,step); return true;
                case Keys.A: case Keys.Left: _preview.Pan(-step,0); return true;
                case Keys.D: case Keys.Right: _preview.Pan(step,0); return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        private sealed class Preview : Control
        {
            private readonly Resources _res = new Resources();
            private readonly ViewState _v = new ViewState();
            private readonly List<int> _visible = new List<int>();
            private readonly Timer _timer = new Timer { Interval = 100 };
            public bool Ground=true, Objects=true, Npcs=true, Bosses=true, Regions=true, Collisions, Grid;
            private List<BlockOut> _blocks=new List<BlockOut>();
            private Point _down; private bool _moved;
            private GameData _data; private MapScene _scene; private Point _last; private bool _drag;
            public Action<string> Status;
            public Preview() { DoubleBuffered=true; ResizeRedraw=true; TabStop=true; _timer.Tick += (s,e)=> { if (_scene != null && _v.Scale >= 2) Invalidate(); }; _timer.Start(); }
            public void Clear() { if (_scene != null) { _scene.Dispose(); MapOverview.Release(_data.Map); } _scene=null; _data=null; _blocks.Clear(); Invalidate(); }
            public void SetData(GameData data) { Clear(); _scene=new MapScene(data.Map,data.MapDir,_res); _data=data; _blocks=BlockExport.BuildBlocks(data.Map); Fit(); }
            private double MinScale => _data == null ? 0.1 : Math.Max(0.01,Math.Min(Math.Max(1,Width-24)/ (double)_data.Map.WorldWidth,Math.Max(1,Height-24)/(double)_data.Map.WorldHeight));
            public void Fit() { if (_data==null) return; _v.Scale=MinScale; _v.CamX=_data.Map.WorldWidth/2f; _v.CamY=_data.Map.WorldHeight/2f; RefreshView(); }
            public void Jump(float x,float y) { if (_data==null) return; _v.Scale=Math.Max(MinScale,12); _v.CamX=x; _v.CamY=y; RefreshView(); }
            public void Pan(float dx,float dy) { if (_data==null) return; _v.CamX+=(float)(dx/_v.Scale); _v.CamY+=(float)(dy/_v.Scale); RefreshView(); }
            public void Zoom(double factor,int x,int y) { if (_data==null) return; _v.Width=Width; _v.Height=Height; float wx=_v.ToWorldX(x),wy=_v.ToWorldY(y); _v.Scale=Math.Clamp(_v.Scale*factor,MinScale,Math.Max(40,MinScale)); _v.CamX+=wx-_v.ToWorldX(x); _v.CamY+=wy-_v.ToWorldY(y); RefreshView(); }
            private void RefreshView() { _v.CamX=Math.Clamp(_v.CamX,0,_data.Map.WorldWidth); _v.CamY=Math.Clamp(_v.CamY,0,_data.Map.WorldHeight); Status?.Invoke($"Zone {_data.Map.ZoneId} | 카메라 ({_v.CamX:0.0}, {_v.CamY:0.0}) | {_v.Scale:0.00} px/unit | 드래그 / 휠 / WASD / Home / F8"); Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { Focus(); if(e.Button==MouseButtons.Left || e.Button==MouseButtons.Right) { _drag=true; _down=_last=e.Location; _moved=false; Capture=true; } }
            protected override void OnMouseMove(MouseEventArgs e) { if(_drag) { if(Math.Abs(e.X-_down.X)+Math.Abs(e.Y-_down.Y)>4) _moved=true; if(!_moved)return; Pan(_last.X-e.X,_last.Y-e.Y); _last=e.Location; } }
            protected override void OnMouseUp(MouseEventArgs e) { if(_drag && !_moved && e.Button==MouseButtons.Left) Inspect(e.X,e.Y); _drag=false; Capture=false; }
            protected override void OnMouseCaptureChanged(EventArgs e) { if(!Capture) _drag=false; base.OnMouseCaptureChanged(e); }
            protected override void OnMouseWheel(MouseEventArgs e) { Zoom(Math.Pow(1.2,e.Delta/120.0),e.X,e.Y); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Render(e.Graphics,Width,Height,false);
            }
            private void Render(Graphics graphics,int width,int height,bool export)
            {
                graphics.Clear(Color.FromArgb(25,33,30)); if(_scene==null) return;
                _v.Width=width; _v.Height=height; _v.Settings.Quality=GfxQuality.High;
                using var g=new GdiGfx(graphics);
                graphics.InterpolationMode=InterpolationMode.HighQualityBilinear;
                long now=Environment.TickCount64;
                if(Ground && (_v.Scale<2 || export)) MapOverview.DrawRegion(g,_data.Map,_v); else if(Ground) _scene.DrawGround(g,_v,false);
                _visible.Clear(); _v.VisibleWorld(32,out float x0,out float y0,out float x1,out float y1);
                _scene.CollectVisible(x0,y0,x1,y1,_visible);
                if(Objects && (_v.Scale>=2 || export))
                {
                    if(Ground && !export) _scene.DrawEnvironmentGround(g,_v,now,default);
                    _visible.Sort((a,b)=> { int c=_scene.ObjectAt(a).Y.CompareTo(_scene.ObjectAt(b).Y); return c!=0?c:a.CompareTo(b); });
                    foreach(int i in _visible) { _scene.DrawFoundationShadow(g,_v,i); _scene.DrawNaturalContact(g,_v,i); }
                    foreach(int i in _visible) _scene.DrawObject(g,_v,i,null,now);
                }
                else if(Objects) foreach(int i in _visible) { var o=_scene.ObjectAt(i); graphics.FillRectangle(Brushes.DarkOliveGreen,_v.ToScreenX(o.X),_v.ToScreenY(o.Y),2,2); }
                if(Bosses) foreach(var sp in _data.Spawns) if(_data.Bosses.ContainsKey(sp.MonsterId)) Mark(graphics,sp.X,sp.Y,_data.MonsterName(sp.MonsterId),Brushes.Gold);
                if(Npcs) foreach(var npc in _data.Npcs) Mark(graphics,npc.X,npc.Y,npc.Name,Brushes.LightSkyBlue);
                if (Regions && (_v.Scale < 2 || export)) foreach(var region in _data.Map.Regions) Mark(graphics,region.X,region.Y,region.Name,Brushes.White);
                if(Collisions) DrawBlocks(graphics);
                if(Grid) DrawGrid(graphics);
            }
            private void DrawBlocks(Graphics g)
            {
                using var brush=new SolidBrush(Color.FromArgb(90,255,40,40));
                using var pen=new Pen(Color.FromArgb(190,255,80,60));
                foreach(var b in _blocks)
                {
                    bool circle=b.Type==Collider.Circle;
                    float x=_v.ToScreenX((float)(b.X-(circle?b.R:0))), y=_v.ToScreenY((float)(b.Y-(circle?b.R:0)));
                    float w=(float)((circle?2*b.R:b.W)*_v.Scale), h=(float)((circle?2*b.R:b.H)*_v.Scale);
                    if(x+w<0||y+h<0||x>_v.Width||y>_v.Height||w<=0||h<=0)continue;
                    if(circle){g.FillEllipse(brush,x,y,w,h);g.DrawEllipse(pen,x,y,w,h);} else {g.FillRectangle(brush,x,y,w,h);g.DrawRectangle(pen,x,y,w,h);}
                }
            }
            private void DrawGrid(Graphics g)
            {
                using var pen=new Pen(Color.FromArgb(80,255,255,255));
                float step=_data.Map.TileSize; while(step*_v.Scale<20)step*=2;
                for(float x=0;x<=_data.Map.WorldWidth;x+=step){float sx=_v.ToScreenX(x);if(sx>=0&&sx<=_v.Width)g.DrawLine(pen,sx,0,sx,_v.Height);}
                for(float y=0;y<=_data.Map.WorldHeight;y+=step){float sy=_v.ToScreenY(y);if(sy>=0&&sy<=_v.Height)g.DrawLine(pen,0,sy,_v.Width,sy);}
            }
            private void Inspect(int sx,int sy)
            {
                if(_data==null)return;
                float x=_v.ToWorldX(sx),y=_v.ToWorldY(sy); MapObject hit=null;
                if(Objects) foreach(var o in _data.Map.Objects)
                    if(ColliderMath.Bounds(_data.Map,o,out float x0,out float y0,out float x1,out float y1)&&x>=x0&&x<=x1&&y>=y0&&y<=y1&&(hit==null||o.Y>=hit.Y))hit=o;
                if(hit!=null && _data.Map.Templates.TryGetValue(hit.Template,out var t))
                    Status?.Invoke($"{hit.Template} | ({hit.X:0.00}, {hit.Y:0.00}) | 크기 {t.Width*hit.Scale:0.00} × {t.Height*hit.Scale:0.00} | 충돌 {t.Colliders.Count}");
                else Status?.Invoke($"월드 좌표 ({x:0.00}, {y:0.00})");
            }
            public void Export(string path,int size)
            {
                if(_data==null)throw new InvalidOperationException("맵이 없습니다.");
                double scale=_v.Scale; float cx=_v.CamX,cy=_v.CamY; int oldW=_v.Width,oldH=_v.Height;
                try
                {
                    double fit=size/Math.Max((double)_data.Map.WorldWidth,_data.Map.WorldHeight);
                    int w=Math.Max(1,(int)Math.Ceiling(_data.Map.WorldWidth*fit)),h=Math.Max(1,(int)Math.Ceiling(_data.Map.WorldHeight*fit));
                    _v.Scale=fit; _v.CamX=_data.Map.WorldWidth/2; _v.CamY=_data.Map.WorldHeight/2;
                    using var bmp=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
                    using(var g=Graphics.FromImage(bmp))Render(g,w,h,true);
                    bmp.Save(path,ImageFormat.Png);
                }
                finally {_v.Scale=scale;_v.CamX=cx;_v.CamY=cy;_v.Width=oldW;_v.Height=oldH;Invalidate();}
            }
            private void Mark(Graphics g,float x,float y,string name,Brush brush) { float sx=_v.ToScreenX(x),sy=_v.ToScreenY(y); if(sx<0||sy<0||sx>_v.Width||sy>_v.Height)return; g.FillEllipse(brush,sx-3,sy-3,6,6); g.DrawString(name,_res.Small,Brushes.Black,sx+5,sy+2); g.DrawString(name,_res.Small,brush,sx+4,sy+1); }
            protected override void Dispose(bool disposing) { if(disposing) { _timer.Stop(); _timer.Dispose(); Clear(); _res.Dispose(); } base.Dispose(disposing); }
        }
    }
}
