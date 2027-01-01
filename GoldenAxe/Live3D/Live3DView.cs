using System;
using Avalonia;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Runs the GPU pass in Avalonia's own current context. The UI dispatcher
/// coalesces pending frames, so we always consume the latest simulation state.</summary>
internal sealed class Live3DView : OpenGlControlBase
{
    private GlDevice m_device;
    public bool ContextReady => m_device != null && Failure == null;
    public string Failure { get; private set; }
    public Action<GlDevice, uint, int, int> Present { get; set; }
    public Action<bool> Detached { get; set; }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            m_device = GlDevice.FromCurrentContext(gl.GetProcAddress);
            Failure = null;
        }
        catch (Exception ex)
        {
            Failure = ex.Message;
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        Detached?.Invoke(false);
        m_device?.Dispose();
        m_device = null;
    }

    protected override void OnOpenGlLost()
    {
        Detached?.Invoke(true);
        m_device = null;
        Failure = "Graphics context lost";
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (!ContextReady) return;
        var api = m_device.Gl;
        var scale = VisualRoot?.RenderScaling ?? 1;
        var pixels = Live3DSurface.HostPixelSize(Bounds.Width, Bounds.Height, scale);
        int w = pixels.Width;
        int h = pixels.Height;
        try
        {
            Dispatcher.UIThread.VerifyAccess();
            api.Disable(EnableCap.ScissorTest);
            api.Disable(EnableCap.StencilTest);
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            Present?.Invoke(m_device, (uint)fb, w, h);
        }
        catch (Exception ex)
        {
            Failure = ex.Message;
            Detached?.Invoke(false);
        }
        finally
        {
            // Keep Avalonia's framebuffer current even after pre-warming or a fallback frame.
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            api.Viewport(0, 0, (uint)w, (uint)h);
            api.ColorMask(true, true, true, true);
            api.DepthMask(true);
            api.Disable(EnableCap.DepthTest);
            api.Disable(EnableCap.Blend);
            api.UseProgram(0);
            api.BindVertexArray(0);
            api.ActiveTexture(TextureUnit.Texture0);
        }
    }
}
