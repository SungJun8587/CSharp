// GlCore.cs : OpenGL 3.3 core 바닥 도구 — 셰이더, 텍스처 읽기, 사각형/선 배치(Batch).
// 모든 그리기는 한 셰이더를 쓴다. 정점 = (x, y, u, v, r, g, b, a). u 가 0 보다 작으면 텍스처 없이 색만 쓴다.
using System;
using System.IO;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using StbImageSharp;

namespace Game.MapEditor;

public sealed class Shader : IDisposable
{
    public readonly int Program;
    private readonly int _uCenter, _uScale, _uTex;

    private const string Vs = @"#version 330 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aCol;
uniform vec2 uCenter;
uniform vec2 uScale;
out vec2 vUv;
out vec4 vCol;
void main()
{
    vUv = aUv; vCol = aCol;
    gl_Position = vec4((aPos - uCenter) * uScale, 0.0, 1.0);
}";

    private const string Fs = @"#version 330 core
in vec2 vUv;
in vec4 vCol;
uniform sampler2D uTex;
out vec4 oColor;
void main()
{
    vec4 t = (vUv.x < 0.0) ? vec4(1.0) : texture(uTex, vUv);
    oColor = t * vCol;
    if (oColor.a <= 0.003) discard;
}";

    private static int Compile(ShaderType type, string src)
    {
        int s = GL.CreateShader(type);
        GL.ShaderSource(s, src);
        GL.CompileShader(s);
        GL.GetShader(s, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException(type + " shader: " + GL.GetShaderInfoLog(s));
        return s;
    }

    public Shader()
    {
        int vs = Compile(ShaderType.VertexShader, Vs), fs = Compile(ShaderType.FragmentShader, Fs);
        Program = GL.CreateProgram();
        GL.AttachShader(Program, vs); GL.AttachShader(Program, fs);
        GL.LinkProgram(Program);
        GL.GetProgram(Program, GetProgramParameterName.LinkStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException("link: " + GL.GetProgramInfoLog(Program));
        GL.DeleteShader(vs); GL.DeleteShader(fs);
        _uCenter = GL.GetUniformLocation(Program, "uCenter");
        _uScale = GL.GetUniformLocation(Program, "uScale");
        _uTex = GL.GetUniformLocation(Program, "uTex");
    }

    /// <summary>월드 좌표 (cx, cy) 가 화면 가운데에 오고 월드 한 단위가 zoom 픽셀이 되도록 변환을 정한다.</summary>
    public void SetWorldView(Camera c)
    {
        GL.UseProgram(Program);
        GL.Uniform2(_uCenter, c.X, c.Y);
        GL.Uniform2(_uScale, 2f * c.Zoom / c.Width, -2f * c.Zoom / c.Height);
        GL.Uniform1(_uTex, 0);
    }

    /// <summary>화면 픽셀 좌표(왼쪽 위 원점)를 그대로 쓰는 변환.</summary>
    public void SetScreenView(int w, int h)
    {
        GL.UseProgram(Program);
        GL.Uniform2(_uCenter, w * 0.5f, h * 0.5f);
        GL.Uniform2(_uScale, 2f / w, -2f / h);
        GL.Uniform1(_uTex, 0);
    }

    public void Dispose() { GL.DeleteProgram(Program); }
}

public sealed class Texture : IDisposable
{
    public readonly int Id, Width, Height;
    /// <summary>읽어 둔 픽셀(ARGB, 행 우선). 스프라이트의 대표색을 구하는 데 쓴다.</summary>
    public readonly int[] Argb;

    public Texture(int id, int w, int h, int[] argb) { Id = id; Width = w; Height = h; Argb = argb; }

    /// <summary>PNG/JPG 등을 읽어 텍스처로 올린다. 읽지 못하면 null 과 사유.</summary>
    public static Texture? Load(string path, out string error)
    {
        error = "";
        try
        {
            using FileStream fs = File.OpenRead(path);
            ImageResult img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha);
            int id = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, id);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, img.Width, img.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, img.Data);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            int[] argb = new int[img.Width * img.Height];
            for (int i = 0; i < argb.Length; ++i) argb[i] = (img.Data[i * 4 + 3] << 24) | (img.Data[i * 4] << 16) | (img.Data[i * 4 + 1] << 8) | img.Data[i * 4 + 2];
            return new Texture(id, img.Width, img.Height, argb);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
        {
            error = e.Message;
            return null;
        }
    }

    public void Dispose() { GL.DeleteTexture(Id); }
}

/// <summary>사각형/선/원을 모아서 한 번에 그린다. 텍스처가 바뀌면 먼저 내보낸다.</summary>
public sealed class Batch : IDisposable
{
    private const int MaxQuads = 8192;
    private const int Stride = 8;
    private readonly float[] _v = new float[MaxQuads * 4 * Stride];
    private readonly int _vao, _vbo, _ebo;
    private int _n, _tex;

    public Batch()
    {
        uint[] idx = new uint[MaxQuads * 6];
        for (int i = 0; i < MaxQuads; ++i)
        {
            uint b = (uint)(i * 4);
            idx[i * 6] = b; idx[i * 6 + 1] = b + 1; idx[i * 6 + 2] = b + 2; idx[i * 6 + 3] = b; idx[i * 6 + 4] = b + 2; idx[i * 6 + 5] = b + 3;
        }
        _vao = GL.GenVertexArray(); _vbo = GL.GenBuffer(); _ebo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, _v.Length * sizeof(float), IntPtr.Zero, BufferUsageHint.DynamicDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, idx.Length * sizeof(uint), idx, BufferUsageHint.StaticDraw);
        Layout();
        GL.BindVertexArray(0);
    }

    /// <summary>정점 속성 배치(배치와 청크가 같은 모양을 쓴다). VAO 와 ArrayBuffer 가 묶인 상태에서 부른다.</summary>
    public static void Layout()
    {
        GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, Stride * sizeof(float), 0);
        GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, Stride * sizeof(float), 2 * sizeof(float));
        GL.EnableVertexAttribArray(2); GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, Stride * sizeof(float), 4 * sizeof(float));
    }

    public static int FloatsPerVertex { get { return Stride; } }

    public void Texture(int id) { if (id != _tex) { Flush(); _tex = id; } }

    public void Flush()
    {
        if (_n == 0) return;
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _tex);
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, _n * 4 * Stride * sizeof(float), _v);
        GL.DrawElements(PrimitiveType.Triangles, _n * 6, DrawElementsType.UnsignedInt, 0);
        _n = 0;
    }

    private void Vert(ref int o, float x, float y, float u, float v, Color4 c)
    {
        _v[o++] = x; _v[o++] = y; _v[o++] = u; _v[o++] = v; _v[o++] = c.R; _v[o++] = c.G; _v[o++] = c.B; _v[o++] = c.A;
    }

    /// <summary>네 점(시계 방향이든 반시계든 상관없음)으로 된 사각형. u0 &lt; 0 이면 색만 쓴다.</summary>
    public void Quad(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, float u0, float v0, float u1, float v1, Color4 c)
    {
        if (_n >= MaxQuads) Flush();
        int o = _n * 4 * Stride;
        Vert(ref o, x0, y0, u0, v0, c); Vert(ref o, x1, y1, u1, v0, c); Vert(ref o, x2, y2, u1, v1, c); Vert(ref o, x3, y3, u0, v1, c);
        ++_n;
    }

    public void Rect(float x, float y, float w, float h, Color4 c) { Quad(x, y, x + w, y, x + w, y + h, x, y + h, -1f, -1f, -1f, -1f, c); }

    public void Sprite(float x, float y, float w, float h, float u0, float v0, float u1, float v1, Color4 c, bool flip = false)
    {
        if (flip) { float t = u0; u0 = u1; u1 = t; }
        Quad(x, y, x + w, y, x + w, y + h, x, y + h, u0, v0, u1, v1, c);
    }

    public void RectOutline(float x, float y, float w, float h, float t, Color4 c)
    {
        Rect(x, y, w, t, c); Rect(x, y + h - t, w, t, c); Rect(x, y + t, t, h - 2 * t, c); Rect(x + w - t, y + t, t, h - 2 * t, c);
    }

    public void Line(float x0, float y0, float x1, float y1, float t, Color4 c)
    {
        float dx = x1 - x0, dy = y1 - y0, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6f) return;
        float nx = -dy / len * t * 0.5f, ny = dx / len * t * 0.5f;
        Quad(x0 + nx, y0 + ny, x1 + nx, y1 + ny, x1 - nx, y1 - ny, x0 - nx, y0 - ny, -1f, -1f, -1f, -1f, c);
    }

    public void CircleOutline(float cx, float cy, float r, int seg, float t, Color4 c)
    {
        float px = cx + r, py = cy;
        for (int i = 1; i <= seg; ++i)
        {
            float a = i * MathF.PI * 2f / seg, x = cx + MathF.Cos(a) * r, y = cy + MathF.Sin(a) * r;
            Line(px, py, x, y, t, c);
            px = x; py = y;
        }
    }

    /// <summary>원을 부채꼴 조각으로 채운다.</summary>
    public void CircleFill(float cx, float cy, float r, int seg, Color4 c)
    {
        float px = cx + r, py = cy;
        for (int i = 1; i <= seg; ++i)
        {
            float a = i * MathF.PI * 2f / seg, x = cx + MathF.Cos(a) * r, y = cy + MathF.Sin(a) * r;
            Quad(cx, cy, px, py, x, y, x, y, -1f, -1f, -1f, -1f, c);
            px = x; py = y;
        }
    }

    public void Dispose() { GL.DeleteBuffer(_vbo); GL.DeleteBuffer(_ebo); GL.DeleteVertexArray(_vao); }
}
