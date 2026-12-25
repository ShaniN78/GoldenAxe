using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace GoldenAxe;

internal enum Live3DQuality { Low, Balanced, High }

/// <summary>Offscreen OpenGL / GLES context used to draw Live 3D into a 1280×896 FBO.</summary>
internal sealed class GlDevice : IDisposable
{
    public const int Width = ArcadeData.Width * HdAssetKeys.Scale;
    public const int Height = ArcadeData.Height * HdAssetKeys.Scale;

    private readonly IWindow m_window;
    private int[] m_pixels;
    private uint m_composite;
    public Live3DQuality Quality { get; private set; }
    public string Adapter { get; }
    public int SceneWidth => ArcadeData.Width * ((int)Quality + 2);
    public int SceneHeight => ArcadeData.Height * ((int)Quality + 2);
    public GL Gl { get; }
    public bool IsGles { get; }
    public uint Framebuffer { get; }
    public uint ColorTexture { get; }
    public uint DepthBuffer { get; }
    public uint MsaaFramebuffer { get; }
    public uint MsaaColor { get; }
    public uint MsaaDepth { get; }
    public uint ShadowFramebuffer { get; }
    public uint ShadowTexture { get; }
    public int SampleCount => Quality == Live3DQuality.High && MsaaFramebuffer != 0 ? 4 : 1;
    public int MaxSamples { get; }
    public uint DrawFramebuffer => SampleCount > 1 && MsaaFramebuffer != 0 ? MsaaFramebuffer : Framebuffer;
    public const int ShadowSize = 1024;
    public string ApiName => IsGles ? "OpenGL ES 3.0" : "OpenGL 3.3";

    private GlDevice(IWindow window, GL gl, bool gles, uint fbo, uint color, uint depth,
        uint msaaFbo, uint msaaColor, uint msaaDepth, int maxSamples,
        uint shadowFbo, uint shadowTex)
    {
        m_window = window;
        Gl = gl;
        IsGles = gles;
        Framebuffer = fbo;
        ColorTexture = color;
        DepthBuffer = depth;
        MsaaFramebuffer = msaaFbo;
        MsaaColor = msaaColor;
        MsaaDepth = msaaDepth;
        Adapter = gl.GetStringS(StringName.Renderer) ?? "Unknown GPU";
        Quality = Live3DQuality.High;
        MaxSamples = maxSamples;
        ShadowFramebuffer = shadowFbo;
        ShadowTexture = shadowTex;
    }

    public static GlDevice TryCreate()
    {
        PreloadNativeGlfw();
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
                gl.Dispose();
                window.Dispose();
            }
            catch
            {
                try { window?.Dispose(); } catch { /* ignored */ }
            }
        }
        return null;
    }

    /// <summary>The Avalonia host owns the current context and its lifetime.</summary>
    internal static GlDevice FromCurrentContext(Func<string, IntPtr> getProcAddress)
    {
        var gl = GL.GetApi(getProcAddress);
        try
        {
            var es = (gl.GetStringS(StringName.Version) ?? "").Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase);
            gl.GetInteger(GetPName.MajorVersion, out int major);
            gl.GetInteger(GetPName.MinorVersion, out int minor);
            if (major < 3 || (!es && major == 3 && minor < 3))
                throw new NotSupportedException("Live 3D requires GLES 3 or OpenGL 3.3");
            return CreateTargets(null, gl, es) ?? throw new InvalidOperationException("Incomplete Live 3D framebuffer");
        }
        catch
        {
            gl.Dispose();
            throw;
        }
    }

    public void SetQuality(Live3DQuality quality) => Quality = quality;

    private static IEnumerable<GraphicsAPI> Apis()
    {
        yield return new GraphicsAPI(ContextAPI.OpenGLES, ContextProfile.Core, ContextFlags.Default, new APIVersion(3, 0));
        yield return new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));
        yield return GraphicsAPI.Default;
    }

    private static GlDevice CreateTargets(IWindow window, GL gl, bool gles)
    {
        window?.MakeCurrent();
        gl.Disable(EnableCap.SampleAlphaToCoverage);
        gl.Disable(EnableCap.SampleCoverage);
        gl.Disable(EnableCap.Blend);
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
        var packedDepth = true;
        gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Depth24Stencil8, Width, Height);

        var fbo = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, color, 0);
        gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
            RenderbufferTarget.Renderbuffer, depth);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
        {
            packedDepth = false;
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, Width, Height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer, 0);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                RenderbufferTarget.Renderbuffer, depth);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                return null;
        }

        gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
        if (!gles)
            gl.DrawBuffer(DrawBufferMode.ColorAttachment0);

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

        gl.GetInteger((GetPName)0x8D57, out int maxSamples);
        var samples = 1;
        uint msaaFbo = 0, msaaColor = 0, msaaDepth = 0;
        if (maxSamples >= 4)
        {
            msaaColor = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msaaColor);
            gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, 4, InternalFormat.Rgba8, Width, Height);
            msaaDepth = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msaaDepth);
            gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, 4,
                packedDepth ? InternalFormat.Depth24Stencil8 : InternalFormat.DepthComponent24, Width, Height);
            msaaFbo = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, msaaFbo);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                RenderbufferTarget.Renderbuffer, msaaColor);
            if (packedDepth)
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                    RenderbufferTarget.Renderbuffer, msaaDepth);
            else
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                    RenderbufferTarget.Renderbuffer, msaaDepth);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete)
            {
                samples = 4;
                if (!gles)
                    gl.Enable(EnableCap.Multisample);
            }
            else
            {
                gl.DeleteFramebuffer(msaaFbo);
                gl.DeleteRenderbuffer(msaaColor);
                gl.DeleteRenderbuffer(msaaDepth);
                msaaFbo = msaaColor = msaaDepth = 0;
            }
        }

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, samples > 1 ? msaaFbo : fbo);
        gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
        if (!gles)
            gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
        return new GlDevice(window, gl, gles, fbo, color, depth, msaaFbo, msaaColor, msaaDepth, Math.Max(1, maxSamples),
            shadowFbo, shadowTex);
    }

    public void ResolveMsaa()
    {
        if (SampleCount <= 1 || MsaaFramebuffer == 0)
            return;
        MakeCurrent();
        Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, MsaaFramebuffer);
        Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, Framebuffer);
        Gl.BlitFramebuffer(0, 0, Width, Height, 0, 0, Width, Height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
        Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
        if (!IsGles)
            Gl.DrawBuffer(DrawBufferMode.ColorAttachment0);
    }

    public void MakeCurrent() => m_window?.MakeCurrent();

    // The world compositor writes a vertically inverted BGRA result directly on the GPU.
    internal void ReadCompositeFrom(uint framebuffer) => m_composite = framebuffer;

    internal void ResolveScene() => ResolveMsaa();

    public unsafe void ReadBgra(Span<int> destination)
    {
        if (destination.Length < Width * Height)
            throw new ArgumentException("The readback buffer must hold a complete frame.", nameof(destination));
        MakeCurrent();
        if (m_composite != 0)
        {
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, m_composite);
            m_composite = 0;
            fixed (int* dst = destination)
                Gl.ReadPixels(0, 0, Width, Height, PixelFormat.Rgba, PixelType.UnsignedByte, dst);
            return;
        }
        ResolveMsaa();
        Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
        Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
        m_pixels ??= new int[Width * Height];
        fixed (int* ptr = m_pixels)
            Gl.ReadPixels(0, 0, Width, Height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        FlipRgba(m_pixels, destination);
    }

    internal static void FlipRgba(ReadOnlySpan<int> source, Span<int> destination)
    {
        var keep = new Vector<int>(unchecked((int)0xff00ff00));
        var red = new Vector<int>(255);
        var blue = new Vector<int>(0xff0000);
        for (var y = 0; y < Height; y++)
        {
            var row = source.Slice((Height - 1 - y) * Width, Width);
            var dest = destination.Slice(y * Width, Width);
            for (var x = 0; x < Width; x += Vector<int>.Count)
            {
                var v = new Vector<int>(row[x..]);
                ((v & keep) | ((v & red) << 16) | ((v & blue) >> 16)).CopyTo(dest[x..]);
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
            if (MsaaFramebuffer != 0)
                Gl.DeleteFramebuffer(MsaaFramebuffer);
            if (MsaaColor != 0)
                Gl.DeleteRenderbuffer(MsaaColor);
            if (MsaaDepth != 0)
                Gl.DeleteRenderbuffer(MsaaDepth);
            if (ShadowFramebuffer != 0)
                Gl.DeleteFramebuffer(ShadowFramebuffer);
            Gl.DeleteTexture(ShadowTexture);
        }
        catch
        {
            // Context may already be gone.
        }
        m_window?.Dispose();
        Gl.Dispose();
    }

    private static void PreloadNativeGlfw()
    {
        foreach (var path in NativeGlfwCandidates())
        {
            try
            {
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out _))
                    return;
            }
            catch
            {
                // Keep looking; Silk.NET may still resolve GLFW from PATH.
            }
        }
    }

    private static IEnumerable<string> NativeGlfwCandidates()
    {
        var root = AppContext.BaseDirectory;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            yield return Path.Combine(root, "glfw3.dll");
            yield return Path.Combine(root, "runtimes", "win-x64", "native", "glfw3.dll");
            yield return Path.Combine(root, "runtimes", "win-arm64", "native", "glfw3.dll");
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            yield return Path.Combine(root, "libglfw.3.dylib");
            yield return Path.Combine(root, "runtimes", "osx-x64", "native", "libglfw.3.dylib");
            yield return Path.Combine(root, "runtimes", "osx-arm64", "native", "libglfw.3.dylib");
        }
        else
        {
            yield return Path.Combine(root, "libglfw.so.3");
            yield return Path.Combine(root, "runtimes", "linux-x64", "native", "libglfw.so.3");
            yield return Path.Combine(root, "runtimes", "linux-arm64", "native", "libglfw.so.3");
        }
    }
}
