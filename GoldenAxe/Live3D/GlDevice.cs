using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace GoldenAxe;

/// <summary>Offscreen OpenGL / GLES context used to draw Live 3D into a 1280×896 FBO.</summary>
internal sealed class GlDevice : IDisposable
{
    public const int Width = ArcadeData.Width * HdAssetKeys.Scale;
    public const int Height = ArcadeData.Height * HdAssetKeys.Scale;

    private readonly IWindow m_window;
    public GL Gl { get; }
    public bool IsGles { get; }
    public uint Framebuffer { get; }
    public uint ColorTexture { get; }
    public uint DepthBuffer { get; }
    public uint ShadowFramebuffer { get; }
    public uint ShadowTexture { get; }
    public const int ShadowSize = 1024;

    private GlDevice(IWindow window, GL gl, bool gles, uint fbo, uint color, uint depth, uint shadowFbo, uint shadowTex)
    {
        m_window = window;
        Gl = gl;
        IsGles = gles;
        Framebuffer = fbo;
        ColorTexture = color;
        DepthBuffer = depth;
        ShadowFramebuffer = shadowFbo;
        ShadowTexture = shadowTex;
    }

    public static GlDevice TryCreate()
    {
        try
        {
            Silk.NET.Windowing.Glfw.GlfwWindowing.RegisterPlatform();
        }
        catch
        {
            // Platform registration is optional when the default backend is already present.
        }

        foreach (var api in Apis())
        {
            IWindow window = null;
            try
            {
                var options = WindowOptions.Default;
                options.Size = new Vector2D<int>(Width, Height);
                options.IsVisible = false;
                options.Title = "GoldenAxeLive3D";
                options.API = api;
                options.ShouldSwapAutomatically = false;
                options.IsEventDriven = true;
                options.VSync = false;
                window = Window.Create(options);
                window.Initialize();
                var gl = GL.GetApi(window);
                var version = gl.GetStringS(StringName.Version) ?? "";
                var gles = version.Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase) ||
                           api.API == ContextAPI.OpenGLES;
                var device = CreateTargets(window, gl, gles);
                if (device != null)
                    return device;
            }
            catch
            {
                try { window?.Dispose(); } catch { /* ignored */ }
            }
        }
        return null;
    }

    private static IEnumerable<GraphicsAPI> Apis()
    {
        yield return new GraphicsAPI(ContextAPI.OpenGLES, ContextProfile.Core, ContextFlags.Default, new APIVersion(3, 0));
        yield return new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));
        yield return GraphicsAPI.Default;
    }

    private static GlDevice CreateTargets(IWindow window, GL gl, bool gles)
    {
        window.MakeCurrent();
        var color = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, color);
        unsafe
        {
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, Width, Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, null);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);

        var depth = gl.GenRenderbuffer();
        gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
        gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, Width, Height);

        var fbo = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, color, 0);
        gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            RenderbufferTarget.Renderbuffer, depth);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            return null;

        var shadowTex = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, shadowTex);
        unsafe
        {
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent24, ShadowSize, ShadowSize, 0,
                PixelFormat.DepthComponent, PixelType.UnsignedInt, null);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, (int)GLEnum.None);

        var shadowFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, shadowFbo);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            TextureTarget.Texture2D, shadowTex, 0);
        if (!gles)
            gl.DrawBuffer(DrawBufferMode.None);
        gl.ReadBuffer(ReadBufferMode.None);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
        {
            // Shadow map is optional; keep the colour target.
            shadowFbo = 0;
        }

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        return new GlDevice(window, gl, gles, fbo, color, depth, shadowFbo, shadowTex);
    }

    public void MakeCurrent() => m_window.MakeCurrent();

    public unsafe void ReadBgra(Span<int> destination)
    {
        MakeCurrent();
        Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
        var pixels = new byte[Width * Height * 4];
        fixed (byte* ptr = pixels)
            Gl.ReadPixels(0, 0, Width, Height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        for (var y = 0; y < Height; y++)
        {
            var srcY = Height - 1 - y;
            for (var x = 0; x < Width; x++)
            {
                var s = (srcY * Width + x) * 4;
                var r = pixels[s];
                var g = pixels[s + 1];
                var b = pixels[s + 2];
                var a = pixels[s + 3];
                destination[y * Width + x] = b | (g << 8) | (r << 16) | (a << 24);
            }
        }
    }

    public uint Compile(string vertex, string fragment)
    {
        var vs = CompileShader(ShaderType.VertexShader, vertex);
        var fs = CompileShader(ShaderType.FragmentShader, fragment);
        var program = Gl.CreateProgram();
        Gl.AttachShader(program, vs);
        Gl.AttachShader(program, fs);
        Gl.LinkProgram(program);
        Gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
        Gl.DeleteShader(vs);
        Gl.DeleteShader(fs);
        if (linked == 0)
        {
            var log = Gl.GetProgramInfoLog(program);
            Gl.DeleteProgram(program);
            throw new InvalidOperationException("Live 3D shader link failed: " + log);
        }
        return program;
    }

    private uint CompileShader(ShaderType type, string source)
    {
        var shader = Gl.CreateShader(type);
        Gl.ShaderSource(shader, source);
        Gl.CompileShader(shader);
        Gl.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);
        if (compiled == 0)
        {
            var log = Gl.GetShaderInfoLog(shader);
            Gl.DeleteShader(shader);
            throw new InvalidOperationException("Live 3D shader compile failed: " + log);
        }
        return shader;
    }

    public string Header() => IsGles
        ? "#version 300 es\nprecision highp float;\nprecision highp int;\n"
        : "#version 330 core\n";

    public void Dispose()
    {
        try
        {
            MakeCurrent();
            Gl.DeleteFramebuffer(Framebuffer);
            Gl.DeleteTexture(ColorTexture);
            Gl.DeleteRenderbuffer(DepthBuffer);
            if (ShadowFramebuffer != 0)
                Gl.DeleteFramebuffer(ShadowFramebuffer);
            Gl.DeleteTexture(ShadowTexture);
        }
        catch
        {
            // Context may already be gone.
        }
        m_window.Dispose();
        Gl.Dispose();
    }
}
