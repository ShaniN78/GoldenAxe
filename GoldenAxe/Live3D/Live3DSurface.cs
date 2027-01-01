using System;

namespace GoldenAxe;

/// <summary>Logical Avalonia DIPs versus physical framebuffer pixels, plus HD overlay stride.</summary>
internal static class Live3DSurface
{
    public const int ReadbackWidth = GlDevice.Width;
    public const int ReadbackHeight = GlDevice.Height;

    /// <summary>Matches Avalonia OpenGlControlBase.GetPixelSize: truncate Bounds * RenderScaling.</summary>
    public static (int Width, int Height) HostPixelSize(double boundsWidth, double boundsHeight, double renderScaling)
    {
        var scale = renderScaling > 0 ? renderScaling : 1;
        return (Math.Max(1, (int)(boundsWidth * scale)), Math.Max(1, (int)(boundsHeight * scale)));
    }

    /// <summary>Host FBOs use physical pixels. CPU/GPU readback targets stay 1280×896.</summary>
    public static (int Width, int Height) CompositeViewport(bool hostTarget, int hostWidth, int hostHeight) =>
        hostTarget
            ? (Math.Max(1, hostWidth), Math.Max(1, hostHeight))
            : (ReadbackWidth, ReadbackHeight);
}
