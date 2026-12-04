using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Core.Gfx;

namespace GameViewer.App.Forest
{
    // Current GL context required. Caller owns textures and blend/depth/scissor state.
    // Premultiplied alpha; UV origin is the first uploaded texture row.
    internal sealed class GlSpriteBatch : IDisposable
    {
        private const int Stride = 7, Capacity = 2048 * 6;
        private readonly float[] _data = new float[Capacity * Stride];
        private uint _program, _vao, _vbo, _texture;
        private int _count, _width, _height, _screen, _sampler;
        private bool _active;
        public int DrawCalls { get; private set; }
        public int SpriteCount { get; private set; }
        public int TextureBinds { get; private set; }
        private const string Vs = @"#version 330 core
layout(location=0) in vec2 aPos;
layout(location=1) in vec2 aUv;
layout(location=2) in float aAlpha;
layout(location=3) in vec2 aWind;
uniform vec2 uScreen;
out vec2 vUv;
out float vAlpha;
void main(){ vec2 p=aPos+vec2(aWind.x*aWind.y,0.0); vec2 n=p/uScreen*2.0-1.0;
 gl_Position=vec4(n.x,-n.y,0.0,1.0); vUv=aUv; vAlpha=aAlpha; }";
        private const string Fs = @"#version 330 core
uniform sampler2D uTex;
in vec2 vUv;
in float vAlpha;
out vec4 oColor;
void main(){ oColor=texture(uTex,vUv)*vAlpha; }";
        public GlSpriteBatch()
        {
            try {
                _program=ZoneGl.LinkProgram(Vs,Fs,"sprite batch");
                _screen=Gl.GetUniformLocation(_program,"uScreen");
                _sampler=Gl.GetUniformLocation(_program,"uTex");
                _vao=Gl.GenVao(); _vbo=Gl.GenBuffer();
                Gl.BindVertexArray(_vao); Gl.BindBuffer(Gl.ARRAY_BUFFER,_vbo);
                int offset=0;
                for(uint i=0;i<4;i++) { int size=i==2?1:2; Gl.EnableVertexAttribArray(i); Gl.VertexAttribPointer(i,size,Gl.FLOAT,0,Stride*4,(IntPtr)(offset*4)); offset+=size; }
                Gl.BindVertexArray(0);
            } catch { Dispose(); throw; }
        }
        public void Begin(int width,int height)
        {
            if(_program==0) throw new ObjectDisposedException(nameof(GlSpriteBatch));
            if(_active) throw new InvalidOperationException("Batch already active");
            if(width<=0 || height<=0) throw new ArgumentOutOfRangeException(nameof(width));
            _width=width; _height=height; _count=0; _texture=0; _active=true;
            DrawCalls=SpriteCount=TextureBinds=0;
        }
        // Caller supplies sorted sprites; no texture sorting (preserves painter order).
        public void Add(uint texture, RectangleF dest, RectangleF uv, float alpha=1f,
            float radians=0f, float pivotX=0.5f, float pivotY=1f, bool flip=false, float windPixels=0f)
        {
            if(!_active) throw new InvalidOperationException("Begin required");
            if(texture==0 || dest.Width<=0 || dest.Height<=0 || alpha<=0) return;
            if(_count+6>Capacity || (_count>0 && _texture!=texture)) Flush();
            _texture=texture;
            float c=radians==0f ? 1f : MathF.Cos(radians), s=radians==0f ? 0f : MathF.Sin(radians);
            float opacity=Math.Clamp(alpha,0f,1f);
            for(int k=0;k<6;k++) {
                int corner=k==0?0:k==1?1:k==2||k==3?2:k==4?1:3;
                float x=corner&1,y=corner>>1;
                float dx=(x-pivotX)*dest.Width,dy=(y-pivotY)*dest.Height;
                int i=_count++*Stride;
                _data[i++]=dest.X+pivotX*dest.Width+dx*c-dy*s;
                _data[i++]=dest.Y+pivotY*dest.Height+dx*s+dy*c;
                _data[i++]=uv.X+(flip?1-x:x)*uv.Width; _data[i++]=uv.Y+y*uv.Height;
                _data[i++]=opacity; _data[i++]=windPixels; _data[i++]=1-y;
            }
            SpriteCount++;
        }
        // Flush before external GL draws or state changes. GL bindings are intentionally not restored.
        public void Flush()
        {
            if(_count==0) return;
            Gl.UseProgram(_program); Gl.Uniform2f(_screen,_width,_height); Gl.Uniform1i(_sampler,0);
            Gl.ActiveTexture(Gl.TEXTURE0); Gl.BindTexture(Gl.TEXTURE_2D,_texture); TextureBinds++;
            Gl.BindVertexArray(_vao); Gl.BindBuffer(Gl.ARRAY_BUFFER,_vbo);
            var pin=GCHandle.Alloc(_data,GCHandleType.Pinned);
            try { Gl.BufferData(Gl.ARRAY_BUFFER,(IntPtr)(_count*Stride*4),pin.AddrOfPinnedObject(),0x88E0u); }
            finally { pin.Free(); }
            Gl.DrawArrays(Gl.TRIANGLES,0,_count); DrawCalls++; _count=0;
        }
        public void End(){ if(!_active) return; Flush(); _active=false; }
        public void Dispose(){ _active=false; _count=0; Gl.DeleteBuf(_vbo); _vbo=0; Gl.DeleteVao(_vao); _vao=0; if(_program!=0){Gl.DeleteProgram(_program);_program=0;} }
    }
}
