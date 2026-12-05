using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Core.Gfx;
namespace GameViewer.App.Render
{
    // Experimental isolated offscreen pass. UI thread only.
    internal sealed class WaterGpuOverlay : IDisposable
    {
        internal static readonly bool Enabled = GameViewer.Core.Config.EngineConfig.Current.Graphics.EnableGpuWater && GameViewer.Core.Config.EngineConfig.Current.Graphics.Enable3D;
        [DllImport("opengl32.dll")] private static extern IntPtr wglGetCurrentDC();
        [DllImport("opengl32.dll")] private static extern IntPtr wglGetCurrentContext();
        [DllImport("opengl32.dll")] private static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
        private GlContext _ctx;
        private uint _program, _vao, _mask, _color, _fbo;
        private Bitmap _bitmap;
        private byte[] _pixels;
        private int _w, _h;
        private bool _failed;
        private bool _hasFrame;
        private long _lastFrame;
        private float _wx, _wy, _ww, _wh, _rain, _storm;
        private bool _high;
        private int _sw, _sh;
        private readonly System.Collections.Generic.Dictionary<string, int> _uniforms = new();
        private const string Vs = @"#version 330 core
uniform vec4 uWorldRect;
out vec2 vWorld;
void main(){
 vec2 c=vec2(float(gl_VertexID & 1),float((gl_VertexID >> 1)&1));
 vWorld=uWorldRect.xy+vec2(c.x,1.0-c.y)*uWorldRect.zw;
 gl_Position=vec4(c*2.0-1.0,0.0,1.0);
}";
        private const string Fs = @"#version 330 core
in vec2 vWorld;
out vec4 oColor;
uniform sampler2D uWaterMask; // R8, raw byte mask: 16=water, 1/2/4/8=N/S/W/E
uniform vec2 uMaskSize;
uniform float uTileSize;
uniform float uTime; // seconds, wrap at 200*pi
uniform int uQuality; // 0=off, 1=medium, 2=high
uniform float uLight; // 0..1
uniform float uRain; // 0..1
uniform float uStorm; // 0..1
void main() {
    vec2 cell=vWorld/uTileSize;
    ivec2 tile=ivec2(floor(cell));
    if(uQuality==0 || any(lessThan(tile,ivec2(0))) || any(greaterThanEqual(tile,ivec2(uMaskSize)))) discard;
    int mask=int(floor(texelFetch(uWaterMask,tile,0).r*255.0+0.5));
    if((mask & 16)==0) discard;
    vec2 p=vWorld;
    float rain=clamp(uRain,0.0,1.0), storm=clamp(uStorm,0.0,1.0);
    float rough=1.0+0.45*rain+0.8*storm;
    float q1=dot(p,vec2(2.1,1.3))+uTime*2.0;
    float q2=dot(p,vec2(-1.4,2.8))-uTime*1.4;
    float w1=sin(q1), w2=sin(q2);
    vec2 slope=rough*(0.065*cos(q1)*vec2(2.1,1.3)+0.045*cos(q2)*vec2(-1.4,2.8));
    vec3 normal=normalize(vec3(-slope,1.0));
    float glint=pow(max(0.0,dot(normal,normalize(vec3(0.22,-0.18,1.0)))),mix(48.0,16.0,max(rain,storm)));
    float ripple=pow(max(0.0,0.5+0.25*(w1+w2)),5.0);
    float caustic=pow(max(0.0,0.5+0.5*sin(w1*2.0+w2*2.0)),8.0);
    vec2 f=fract(cell);
    float edge=1.0;
    if((mask & 1)!=0) edge=min(edge,f.y);
    if((mask & 2)!=0) edge=min(edge,1.0-f.y);
    if((mask & 4)!=0) edge=min(edge,f.x);
    if((mask & 8)!=0) edge=min(edge,1.0-f.x);
    // Distorted shoreline band; no scene/depth texture is sampled.
    float shore=1.0-smoothstep(0.04,0.65,edge);
    float foamEdge=max(0.0,edge+0.018*w2);
    float foam=(1.0-smoothstep(0.025,0.12,foamEdge))*smoothstep(-0.2,0.8,w1);
    // Stylized oblique view, not the actual camera direction.
    vec3 viewDir=normalize(vec3(0.0,-0.85,0.65));
    float fresnel=0.02+0.98*pow(1.0-clamp(dot(normal,viewDir),0.0,1.0),5.0);
    vec3 reflected=reflect(-viewDir,normal);
    float sky=clamp(reflected.z*0.5+0.5,0.0,1.0);
    float light=clamp(uLight,0.0,1.0);
    float a=(0.025+0.10*ripple+0.055*glint)*light;
    if(uQuality>=2) a+=(0.045*caustic+0.23*foam*(1.0+0.35*storm))*light;
    a=clamp(a,0.0,0.38);
    vec3 tint=mix(vec3(0.30,0.72,0.76),vec3(0.34,0.48,0.53),max(rain,storm)*0.65);
    vec3 shallow=mix(tint,vec3(0.48,0.78,0.66),0.30*shore);
    vec3 skyTint=mix(vec3(0.38,0.55,0.61),vec3(0.72,0.88,0.94),sky);
    skyTint=mix(skyTint,vec3(0.38,0.44,0.49),max(rain,storm)*0.7);
    vec3 surface=mix(shallow,skyTint,clamp(fresnel*light,0.0,0.65));
    vec3 c=mix(surface,vec3(0.86,0.98,0.96),clamp(ripple+foam+0.25*glint,0.0,1.0));
    oColor=vec4(c*a,a); // premultiplied alpha: ONE, ONE_MINUS_SRC_ALPHA
}";
        private static uint Compile(uint type, string source)
        {
            uint s=Gl.CreateShader(type);
            try { Gl.ShaderSource(s,1,new[]{source},null); Gl.CompileShader(s); Gl.GetShaderiv(s,Gl.COMPILE_STATUS,out int ok);
                if(ok==0){var log=new StringBuilder(2048); Gl.GetShaderInfoLog(s,log.Capacity,out int len,log); throw new InvalidOperationException(log.ToString());} return s; }
            catch { Gl.DeleteShader(s); throw; }
        }
        private void Init(byte[] mask,int mw,int mh)
        {
            _ctx=new GlContext(); _ctx.Create();
            uint vs=0,fs=0;
            try { vs=Compile(Gl.VERTEX_SHADER,Vs); fs=Compile(Gl.FRAGMENT_SHADER,Fs); _program=Gl.CreateProgram(); Gl.AttachShader(_program,vs); Gl.AttachShader(_program,fs); Gl.LinkProgram(_program); Gl.GetProgramiv(_program,Gl.LINK_STATUS,out int ok); if(ok==0) throw new InvalidOperationException("Water program link failed"); }
            finally { if(vs!=0) Gl.DeleteShader(vs); if(fs!=0) Gl.DeleteShader(fs); }
            _vao=Gl.GenVao(); _mask=Gl.GenTexture(); _color=Gl.GenTexture(); _fbo=Gl.GenFbo();
            Gl.BindTexture(Gl.TEXTURE_2D,_mask); Filter(); Gl.PixelStorei(Gl.UNPACK_ALIGNMENT,1);
            var pin=GCHandle.Alloc(mask,GCHandleType.Pinned);
            try { Gl.TexImage2D(Gl.TEXTURE_2D,0,0x8229,mw,mh,0,0x1903,Gl.UNSIGNED_BYTE,pin.AddrOfPinnedObject()); }
            finally { pin.Free(); Gl.PixelStorei(Gl.UNPACK_ALIGNMENT,4); }
        }
        private static void Filter(){ Gl.TexParameteri(Gl.TEXTURE_2D,Gl.TEXTURE_MIN_FILTER,Gl.NEAREST); Gl.TexParameteri(Gl.TEXTURE_2D,Gl.TEXTURE_MAG_FILTER,Gl.NEAREST); Gl.TexParameteri(Gl.TEXTURE_2D,Gl.TEXTURE_WRAP_S,Gl.CLAMP_TO_EDGE); Gl.TexParameteri(Gl.TEXTURE_2D,Gl.TEXTURE_WRAP_T,Gl.CLAMP_TO_EDGE); }
        private int Loc(string name)
        {
            if (!_uniforms.TryGetValue(name, out int location))
                _uniforms[name] = location = Gl.GetUniformLocation(_program, name);
            return location;
        }
        internal bool TryDraw(IGfx g,byte[] mask,int mw,int mh,float tile,int sw,int sh,float wx,float wy,float ww,float wh,long now,bool high,float rain,float storm)
        {
            if(_failed || sw<=0 || sh<=0 || ww<=0 || wh<=0) return false;
            // Reuse only an exactly aligned frame; camera movement invalidates it.
            long interval = high ? 33 : 50;
            if (_hasFrame && now >= _lastFrame && now - _lastFrame < interval &&
                sw == _sw && sh == _sh && wx == _wx && wy == _wy && ww == _ww && wh == _wh &&
                high == _high && Math.Abs(rain - _rain) < .02f && Math.Abs(storm - _storm) < .02f)
            {
                g.DrawImage(_bitmap, 0, 0, sw, sh);
                return true;
            }
            _hasFrame = false;
            IntPtr dc=wglGetCurrentDC(),rc=wglGetCurrentContext();
            try {
                if(_ctx==null) Init(mask,mw,mh); else _ctx.EnsureCurrent();
                float scale=Math.Min(0.5f,768f/Math.Max(sw,sh)); int w=Math.Max(1,(int)(sw*scale)),h=Math.Max(1,(int)(sh*scale));
                if(_bitmap==null || w!=_w || h!=_h){ _bitmap?.Dispose(); _bitmap=new Bitmap(w,h,PixelFormat.Format32bppPArgb); _pixels=new byte[checked(w*h*4)]; _w=w;_h=h;
                    Gl.BindTexture(Gl.TEXTURE_2D,_color); Filter(); Gl.TexImage2D(Gl.TEXTURE_2D,0,(int)Gl.RGBA8,w,h,0,Gl.RGBA,Gl.UNSIGNED_BYTE,IntPtr.Zero);
                    Gl.BindFramebuffer(Gl.FRAMEBUFFER,_fbo); Gl.FramebufferTexture2D(Gl.FRAMEBUFFER,Gl.COLOR_ATTACHMENT0,Gl.TEXTURE_2D,_color,0);
                    if(Gl.CheckFramebufferStatus(Gl.FRAMEBUFFER)!=Gl.FRAMEBUFFER_COMPLETE) throw new InvalidOperationException("Water FBO incomplete"); }
                Gl.BindFramebuffer(Gl.FRAMEBUFFER,_fbo); Gl.Viewport(0,0,w,h); Gl.Disable(Gl.BLEND); Gl.Disable(Gl.DEPTH_TEST); Gl.Disable(Gl.SCISSOR_TEST); Gl.Disable(Gl.CULL_FACE); Gl.ClearColor(0,0,0,0); Gl.Clear(Gl.COLOR_BUFFER_BIT);
                Gl.UseProgram(_program); Gl.BindVertexArray(_vao); Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D,_mask);
                Gl.Uniform1i(Loc("uWaterMask"),0); Gl.Uniform2f(Loc("uMaskSize"),mw,mh); Gl.Uniform1f(Loc("uTileSize"),tile); Gl.Uniform1f(Loc("uTime"),(float)(now/1000.0%(200*Math.PI))); Gl.Uniform1i(Loc("uQuality"),high?2:1); Gl.Uniform1f(Loc("uLight"),Math.Clamp(1f-.35f*rain-.45f*storm,.2f,1f)); Gl.Uniform1f(Loc("uRain"),rain); Gl.Uniform1f(Loc("uStorm"),storm); Gl.Uniform4f(Loc("uWorldRect"),wx,wy,ww,wh);
                Gl.DrawArrays(Gl.TRIANGLE_STRIP,0,4); Gl.ReadBuffer(Gl.COLOR_ATTACHMENT0); Gl.PixelStorei(Gl.PACK_ALIGNMENT,1);
                var pin=GCHandle.Alloc(_pixels,GCHandleType.Pinned); try { Gl.ReadPixels(0,0,w,h,Gl.BGRA,Gl.UNSIGNED_BYTE,pin.AddrOfPinnedObject()); } finally { pin.Free(); }
                if(Gl.GetError()!=0) throw new InvalidOperationException("Water GL error");
                var bd=_bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                try { for(int y=0;y<h;y++) Marshal.Copy(_pixels,(h-1-y)*w*4,IntPtr.Add(bd.Scan0,y*bd.Stride),w*4); } finally { _bitmap.UnlockBits(bd); }
                GfxImages.Touch(_bitmap);
                _lastFrame = now; _sw = sw; _sh = sh;
                _wx = wx; _wy = wy; _ww = ww; _wh = wh;
                _rain = rain; _storm = storm; _high = high; _hasFrame = true;
            } catch(Exception ex){ _failed=true; ReleaseContext(); Console.Error.WriteLine("GPU water fallback: "+ex.Message); return false; }
            finally { wglMakeCurrent(dc,rc); }
            g.DrawImage(_bitmap,0,0,sw,sh); return true;
        }
        private void ReleaseContext()
        {
            // Destroying the isolated context releases its unshared GL objects.
            try { _ctx?.Dispose(); }
            catch (Exception ex) { Console.Error.WriteLine("GPU water cleanup: " + ex.Message); }
            finally { _hasFrame = false; _uniforms.Clear(); _ctx = null; _program = _vao = _mask = _color = _fbo = 0;
                _bitmap?.Dispose(); _bitmap = null; _pixels = null; _w = _h = 0; }
        }
        public void Dispose()
        {
            _failed = true;
            if (_ctx == null && _bitmap == null) return;
            IntPtr dc = wglGetCurrentDC(), rc = wglGetCurrentContext();
            try { ReleaseContext(); }
            finally { wglMakeCurrent(dc, rc); }
        }
    }
}
