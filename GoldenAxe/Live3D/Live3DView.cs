using System;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;

namespace GoldenAxe;

/// <summary>
/// Hidden Avalonia OpenGL host. Live 3D draws offscreen and composites into the 1280×896 frame;
/// this control proves an OpenGL ES 3 / desktop GL context can be created in the game window.
/// </summary>
internal sealed class Live3DView : OpenGlControlBase
{
    public bool ContextReady { get; private set; }
    public bool IsGles { get; private set; }
    public string Failure { get; private set; }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            var version = gl.GetString(GlConsts.GL_VERSION) ?? "";
            IsGles = version.Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase);
            ContextReady = true;
        }
        catch (Exception ex)
        {
            Failure = ex.Message;
            ContextReady = false;
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl) => ContextReady = false;

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        // The playable 3D pass renders to an offscreen FBO and is composited by Live3DPresenter.
    }
}
